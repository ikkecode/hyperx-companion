using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

namespace HyperXCompanion.Services;

public sealed class HidDeviceService : IDisposable
{
    private static readonly Guid HidInterfaceGuid = new("4d1e55b2-f16f-11cf-88cb-001111000030");
    private const int ReportLength = 64;
    private const byte ReportId = 0x0C;
    private const byte CmdGet = 0x01;
    private const byte CmdSet = 0x00;

    private const byte OpLinkStatus = 0x02;
    private const byte OpHardwareMute = 0x04;
    private const byte OpBattery = 0x06;
    private const byte OpGetSidetone = 0x16;
    private const byte OpSetSidetone = 0x0D;

    private readonly object _ioLock = new();
    private SafeFileHandle? _handle;
    private string? _devicePath;

    private bool EnsureOpenLocked()
    {
        if (_handle is { IsInvalid: false, IsClosed: false })
            return true;

        CloseLocked();
        _devicePath = FindDevicePath();
        if (_devicePath is null)
            return false;

        var handle = CreateFile(
            _devicePath,
            0xC0000000u, // GENERIC_READ | GENERIC_WRITE
            0x00000003u, // FILE_SHARE_READ | FILE_SHARE_WRITE
            IntPtr.Zero,
            3u, // OPEN_EXISTING
            0x40000000u, // FILE_FLAG_OVERLAPPED
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            handle.Dispose();
            _devicePath = null;
            return false;
        }

        _handle = handle;
        return true;
    }

    public void Close()
    {
        lock (_ioLock)
            CloseLocked();
    }

    private void CloseLocked()
    {
        _handle?.Dispose();
        _handle = null;
        _devicePath = null;
    }

    public bool? GetLinkStatus()
    {
        var resp = Query(OpLinkStatus);
        return resp is null ? null : resp[6] != 0;
    }

    public bool? GetHardwareMute()
    {
        var resp = Query(OpHardwareMute);
        return resp is null ? null : resp[6] == 1;
    }

    public int? GetBatteryPercent()
    {
        var resp = Query(OpBattery);
        if (resp is null) return null;
        int pct = resp[6];
        return pct is >= 1 and <= 100 ? pct : null;
    }

    public bool? GetSidetone()
    {
        var resp = Query(OpGetSidetone);
        return resp is null ? null : resp[6] == 1;
    }

    public bool SetSidetone(bool enabled)
    {
        return Send(CmdSet, OpSetSidetone, enabled ? (byte)1 : (byte)0) is not null;
    }

    private byte[]? Query(byte opcode) => Send(CmdGet, opcode, 0x00);

    private byte[]? Send(byte rw, byte opcode, byte value)
    {
        lock (_ioLock)
        {
            if (!EnsureOpenLocked() || _handle is null)
                return null;

            var outBuf = new byte[ReportLength];
            outBuf[0] = ReportId;
            outBuf[1] = 0x02;
            outBuf[2] = 0x03;
            outBuf[3] = rw;
            outBuf[4] = 0x00;
            outBuf[5] = opcode;
            outBuf[6] = value;

            if (!TransferOverlapped(_handle, outBuf, 200, isWrite: true))
            {
                CloseLocked();
                return null;
            }

            if (rw == CmdSet)
                return outBuf;

            var inBuf = new byte[ReportLength];
            var deadline = Environment.TickCount64 + 250;
            while (Environment.TickCount64 < deadline)
            {
                int remaining = (int)Math.Max(10, deadline - Environment.TickCount64);
                if (!TransferOverlapped(_handle, inBuf, remaining, isWrite: false))
                    return null;

                if (inBuf[0] == ReportId && inBuf[5] == opcode)
                    return inBuf;
            }

            return null;
        }
    }

    private static bool TransferOverlapped(SafeFileHandle handle, byte[] buffer, int timeoutMs, bool isWrite)
    {
        using var evt = new ManualResetEvent(false);
        var overlapped = new NativeOverlapped { EventHandle = evt.SafeWaitHandle.DangerousGetHandle() };
        bool ok = isWrite
            ? WriteFile(handle, buffer, (uint)buffer.Length, out _, ref overlapped)
            : ReadFile(handle, buffer, (uint)buffer.Length, out _, ref overlapped);
        if (ok)
            return true;

        if (Marshal.GetLastWin32Error() != 997) // ERROR_IO_PENDING
            return false;

        if (!evt.WaitOne(timeoutMs))
        {
            CancelIoEx(handle, ref overlapped);
            return false;
        }

        return GetOverlappedResult(handle, ref overlapped, out _, false);
    }

    private static string? FindDevicePath()
    {
        Guid guid = HidInterfaceGuid;
        IntPtr devInfo = SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, 0x12u); // DIGCF_PRESENT | DIGCF_DEVICEINTERFACE
        if (devInfo == IntPtr.Zero || devInfo == new IntPtr(-1))
            return null;

        try
        {
            var ifaceData = new SpDeviceInterfaceData { CbSize = (uint)Marshal.SizeOf<SpDeviceInterfaceData>() };
            for (uint index = 0; SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref guid, index, ref ifaceData); index++)
            {
                SetupDiGetDeviceInterfaceDetail(devInfo, ref ifaceData, IntPtr.Zero, 0, out uint requiredSize, IntPtr.Zero);
                if (requiredSize == 0) continue;

                IntPtr detailBuf = Marshal.AllocHGlobal((int)requiredSize);
                try
                {
                    // cbSize is 8 on 64-bit Windows, 6 on 32-bit for Unicode SP_DEVICE_INTERFACE_DETAIL_DATA
                    Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(devInfo, ref ifaceData, detailBuf, requiredSize, out _, IntPtr.Zero))
                        continue;

                    string? path = Marshal.PtrToStringUni(IntPtr.Add(detailBuf, 4));
                    if (path is not null &&
                        path.Contains("vid_03f0", StringComparison.OrdinalIgnoreCase) &&
                        path.Contains("pid_06be", StringComparison.OrdinalIgnoreCase) &&
                        path.Contains("col05", StringComparison.OrdinalIgnoreCase))
                    {
                        return path;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuf);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfo);
        }

        return null;
    }

    public void Dispose() => Close();

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public uint CbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(SafeFileHandle handle, byte[] buffer, uint numBytesToWrite, out uint numBytesWritten, ref NativeOverlapped overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(SafeFileHandle handle, byte[] buffer, uint numBytesToRead, out uint numBytesRead, ref NativeOverlapped overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(SafeFileHandle handle, ref NativeOverlapped overlapped, out uint bytesTransferred, bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(SafeFileHandle handle, ref NativeOverlapped overlapped);
}
