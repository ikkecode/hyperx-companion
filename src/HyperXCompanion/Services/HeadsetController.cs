using HyperXCompanion.Models;

using Microsoft.Win32;

namespace HyperXCompanion.Services;

public sealed record HeadsetSnapshot(
    bool Connected,
    int? BatteryPercent,
    bool SidetoneEnabled,
    bool IsMuted,
    bool HeadsetMuted,
    string ActiveMicName);

public sealed class HeadsetController : IDisposable
{
    private readonly HidDeviceService _hid = new();
    private readonly object _sync = new();
    private readonly CancellationTokenSource _cts = new();

    private AppSettings _settings;
    private Task? _pollTask;

    private bool? _connected;
    private int? _batteryPercent;
    private bool _desiredSidetone;
    private bool? _lastSidetone;
    private bool _pendingSidetoneRevert;
    private bool? _lastHwMute;
    private bool? _lastAppliedMute;
    private string? _lastSyncedHeadsetId;
    private DateTime _lastMuteToggleUtc = DateTime.MinValue;
    private DateTime _ignoreHwMuteUntilUtc = DateTime.MinValue;
    private DateTime _ignoreSidetoneUntilUtc = DateTime.MinValue;
    private DateTime _nextBatteryCheckUtc = DateTime.MinValue;
    private DateTime _lastLowBatteryAlertUtc = DateTime.MinValue;
    private int _disconnectStreak;
    private string? _cachedHeadsetEndpointId;
    private IReadOnlyList<AudioCaptureDevice> _cachedDevices = [];
    private DateTime _nextDeviceRefreshUtc = DateTime.MinValue;

    public HeadsetSnapshot Snapshot { get; private set; } = new(false, null, false, false, false, "Microphone");

    public event Action<HeadsetSnapshot>? StateChanged;
    public event Action<AppSettings>? SettingsChanged;
    public event Action<string, string>? NotificationRequested;
    public event Action<bool>? MicSwitched;

    public HeadsetController(AppSettings settings)
    {
        _settings = settings;
    }

    public AppSettings Settings
    {
        get { lock (_sync) return _settings; }
    }

    public void Start()
    {
        if (_pollTask is not null) return;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _pollTask = Task.Run(() => PollLoopAsync(_cts.Token));
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        _hid.Close();
        lock (_sync)
        {
            _lastSidetone = null;
            _pendingSidetoneRevert = false;
            _ignoreSidetoneUntilUtc = DateTime.MinValue;
        }
        _ignoreHwMuteUntilUtc = DateTime.MinValue;
        _nextDeviceRefreshUtc = DateTime.MinValue;
    }

    public void UpdateSettings(AppSettings updated)
    {
        lock (_sync)
        {
            _settings = updated;
            _cachedHeadsetEndpointId = null;
            _nextBatteryCheckUtc = DateTime.UtcNow.AddSeconds(1);
        }
        SettingsStore.Save(updated);
        SettingsChanged?.Invoke(updated);
    }

    public bool ToggleSidetone()
    {
        bool next;
        lock (_sync)
        {
            next = !_desiredSidetone;
            _desiredSidetone = next;
            _pendingSidetoneRevert = true;
            _ignoreSidetoneUntilUtc = DateTime.UtcNow.AddMilliseconds(1500);
        }

        _ = Task.Run(() => _hid.SetSidetone(next));
        PublishSnapshot();
        return next;
    }

    public bool ToggleMute()
    {
        string? hsId = GetHeadsetEndpointId();
        if (string.IsNullOrEmpty(hsId)) return Snapshot.HeadsetMuted;

        bool current = AudioDeviceService.GetEndpointMute(hsId) ?? Snapshot.HeadsetMuted;
        bool next = !current;
        AudioDeviceService.SetEndpointMute(hsId, next);

        _lastAppliedMute = next;
        _ignoreHwMuteUntilUtc = DateTime.UtcNow.AddMilliseconds(2500);
        PublishSnapshot();
        return next;
    }

    public void SwitchDefaultMic()
    {
        var settings = Settings;
        var devices = AudioDeviceService.GetCaptureDevices();
        var defaultIds = AudioDeviceService.GetDefaultCaptureDeviceIds();
        string? headsetId = AudioDeviceService.FindDevice(settings.HeadsetMicId, devices)?.Id;
        bool headsetActive = !string.IsNullOrEmpty(headsetId) &&
                             defaultIds.Contains(headsetId, StringComparer.OrdinalIgnoreCase);

        string targetQuery = headsetActive ? settings.DesktopMicId : settings.HeadsetMicId;
        string? targetId = AudioDeviceService.FindDevice(targetQuery, devices)?.Id;
        if (string.IsNullOrEmpty(targetId))
            return;

        if (!AudioDeviceService.SetDefaultCaptureDevice(targetId))
            return;

        PublishSnapshot();
        bool nowHeadset = !headsetActive;
        string msg = nowHeadset ? "Headset microphone active" : "Desktop microphone active";
        MicSwitched?.Invoke(nowHeadset);
        if (Settings.NotifyOnMicSwitch)
            NotificationRequested?.Invoke("HyperX Companion", msg);
    }

    public void RefreshBatteryNow()
    {
        if (_connected != true) return;
        int? pct = _hid.GetBatteryPercent();
        if (pct.HasValue)
        {
            _batteryPercent = pct;
            _nextBatteryCheckUtc = DateTime.UtcNow.AddSeconds(Math.Max(30, Settings.BatteryCheckIntervalSec));
            PublishSnapshot();
        }
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(200));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                PollOnce();
            }
            catch
            {
                _hid.Close();
            }

            try
            {
                await timer.WaitForNextTickAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void PollOnce()
    {
        var now = DateTime.UtcNow;
        var settings = Settings;
        var link = _hid.GetLinkStatus();

        bool targetConnected;
        if (link == true)
        {
            _disconnectStreak = 0;
            targetConnected = true;
        }
        else
        {
            _disconnectStreak++;
            targetConnected = _connected == true && _disconnectStreak < 3;
        }

        bool connectionChanged = _connected != targetConnected;
        bool isInitial = _connected is null;
        if (connectionChanged)
        {
            _connected = targetConnected;
            _cachedHeadsetEndpointId = null;
            lock (_sync)
            {
                _lastSidetone = null;
                _pendingSidetoneRevert = false;
                _ignoreSidetoneUntilUtc = DateTime.MinValue;
            }
            _lastMuteToggleUtc = DateTime.MinValue;
            _ignoreHwMuteUntilUtc = DateTime.MinValue;

            if (targetConnected)
            {
                _nextBatteryCheckUtc = now.AddSeconds(3);
                if (!isInitial && Settings.NotifyOnConnection)
                    NotificationRequested?.Invoke("HyperX Companion", "Headset connected");
            }
            else
            {
                _batteryPercent = null;
                _lastHwMute = null;
                _lastLowBatteryAlertUtc = DateTime.MinValue;
                UnmuteAllTracked();
                if (!isInitial && Settings.NotifyOnConnection)
                    NotificationRequested?.Invoke("HyperX Companion", "Headset disconnected");
            }
        }

        if (targetConnected)
        {
            bool? lastSidetone;
            bool desiredSidetone;
            DateTime ignoreSidetoneUntilUtc;
            lock (_sync)
            {
                lastSidetone = _lastSidetone;
                desiredSidetone = _desiredSidetone;
                ignoreSidetoneUntilUtc = _ignoreSidetoneUntilUtc;
            }

            if (!lastSidetone.HasValue)
            {
                var st = _hid.GetSidetone();
                if (st.HasValue)
                {
                    lock (_sync)
                    {
                        _desiredSidetone = st.Value;
                        _lastSidetone = st.Value;
                        desiredSidetone = st.Value;
                        lastSidetone = st.Value;
                    }
                }
            }

            bool switchTriggered = false;
            if (settings.SwitchMicOnHold && lastSidetone.HasValue && now >= ignoreSidetoneUntilUtc)
            {
                var currentSt = _hid.GetSidetone();
                if (currentSt.HasValue)
                {
                    bool revertSidetone = false;
                    lock (_sync)
                    {
                        if (DateTime.UtcNow >= _ignoreSidetoneUntilUtc)
                        {
                            bool pendingRevert = _pendingSidetoneRevert;
                            _pendingSidetoneRevert = false;
                            _lastSidetone = currentSt.Value;

                            if (!pendingRevert && currentSt.Value != lastSidetone.Value)
                            {
                                switchTriggered = true;
                                if (currentSt.Value != desiredSidetone)
                                {
                                    _pendingSidetoneRevert = true;
                                    _ignoreSidetoneUntilUtc = now.AddMilliseconds(1000);
                                    revertSidetone = true;
                                }
                            }
                        }
                    }

                    if (revertSidetone)
                        _hid.SetSidetone(desiredSidetone);
                    if (switchTriggered)
                        _lastMuteToggleUtc = DateTime.MinValue;
                }
            }

            bool? hwMute = _hid.GetHardwareMute();
            bool hwMuteChanged = false;
            if (hwMute.HasValue && now >= _ignoreHwMuteUntilUtc)
            {
                hwMuteChanged = _lastHwMute.HasValue && hwMute.Value != _lastHwMute.Value;
                if (hwMuteChanged && !hwMute.Value)
                {
                    bool needsRevert;
                    lock (_sync)
                    {
                        needsRevert = _lastSidetone.HasValue && _lastSidetone.Value != _desiredSidetone;
                        if (needsRevert)
                        {
                            _pendingSidetoneRevert = true;
                            _ignoreSidetoneUntilUtc = now.AddMilliseconds(1000);
                        }
                    }
                    if (needsRevert)
                        _hid.SetSidetone(desiredSidetone);
                }
                if (settings.SwitchMicOnDoubleClick && hwMuteChanged && !switchTriggered)
                {
                    var delta = (now - _lastMuteToggleUtc).TotalMilliseconds;
                    if (delta is >= 0 and <= 2000)
                    {
                        switchTriggered = true;
                        _lastMuteToggleUtc = DateTime.MinValue;
                    }
                    else
                    {
                        _lastMuteToggleUtc = now;
                    }
                }
                _lastHwMute = hwMute.Value;
            }

            if (switchTriggered)
                SwitchDefaultMic();

            if (settings.SyncHardwareMute)
                SyncWindowsMute(hwMute, hwMuteChanged, connectionChanged, now);

            if ((settings.ShowBatteryOnIcon || settings.LowBatteryWarning) && now >= _nextBatteryCheckUtc)
            {
                var pct = _hid.GetBatteryPercent();
                if (pct.HasValue)
                {
                    _batteryPercent = pct.Value;
                    _nextBatteryCheckUtc = now.AddSeconds(Math.Max(30, settings.BatteryCheckIntervalSec));
                    if (settings.LowBatteryWarning && pct.Value <= settings.LowBatteryThreshold)
                    {
                        if ((now - _lastLowBatteryAlertUtc).TotalMinutes >= 15)
                        {
                            _lastLowBatteryAlertUtc = now;
                            NotificationRequested?.Invoke("HyperX Companion", $"Low battery: {pct.Value}%");
                        }
                    }
                    else
                    {
                        _lastLowBatteryAlertUtc = DateTime.MinValue;
                    }
                }
                else
                {
                    _nextBatteryCheckUtc = now.AddSeconds(60);
                }
            }
        }

        PublishSnapshot();
    }

    private void SyncWindowsMute(bool? hwMute, bool hwMuteChanged, bool connectionChanged, DateTime now)
    {
        string? hsId = GetHeadsetEndpointId();
        if (string.IsNullOrEmpty(hsId)) return;

        bool? winMute = AudioDeviceService.GetEndpointMute(hsId);
        bool? desiredMute = hwMuteChanged ? hwMute : _lastAppliedMute ?? hwMute;

        if (!hwMuteChanged && !connectionChanged && _lastAppliedMute.HasValue && winMute.HasValue && winMute.Value != _lastAppliedMute.Value)
        {
            desiredMute = winMute.Value;
            _ignoreHwMuteUntilUtc = now.AddMilliseconds(2500);
        }

        if (!desiredMute.HasValue) return;
        if (_lastAppliedMute == desiredMute.Value && string.Equals(_lastSyncedHeadsetId, hsId, StringComparison.OrdinalIgnoreCase))
            return;

        AudioDeviceService.SetEndpointMute(hsId, desiredMute.Value);
        _lastAppliedMute = desiredMute.Value;
        _lastSyncedHeadsetId = hsId;
    }

    private void UnmuteAllTracked()
    {
        string? hsId = GetHeadsetEndpointId();
        if (!string.IsNullOrEmpty(hsId))
            AudioDeviceService.SetEndpointMute(hsId, false);

        _lastAppliedMute = false;
        _lastSyncedHeadsetId = null;
    }

    private void PublishSnapshot()
    {
        var now = DateTime.UtcNow;
        var defaultIds = AudioDeviceService.GetDefaultCaptureDeviceIds();
        bool unknownDefault = defaultIds.Any(id => !_cachedDevices.Any(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase)));
        if (_cachedDevices.Count == 0 || unknownDefault || now >= _nextDeviceRefreshUtc)
        {
            _cachedDevices = AudioDeviceService.GetCaptureDevices();
            _nextDeviceRefreshUtc = now.AddSeconds(15);
        }

        bool muted = AudioDeviceService.GetDefaultCaptureMute() ?? (_connected == true && _lastHwMute == true);
        string? hsId = GetHeadsetEndpointId();
        bool headsetMuted = (!string.IsNullOrEmpty(hsId) ? AudioDeviceService.GetEndpointMute(hsId) : null)
                            ?? (_connected == true && _lastHwMute == true);

        string activeName = defaultIds
            .Select(id => _cachedDevices.FirstOrDefault(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase))?.DeviceDesc)
            .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "Microphone";

        var next = new HeadsetSnapshot(
            _connected == true,
            _batteryPercent,
            _desiredSidetone,
            muted,
            headsetMuted,
            activeName);

        if (next != Snapshot)
        {
            Snapshot = next;
            StateChanged?.Invoke(next);
        }
    }

    private string? GetHeadsetEndpointId()
    {
        if (!string.IsNullOrEmpty(_cachedHeadsetEndpointId))
            return _cachedHeadsetEndpointId;

        var devices = AudioDeviceService.GetCaptureDevices();
        _cachedHeadsetEndpointId = AudioDeviceService.FindDevice(Settings.HeadsetMicId, devices)?.Id;
        return _cachedHeadsetEndpointId;
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _cts.Cancel();
        try { _pollTask?.Wait(500); } catch { }
        _cts.Dispose();
        _hid.Dispose();
    }
}
