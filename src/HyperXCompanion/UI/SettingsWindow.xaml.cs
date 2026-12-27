using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

using HyperXCompanion.Models;
using HyperXCompanion.Services;

namespace HyperXCompanion.UI;

public partial class SettingsWindow : Window
{
    private readonly HeadsetController _controller;
    private readonly CancellationTokenSource _cts = new();
    private IReadOnlyList<AudioCaptureDevice> _devices = [];
    private string? _updateUrl;
    private bool _loading = true;

    public SettingsWindow(HeadsetController controller)
    {
        _controller = controller;
        InitializeComponent();

        LoadUi();
        _controller.StateChanged += OnStateChanged;
        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            _controller.StateChanged -= OnStateChanged;
            _cts.Cancel();
            _cts.Dispose();
        };
    }

    private void LoadUi()
    {
        _loading = true;
        try
        {
            var s = _controller.Settings;
            LoadDevices(s);

            SwitchOnHoldCheck.IsChecked = s.SwitchMicOnHold;
            SwitchOnDoubleClickCheck.IsChecked = s.SwitchMicOnDoubleClick;
            SyncMuteCheck.IsChecked = s.SyncHardwareMute;
            TrayClickSwitchCheck.IsChecked = s.SwitchMicOnTrayClick;
            ShowBatteryCheck.IsChecked = s.ShowBatteryOnIcon;
            NotifyMicSwitchCheck.IsChecked = s.NotifyOnMicSwitch;
            NotifyConnectionCheck.IsChecked = s.NotifyOnConnection;
            LowBatteryCheck.IsChecked = s.LowBatteryWarning;
            LowBatterySlider.Value = Math.Clamp(s.LowBatteryThreshold, 5, 50);
            LowBatteryValueText.Text = $"{(int)LowBatterySlider.Value}%";

            foreach (ComboBoxItem item in TrayModeCombo.Items)
            {
                if (item.Tag?.ToString() == s.TrayIconMode.ToString())
                {
                    TrayModeCombo.SelectedItem = item;
                    break;
                }
            }

            AutostartCheck.IsChecked = AutostartService.IsEnabled();
            VersionText.Text = $"v{UpdateService.CurrentVersion}";
            UpdateStatusText.Text = "Checking for updates...";
            ApplySnapshot(_controller.Snapshot);
        }
        finally
        {
            _loading = false;
        }
    }

    private void LoadDevices(AppSettings settings)
    {
        _devices = AudioDeviceService.GetCaptureDevices();
        HeadsetMicCombo.ItemsSource = _devices;
        DesktopMicCombo.ItemsSource = _devices;

        HeadsetMicCombo.SelectedItem = AudioDeviceService.FindDevice(settings.HeadsetMicId, _devices);
        DesktopMicCombo.SelectedItem = AudioDeviceService.FindDevice(settings.DesktopMicId, _devices);
    }

    private void OnStateChanged(HeadsetSnapshot snap)
    {
        Dispatcher.BeginInvoke(() => ApplySnapshot(snap));
    }

    private void ApplySnapshot(HeadsetSnapshot snap)
    {
        StatusSubtitle.Text = snap.Connected
            ? (snap.BatteryPercent.HasValue ? $"Connected · Battery {snap.BatteryPercent}%" : "Connected")
            : "Disconnected";
        ActiveMicText.Text = snap.IsMuted ? $"{snap.ActiveMicName} (Muted)" : snap.ActiveMicName;
        MuteToggle.IsEnabled = snap.Connected;
        MuteToggle.IsChecked = snap.HeadsetMuted;
        SidetoneToggle.IsEnabled = snap.Connected;
        SidetoneToggle.IsChecked = snap.SidetoneEnabled;
    }

    private void OnRefreshDevicesClick(object sender, RoutedEventArgs e)
    {
        _loading = true;
        try
        {
            LoadDevices(_controller.Settings);
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnSwitchMicClick(object sender, RoutedEventArgs e) => _controller.SwitchDefaultMic();

    private void OnMuteClick(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _controller.ToggleMute();
    }

    private void OnSidetoneClick(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _controller.ToggleSidetone();
    }

    private void OnAutostartClick(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AutostartService.SetEnabled(AutostartCheck.IsChecked == true);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var update = await UpdateService.CheckForUpdateAsync(_cts.Token);
            if (update is not null)
            {
                _updateUrl = update.ReleaseUrl;
                UpdateBannerTitle.Text = $"Update available (v{update.LatestVersion})";
                UpdateBanner.Visibility = Visibility.Visible;
                UpdateStatusText.Text = string.Empty;
            }
            else
            {
                UpdateStatusText.Text = "Up to date";
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            UpdateStatusText.Text = string.Empty;
        }
    }

    private void OnDownloadUpdateClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_updateUrl)) return;
        Process.Start(new ProcessStartInfo(_updateUrl) { UseShellExecute = true });
    }

    private void OnLowBatterySliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (LowBatteryValueText is not null)
            LowBatteryValueText.Text = $"{(int)e.NewValue}%";

        if (!_loading)
            SaveSettings();
    }

    private void OnSettingChanged(object sender, RoutedEventArgs e)
    {
        if (!_loading)
            SaveSettings();
    }

    private void SaveSettings()
    {
        var current = _controller.Settings;
        var modeTag = (TrayModeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        Enum.TryParse(modeTag, out TrayIconMode trayMode);

        var updated = new AppSettings
        {
            HeadsetMicId = (HeadsetMicCombo.SelectedItem as AudioCaptureDevice)?.Id ?? current.HeadsetMicId,
            DesktopMicId = (DesktopMicCombo.SelectedItem as AudioCaptureDevice)?.Id ?? current.DesktopMicId,
            SwitchMicOnHold = SwitchOnHoldCheck.IsChecked == true,
            SwitchMicOnDoubleClick = SwitchOnDoubleClickCheck.IsChecked == true,
            SyncHardwareMute = SyncMuteCheck.IsChecked == true,
            TrayIconMode = trayMode,
            SwitchMicOnTrayClick = TrayClickSwitchCheck.IsChecked == true,
            ShowBatteryOnIcon = ShowBatteryCheck.IsChecked == true,
            NotifyOnMicSwitch = NotifyMicSwitchCheck.IsChecked == true,
            NotifyOnConnection = NotifyConnectionCheck.IsChecked == true,
            LowBatteryWarning = LowBatteryCheck.IsChecked == true,
            LowBatteryThreshold = (int)LowBatterySlider.Value,
            BatteryCheckIntervalSec = current.BatteryCheckIntervalSec
        };

        _controller.UpdateSettings(updated);
    }
}
