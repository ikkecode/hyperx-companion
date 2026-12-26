using System.Runtime.InteropServices;
using System.Security;

using Microsoft.Win32;

using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace HyperXCompanion.Services;

public static class ToastNotificationService
{
    private const string AppId = "HyperXCompanion";
    private static bool _registered;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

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

            var doc = new XmlDocument();
            doc.LoadXml(xml);
            ToastNotificationManager.CreateToastNotifier(AppId).Show(new ToastNotification(doc));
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
}
