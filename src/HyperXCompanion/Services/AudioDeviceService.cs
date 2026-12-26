using System.Runtime.InteropServices;

namespace HyperXCompanion.Services;

public sealed record AudioCaptureDevice(string Id, string FriendlyName, string DeviceDesc);

public static class AudioDeviceService
{
    private const int ECapture = 1;
    private const int DeviceStateActive = 1;
    private const int RoleConsole = 0;
    private const int RoleMultimedia = 1;
    private const int RoleCommunications = 2;

    private static readonly PropertyKey PkeyDeviceFriendlyName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
    private static readonly PropertyKey PkeyDeviceInterfaceFriendlyName = new(new Guid("026e516e-b814-414b-83cd-856d6fef4822"), 2);

    public static AudioCaptureDevice? FindDevice(string query, IReadOnlyList<AudioCaptureDevice> devices)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;

        return devices.FirstOrDefault(d => d.Id.Equals(query, StringComparison.OrdinalIgnoreCase))
            ?? devices.FirstOrDefault(d =>
                d.DeviceDesc.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                d.FriendlyName.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<AudioCaptureDevice> GetCaptureDevices()
    {
        var result = new List<AudioCaptureDevice>();
        IMMDeviceEnumerator? enumerator = null;
        IMMDeviceCollection? collection = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.EnumAudioEndpoints(ECapture, DeviceStateActive, out collection) != 0 || collection is null)
                return result;

            if (collection.GetCount(out uint count) != 0)
                return result;

            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out var device) != 0 || device is null)
                    continue;

                try
                {
                    if (device.GetId(out var id) != 0 || string.IsNullOrEmpty(id))
                        continue;

                    string friendly = ReadProperty(device, PkeyDeviceFriendlyName);
                    string iface = ReadProperty(device, PkeyDeviceInterfaceFriendlyName);
                    result.Add(new AudioCaptureDevice(id, friendly, string.IsNullOrWhiteSpace(iface) ? friendly : iface));
                }
                finally
                {
                    Marshal.ReleaseComObject(device);
                }
            }
        }
        catch
        {
        }
        finally
        {
            if (collection is not null) Marshal.ReleaseComObject(collection);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }

        return result;
    }

    public static string[] GetDefaultCaptureDeviceIds()
    {
        var ids = new List<string>(2);
        IMMDeviceEnumerator? enumerator = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            foreach (int role in new[] { RoleConsole, RoleCommunications })
            {
                if (enumerator.GetDefaultAudioEndpoint(ECapture, role, out var device) == 0 && device is not null)
                {
                    try
                    {
                        if (device.GetId(out var id) == 0 && !string.IsNullOrEmpty(id) && !ids.Contains(id, StringComparer.OrdinalIgnoreCase))
                            ids.Add(id);
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(device);
                    }
                }
            }
        }
        catch
        {
        }
        finally
        {
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }

        return ids.ToArray();
    }

    public static bool SetDefaultCaptureDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return false;

        IPolicyConfig? policy = null;
        try
        {
            policy = (IPolicyConfig)new PolicyConfigClientComObject();
            int hr1 = policy.SetDefaultEndpoint(deviceId, RoleConsole);
            int hr2 = policy.SetDefaultEndpoint(deviceId, RoleMultimedia);
            int hr3 = policy.SetDefaultEndpoint(deviceId, RoleCommunications);
            return hr1 == 0 || hr2 == 0 || hr3 == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (policy is not null) Marshal.ReleaseComObject(policy);
        }
    }

    public static bool? GetDefaultCaptureMute() =>
        WithEndpointVolume<bool?>(
            enumerator => enumerator.GetDefaultAudioEndpoint(ECapture, RoleConsole, out var d) == 0 ? d : null,
            volume => volume.GetMute(out bool muted) == 0 ? muted : null,
            null);

    public static bool? GetEndpointMute(string deviceId) =>
        string.IsNullOrWhiteSpace(deviceId)
            ? null
            : WithEndpointVolume<bool?>(
                enumerator => enumerator.GetDevice(deviceId, out var d) == 0 ? d : null,
                volume => volume.GetMute(out bool muted) == 0 ? muted : null,
                null);

    public static bool SetEndpointMute(string deviceId, bool muted) =>
        !string.IsNullOrWhiteSpace(deviceId) &&
        WithEndpointVolume(
            enumerator => enumerator.GetDevice(deviceId, out var d) == 0 ? d : null,
            volume => volume.SetMute(muted, Guid.Empty) == 0,
            false);

    private static T WithEndpointVolume<T>(
        Func<IMMDeviceEnumerator, IMMDevice?> resolveDevice,
        Func<IAudioEndpointVolume, T> action,
        T fallback)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioEndpointVolume? volume = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            device = resolveDevice(enumerator);
            if (device is null) return fallback;

            Guid iid = typeof(IAudioEndpointVolume).GUID;
            if (device.Activate(ref iid, 0x17, IntPtr.Zero, out object obj) != 0)
                return fallback;

            volume = (IAudioEndpointVolume)obj;
            return action(volume);
        }
        catch
        {
            return fallback;
        }
        finally
        {
            if (volume is not null) Marshal.ReleaseComObject(volume);
            if (device is not null) Marshal.ReleaseComObject(device);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }
    }

    private static string ReadProperty(IMMDevice device, PropertyKey key)
    {
        IPropertyStore? store = null;
        try
        {
            if (device.OpenPropertyStore(0, out store) != 0 || store is null)
                return string.Empty;

            if (store.GetValue(ref key, out var variant) != 0)
                return string.Empty;

            try
            {
                return variant.Vt == 31 && variant.Data1 != IntPtr.Zero
                    ? Marshal.PtrToStringUni(variant.Data1) ?? string.Empty
                    : string.Empty;
            }
            finally
            {
                PropVariantClear(ref variant);
            }
        }
        finally
        {
            if (store is not null) Marshal.ReleaseComObject(store);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey(Guid fmtid, uint pid)
    {
        public Guid Fmtid = fmtid;
        public uint Pid = pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Vt;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public IntPtr Data1;
        public IntPtr Data2;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject;

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    private class PolicyConfigClientComObject;

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IMMDeviceCollection? ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? ppEndpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice? ppDevice);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint pcDevices);
        [PreserveSig] int Item(uint nDevice, out IMMDevice? ppDevice);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig] int OpenPropertyStore(int stgmAccess, out IPropertyStore? ppProperties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PropertyKey pkey);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant pv);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr pNotify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr pNotify);
        [PreserveSig] int GetChannelCount(out uint pnChannelCount);
        [PreserveSig] int SetMasterVolumeLevel(float fLevelDB, Guid pguidEventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, Guid pguidEventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float pfLevelDB);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
        [PreserveSig] int SetChannelVolumeLevel(uint nChannel, float fLevelDB, Guid pguidEventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, Guid pguidEventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, Guid pguidEventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
        [PreserveSig] int GetDeviceFormat(string pszDeviceName, bool bDefault, IntPtr ppFormat);
        [PreserveSig] int ResetDeviceFormat(string pszDeviceName);
        [PreserveSig] int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod(string pszDeviceName, bool bDefault, IntPtr pmftDefault, IntPtr pmftMinimum);
        [PreserveSig] int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
        [PreserveSig] int GetShareMode(string pszDeviceName, IntPtr pMode);
        [PreserveSig] int SetShareMode(string pszDeviceName, IntPtr mode);
        [PreserveSig] int GetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, bool bVisible);
    }
}
