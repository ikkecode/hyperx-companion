using System.Threading;
using System.Windows;

using HyperXCompanion.Models;
using HyperXCompanion.Services;
using HyperXCompanion.UI;

namespace HyperXCompanion;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private HeadsetController? _controller;
    private TrayService? _tray;
    private SettingsWindow? _settingsWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "Local\\HyperXCompanion_App_Mutex", out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        var settings = SettingsStore.Load();
        _controller = new HeadsetController(settings);
        _tray = new TrayService(_controller, OpenSettingsWindow, ExitApplication);
        _controller.Start();

        if (e.Args.Contains("--settings", StringComparer.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(settings.DesktopMicId))
        {
            OpenSettingsWindow();
        }
    }

    private void OpenSettingsWindow()
    {
        if (_controller is null) return;

        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_controller);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        else
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
                _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
        }
    }

    private void ExitApplication()
    {
        _settingsWindow?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _controller?.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
