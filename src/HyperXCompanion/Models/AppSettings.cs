using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HyperXCompanion.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TrayIconMode
{
    Connected,
    Always,
    Never
}

public sealed class AppSettings
{
    public string HeadsetMicId { get; set; } = "HyperX Cloud III S Wireless";
    public string DesktopMicId { get; set; } = string.Empty;
    public bool SwitchMicOnDoubleClick { get; set; } = true;
    public bool SwitchMicOnHold { get; set; } = false;
    public bool SyncHardwareMute { get; set; } = true;
    public TrayIconMode TrayIconMode { get; set; } = TrayIconMode.Connected;
    public bool SwitchMicOnTrayClick { get; set; } = true;
    public bool ShowBatteryOnIcon { get; set; } = true;
    public bool NotifyOnMicSwitch { get; set; } = false;
    public bool NotifyOnConnection { get; set; } = false;
    public bool LowBatteryWarning { get; set; } = false;
    public int LowBatteryThreshold { get; set; } = 20;
    public int BatteryCheckIntervalSec { get; set; } = 600;
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string SettingsPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "HyperXCompanion",
        "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
        }
        catch
        {
        }

        var defaults = new AppSettings();
        Save(defaults);
        return defaults;
    }

    public static void Save(AppSettings settings)
    {
        var dir = Path.GetDirectoryName(SettingsPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(SettingsPath, json);
    }
}
