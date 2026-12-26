using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

using HyperXCompanion.Models;
using HyperXCompanion.Services;

using Forms = System.Windows.Forms;
using WpfContextMenu = System.Windows.Controls.ContextMenu;
using WpfMenuItem = System.Windows.Controls.MenuItem;

namespace HyperXCompanion.UI;

public sealed class TrayService : IDisposable
{
    private readonly HeadsetController _controller;
    private readonly Action _openSettings;
    private readonly Action _exitApp;
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly WpfContextMenu _contextMenu;
    private readonly WpfMenuItem _batteryItem;
    private readonly WpfMenuItem _muteItem;
    private readonly WpfMenuItem _sidetoneItem;
    private readonly DispatcherTimer _flashTimer;
    private TrayFlashGlyph _flashGlyph = TrayFlashGlyph.None;
    private string _lastIconSig = string.Empty;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    public TrayService(HeadsetController controller, Action openSettings, Action exitApp)
    {
        _controller = controller;
        _openSettings = openSettings;
        _exitApp = exitApp;

        _batteryItem = new WpfMenuItem { Header = "Disconnected", IsEnabled = false };

        var switchItem = new WpfMenuItem { Header = "Switch Microphone" };
        switchItem.Click += (_, _) => _controller.SwitchDefaultMic();

        _muteItem = new WpfMenuItem { Header = "Mute Microphone", IsCheckable = true };
        _muteItem.Click += (_, _) => _controller.ToggleMute();

        _sidetoneItem = new WpfMenuItem { Header = "Microphone Monitoring", IsCheckable = true };
        _sidetoneItem.Click += (_, _) => _controller.ToggleSidetone();

        var settingsItem = new WpfMenuItem { Header = "Settings" };
        settingsItem.Click += (_, _) => _openSettings();

        var exitItem = new WpfMenuItem { Header = "Exit" };
        exitItem.Click += (_, _) => _exitApp();

        _contextMenu = new WpfContextMenu();
        _contextMenu.Items.Add(_batteryItem);
        _contextMenu.Items.Add(new Separator());
        _contextMenu.Items.Add(switchItem);
        _contextMenu.Items.Add(_muteItem);
        _contextMenu.Items.Add(_sidetoneItem);
        _contextMenu.Items.Add(new Separator());
        _contextMenu.Items.Add(settingsItem);
        _contextMenu.Items.Add(exitItem);

        _flashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        _flashTimer.Tick += (_, _) =>
        {
            _flashTimer.Stop();
            _flashGlyph = TrayFlashGlyph.None;
            UpdateTray(_controller.Snapshot);
        };

        _notifyIcon = new Forms.NotifyIcon { Visible = false };
        _notifyIcon.MouseUp += OnTrayMouseUp;

        _controller.StateChanged += OnStateChanged;
        _controller.SettingsChanged += OnSettingsChanged;
        _controller.NotificationRequested += OnNotificationRequested;
        _controller.MicSwitched += OnMicSwitched;

        UpdateTray(_controller.Snapshot);
    }

    private void OnTrayMouseUp(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Left)
        {
            if (_controller.Settings.SwitchMicOnTrayClick)
                _controller.SwitchDefaultMic();
        }
        else if (e.Button == Forms.MouseButtons.Right)
        {
            _ = Task.Run(_controller.RefreshBatteryNow);
            UpdateMenu(_controller.Snapshot);
            _contextMenu.IsOpen = true;
            if (PresentationSource.FromVisual(_contextMenu) is HwndSource source)
                SetForegroundWindow(source.Handle);
        }
    }

    private void UpdateMenu(HeadsetSnapshot snap)
    {
        _batteryItem.Header = !snap.Connected
            ? "Disconnected"
            : snap.BatteryPercent.HasValue ? $"Battery: {snap.BatteryPercent}%" : "Battery: --";
        _muteItem.IsChecked = snap.IsMuted;
        _sidetoneItem.IsChecked = snap.SidetoneEnabled;
        _sidetoneItem.IsEnabled = snap.Connected;
    }

    private void OnStateChanged(HeadsetSnapshot snap)
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_contextMenu.IsOpen)
                UpdateMenu(snap);
            UpdateTray(snap);
        });
    }

    private void OnSettingsChanged(AppSettings _)
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => UpdateTray(_controller.Snapshot));
    }

    private void OnNotificationRequested(string title, string text)
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => ShowBalloon(title, text));
    }

    private void OnMicSwitched(bool isHeadset)
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            _flashGlyph = isHeadset ? TrayFlashGlyph.Headset : TrayFlashGlyph.Desktop;
            _flashTimer.Stop();
            _flashTimer.Start();
            UpdateTray(_controller.Snapshot);
        });
    }

    private void UpdateTray(HeadsetSnapshot snap)
    {
        var settings = _controller.Settings;
        bool visible = settings.TrayIconMode == TrayIconMode.Always ||
                       (settings.TrayIconMode == TrayIconMode.Connected && snap.Connected);

        _notifyIcon.Visible = visible;
        if (!visible) return;

        int? iconBattery = (settings.ShowBatteryOnIcon && snap.Connected) ? snap.BatteryPercent : null;
        string status = snap.IsMuted ? "Muted" : "Active";
        string tip = $"{snap.ActiveMicName}: {status}";
        if (tip.Length > 63) tip = tip[..60] + "...";

        string sig = $"{snap.IsMuted}|{iconBattery}|{_flashGlyph}|{tip}";
        if (sig == _lastIconSig) return;

        Icon? old = _notifyIcon.Icon;
        _notifyIcon.Icon = TrayIconRenderer.CreateIcon(snap.IsMuted, iconBattery, _flashGlyph);
        old?.Dispose();

        _notifyIcon.Text = tip;
        _lastIconSig = sig;
    }

    private void ShowBalloon(string title, string text)
    {
        if (!_notifyIcon.Visible) return;
        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = text;
        _notifyIcon.ShowBalloonTip(2500);
    }

    public void Dispose()
    {
        _flashTimer.Stop();
        _controller.StateChanged -= OnStateChanged;
        _controller.SettingsChanged -= OnSettingsChanged;
        _controller.NotificationRequested -= OnNotificationRequested;
        _controller.MicSwitched -= OnMicSwitched;
        _notifyIcon.Visible = false;
        _notifyIcon.Icon?.Dispose();
        _notifyIcon.Dispose();
    }
}
