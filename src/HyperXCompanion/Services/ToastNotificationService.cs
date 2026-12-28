using System.Runtime.InteropServices;
using System.Security;

using Microsoft.Win32;

namespace HyperXCompanion.Services;

public static class ToastNotificationService
{
    private const string AppId = "HyperXCompanion";
    private static bool _registered;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [DllImport("combase.dll", PreserveSig = false)]
    private static extern void WindowsCreateString(
        [MarshalAs(UnmanagedType.LPWStr)] string sourceString,
        int length,
        out IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = false)]
    private static extern void RoActivateInstance(
        IntPtr activatableClassId,
        [MarshalAs(UnmanagedType.IUnknown)] out object instance);

    [DllImport("combase.dll", PreserveSig = false)]
    private static extern void RoGetActivationFactory(
        IntPtr activatableClassId,
        in Guid iid,
        [MarshalAs(UnmanagedType.IUnknown)] out object factory);

    public static void Show(string title, string text)
    {
        try
        {
            EnsureRegistered();

            string xml =
                $"<toast><visual><binding template=\"ToastGeneric\">" +
                $"<text>{SecurityElement.Escape(title)}</text>" +
                $"<text>{SecurityElement.Escape(text)}</text>" +
                $"</binding></visual></toast>";

            using var xmlClassId = new HString("Windows.Data.Xml.Dom.XmlDocument");
            RoActivateInstance(xmlClassId.Value, out object xmlDoc);
            using var xmlText = new HString(xml);
            ((IXmlDocumentIO)xmlDoc).LoadXml(xmlText.Value);

            using var factoryClassId = new HString("Windows.UI.Notifications.ToastNotification");
            RoGetActivationFactory(factoryClassId.Value, typeof(IToastNotificationFactory).GUID, out object factoryObj);
            ((IToastNotificationFactory)factoryObj).CreateToastNotification((IXmlDocument)xmlDoc, out IToastNotification toast);

            using var mgrClassId = new HString("Windows.UI.Notifications.ToastNotificationManager");
            RoGetActivationFactory(mgrClassId.Value, typeof(IToastNotificationManagerStatics).GUID, out object mgrObj);
            using var appId = new HString(AppId);
            ((IToastNotificationManagerStatics)mgrObj).CreateToastNotifierWithId(appId.Value, out IToastNotifier notifier);
            notifier.Show(toast);
        }
        catch
        {
        }
    }

    private static void EnsureRegistered()
    {
        if (_registered) return;
        _registered = true;

        SetCurrentProcessExplicitAppUserModelID(AppId);

        using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{AppId}");
        key?.SetValue("DisplayName", "HyperX Companion");
    }

    private readonly ref struct HString
    {
        public IntPtr Value { get; }

        public HString(string value)
        {
            WindowsCreateString(value, value.Length, out IntPtr hstring);
            Value = hstring;
        }

        public void Dispose()
        {
            if (Value != IntPtr.Zero) WindowsDeleteString(Value);
        }
    }

    // WinRT interfaces inherit IInspectable (3 slots after IUnknown); declare as IUnknown since .NET 5+ removed built-in IInspectable interop.
    [ComImport, Guid("F7F3A506-1E87-42D6-BCFB-B8C809FA5494"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IXmlDocument { }

    [ComImport, Guid("6CD0E74E-EE65-4489-9EBF-CA43E87BA637"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IXmlDocumentIO
    {
        void GetIids(out uint iidCount, out IntPtr iids);
        void GetRuntimeClassName(out IntPtr className);
        void GetTrustLevel(out int trustLevel);
        void LoadXml(IntPtr xml);
    }

    [ComImport, Guid("997E2675-059E-4E60-8B06-1760917C8B80"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotification { }

    [ComImport, Guid("04124B20-82C6-4229-B109-FD9ED4662B53"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotificationFactory
    {
        void GetIids(out uint iidCount, out IntPtr iids);
        void GetRuntimeClassName(out IntPtr className);
        void GetTrustLevel(out int trustLevel);
        void CreateToastNotification(IXmlDocument content, out IToastNotification notification);
    }

    [ComImport, Guid("50AC103F-D235-4598-BBEF-98FE4D1A3AD4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotificationManagerStatics
    {
        void GetIids(out uint iidCount, out IntPtr iids);
        void GetRuntimeClassName(out IntPtr className);
        void GetTrustLevel(out int trustLevel);
        void CreateToastNotifier(out IToastNotifier notifier);
        void CreateToastNotifierWithId(IntPtr applicationId, out IToastNotifier notifier);
    }

    [ComImport, Guid("75927B93-03F3-41EC-91D3-6E5BAC1B38E7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotifier
    {
        void GetIids(out uint iidCount, out IntPtr iids);
        void GetRuntimeClassName(out IntPtr className);
        void GetTrustLevel(out int trustLevel);
        void Show(IToastNotification notification);
    }
}
