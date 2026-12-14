namespace VoltDock.Models;

public class DeviceOverride
{
    public string? CustomName { get; set; }
    public string? CustomColorHex { get; set; }
    public bool? IsPinnedToTaskbar { get; set; }
    public bool IsHidden { get; set; }
    public DeviceCategory? CategoryOverride { get; set; }
}

public class KnownDeviceSnapshot
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Vendor { get; set; } = string.Empty;
    public DeviceCategory Category { get; set; }
    public ConnectionProtocol Protocol { get; set; }
    public int? LastBatteryPercent { get; set; }
    public double? EstimatedFullHours { get; set; }
    public int? LastPollingRateHz { get; set; }
    public DateTime LastSeen { get; set; }
}

public class AppSettings
{
    // Appearance & Language
    public string Language { get; set; } = "zh"; // "zh" or "en"
    public bool IsDarkTheme { get; set; } = true;
    public double WidgetOpacity { get; set; } = 0.94;
    public bool CompactMode { get; set; } = false;

    // Display modes
    public bool ShowDesktopWidget { get; set; } = true;
    public bool ShowTaskbarPill { get; set; } = true;
    public bool WidgetAlwaysOnTop { get; set; } = false;
    public bool HidePillInFullscreen { get; set; } = true;
    public bool ShowDisconnectedDevices { get; set; } = true;
    public bool KeepIdleDevicesOnline { get; set; } = true;
    public bool HideStandbyOnTaskbar { get; set; } = true;
    public bool HideStandbyInWidget { get; set; } = false;

    // Window positions (NaN / null = auto place)
    public double? WidgetLeft { get; set; }
    public double? WidgetTop { get; set; }
    public double? TaskbarPillLeft { get; set; }
    public double? TaskbarPillTop { get; set; }

    // Alerts & Refresh
    public bool EnableLowBatteryAlerts { get; set; } = true;
    public int LowBatteryThreshold { get; set; } = 20;
    public int RefreshIntervalSeconds { get; set; } = 15;
    public bool FastChargeDetection { get; set; } = true;

    // System & Cloud Auto-Update
    public bool StartWithWindows { get; set; } = false;
    public bool DemoMode { get; set; } = false;
    public bool AutoCheckUpdates { get; set; } = true;
    public string? UpdateSourceDirectory { get; set; }
    /// <summary>
    /// GitHub repo in "Owner/Repo" format for cloud auto-updates (e.g. "Jeckson/VoltDock").
    /// </summary>
    public string GitHubRepo { get; set; } = string.Empty;

    // Per-device user customizations, custom sort order & offline history
    public List<string> DeviceOrder { get; set; } = new();
    public Dictionary<string, DeviceOverride> DeviceOverrides { get; set; } = new();
    public List<KnownDeviceSnapshot> KnownDevices { get; set; } = new();
}
