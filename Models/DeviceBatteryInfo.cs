using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace VoltDock.Models;

public enum DeviceCategory
{
    Mouse,
    Headset,
    Earbuds,
    Gamepad,
    Keyboard,
    Speaker,
    BluetoothOther
}

public enum ConnectionProtocol
{
    Bluetooth,
    BluetoothLE,
    Lightspeed24G,
    RazerHyperSpeed,
    XboxWireless,
    UsbWired,
    Unknown
}

public class DeviceBatteryInfo : INotifyPropertyChanged
{
    private string _id = string.Empty;
    private string _name = string.Empty;
    private string? _customName;
    private string? _customColorHex;
    private string _vendor = string.Empty;
    private DeviceCategory _category = DeviceCategory.BluetoothOther;
    private ConnectionProtocol _protocol = ConnectionProtocol.Bluetooth;
    private int? _batteryPercent;
    private bool _isCharging;
    private bool _isConnected;
    private bool _isStandby;
    private string _remainingTimeText = string.Empty;
    private int? _pollingRateHz;
    private bool _isPinnedToTaskbar = true;
    private bool _isHidden;
    private DateTime _lastSeen = DateTime.Now;
    private string _providerSource = string.Empty;
    private bool _isExactPercent = true;

    public string Id
    {
        get => _id;
        set => SetField(ref _id, value);
    }

    public string Name
    {
        get => _name;
        set
        {
            if (SetField(ref _name, value))
                OnPropertyChanged(nameof(DisplayName));
        }
    }

    public string? CustomName
    {
        get => _customName;
        set
        {
            if (SetField(ref _customName, value))
                OnPropertyChanged(nameof(DisplayName));
        }
    }

    public string DisplayName => string.IsNullOrWhiteSpace(CustomName) ? Name : CustomName!;

    public string? CustomColorHex
    {
        get => _customColorHex;
        set
        {
            if (SetField(ref _customColorHex, value))
                OnPropertyChanged(nameof(HasCustomColor));
        }
    }

    public bool HasCustomColor => !string.IsNullOrWhiteSpace(CustomColorHex);

    public string Vendor
    {
        get => _vendor;
        set => SetField(ref _vendor, value);
    }

    public DeviceCategory Category
    {
        get => _category;
        set
        {
            if (SetField(ref _category, value))
                OnPropertyChanged(nameof(CategoryLabel));
        }
    }

    public ConnectionProtocol Protocol
    {
        get => _protocol;
        set
        {
            if (SetField(ref _protocol, value))
                OnPropertyChanged(nameof(ProtocolBadge));
        }
    }

    public int? BatteryPercent
    {
        get => _batteryPercent;
        set
        {
            if (SetField(ref _batteryPercent, value))
            {
                OnPropertyChanged(nameof(BatteryText));
                OnPropertyChanged(nameof(BatteryFraction));
                OnPropertyChanged(nameof(BatteryLevelState));
                OnPropertyChanged(nameof(IsLowBattery));
                OnPropertyChanged(nameof(IsCriticalBattery));
            }
        }
    }

    public bool IsCharging
    {
        get => _isCharging;
        set
        {
            if (SetField(ref _isCharging, value))
            {
                OnPropertyChanged(nameof(StatusSubtitle));
                OnPropertyChanged(nameof(BatteryLevelState));
            }
        }
    }

    public bool IsConnected
    {
        get => _isConnected;
        set
        {
            if (SetField(ref _isConnected, value))
            {
                OnPropertyChanged(nameof(BatteryText));
                OnPropertyChanged(nameof(StatusSubtitle));
                OnPropertyChanged(nameof(BatteryLevelState));
                OnPropertyChanged(nameof(IsActivelyAwake));
                OnPropertyChanged(nameof(CardOpacity));
            }
        }
    }

    public bool IsStandby
    {
        get => _isStandby;
        set
        {
            if (SetField(ref _isStandby, value))
            {
                OnPropertyChanged(nameof(ProtocolBadge));
                OnPropertyChanged(nameof(StatusSubtitle));
                OnPropertyChanged(nameof(IsActivelyAwake));
                OnPropertyChanged(nameof(CardOpacity));
            }
        }
    }

    public bool IsActivelyAwake => IsConnected && !IsStandby;

    /// <summary>
    /// Full opacity when awake, translucent ghosted opacity (0.36) in control panel when standby/asleep,
    /// muted (0.28) when disconnected.
    /// </summary>
    public double CardOpacity => !IsConnected ? 0.28 : IsStandby ? 0.36 : 1.0;

    public bool IsPinnedToTaskbar
    {
        get => _isPinnedToTaskbar;
        set => SetField(ref _isPinnedToTaskbar, value);
    }

    public bool IsHidden
    {
        get => _isHidden;
        set => SetField(ref _isHidden, value);
    }

    public DateTime LastSeen
    {
        get => _lastSeen;
        set => SetField(ref _lastSeen, value);
    }

    public string ProviderSource
    {
        get => _providerSource;
        set => SetField(ref _providerSource, value);
    }

    public bool IsExactPercent
    {
        get => _isExactPercent;
        set => SetField(ref _isExactPercent, value);
    }

    public string RemainingTimeText
    {
        get => _remainingTimeText;
        set
        {
            if (SetField(ref _remainingTimeText, value))
            {
                OnPropertyChanged(nameof(HasRemainingTime));
                OnPropertyChanged(nameof(TooltipSummary));
            }
        }
    }

    public int? PollingRateHz
    {
        get => _pollingRateHz;
        set
        {
            if (SetField(ref _pollingRateHz, value))
            {
                OnPropertyChanged(nameof(HasPollingRate));
                OnPropertyChanged(nameof(PollingRateBadge));
                OnPropertyChanged(nameof(TooltipSummary));
            }
        }
    }

    public bool HasPollingRate => IsConnected && PollingRateHz.HasValue && PollingRateHz.Value > 0;

    public string PollingRateBadge => PollingRateHz switch
    {
        null or <= 0 => string.Empty,
        >= 1000 when PollingRateHz.Value % 1000 == 0 => $"{PollingRateHz.Value / 1000}KHz",
        _ => $"{PollingRateHz.Value}Hz"
    };

    public bool HasRemainingTime => IsConnected && !string.IsNullOrWhiteSpace(RemainingTimeText);

    public string BatteryText => !IsConnected
        ? Services.Loc.Pick("未连接", "Disconnected")
        : BatteryPercent.HasValue
            ? $"{BatteryPercent.Value}%"
            : "--";

    public double BatteryFraction => !IsConnected || !BatteryPercent.HasValue
        ? 0.0
        : Math.Clamp(BatteryPercent.Value / 100.0, 0.0, 1.0);

    public bool IsLowBattery => IsConnected && !IsCharging && BatteryPercent.HasValue && BatteryPercent.Value <= 20;
    public bool IsCriticalBattery => IsConnected && !IsCharging && BatteryPercent.HasValue && BatteryPercent.Value <= 10;

    /// <summary>
    /// "Disconnected", "Charging", "Critical", "Low", "Medium", "High"
    /// </summary>
    public string BatteryLevelState
    {
        get
        {
            if (!IsConnected || !BatteryPercent.HasValue) return "Disconnected";
            if (IsCharging) return "Charging";
            if (BatteryPercent.Value <= 15) return "Critical";
            if (BatteryPercent.Value <= 30) return "Low";
            if (BatteryPercent.Value <= 60) return "Medium";
            return "High";
        }
    }

    public string ProtocolBadge => IsStandby
        ? Services.Loc.Pick("待机", "Standby")
        : Protocol switch
        {
            ConnectionProtocol.Bluetooth => "BT",
            ConnectionProtocol.BluetoothLE => "BLE",
            ConnectionProtocol.Lightspeed24G => "2.4G",
            ConnectionProtocol.RazerHyperSpeed => "2.4G",
            ConnectionProtocol.XboxWireless => "Xbox",
            ConnectionProtocol.UsbWired => "USB",
            _ => Services.Loc.Pick("无线", "Wireless")
        };

    public string CategoryLabel => Category switch
    {
        DeviceCategory.Mouse => Services.Loc.Pick("鼠标", "Mouse"),
        DeviceCategory.Headset => Services.Loc.Pick("耳机", "Headset"),
        DeviceCategory.Earbuds => Services.Loc.Pick("入耳耳机", "Earbuds"),
        DeviceCategory.Gamepad => Services.Loc.Pick("手柄", "Gamepad"),
        DeviceCategory.Keyboard => Services.Loc.Pick("键盘", "Keyboard"),
        DeviceCategory.Speaker => Services.Loc.Pick("音箱", "Speaker"),
        _ => Services.Loc.Pick("蓝牙外设", "Bluetooth")
    };

    public string StatusSubtitle
    {
        get
        {
            if (!IsConnected) return Services.Loc.Pick("已断开连接", "Disconnected");
            if (IsStandby) return Services.Loc.Pick("休眠待机 · 保持上次电量", "Standby · Last known battery");
            if (IsCharging) return $"{ProtocolBadge} · {Services.Loc.Pick("充电中", "Charging")}";
            return $"{ProtocolBadge} · {CategoryLabel}";
        }
    }

    public string TooltipSummary
    {
        get
        {
            var parts = new List<string> { StatusSubtitle };
            if (HasPollingRate) parts.Add($"{PollingRateHz}Hz");
            if (HasRemainingTime) parts.Add(RemainingTimeText);
            return string.Join(" · ", parts);
        }
    }

    public void RefreshLocalizedStrings()
    {
        OnPropertyChanged(nameof(BatteryText));
        OnPropertyChanged(nameof(ProtocolBadge));
        OnPropertyChanged(nameof(CategoryLabel));
        OnPropertyChanged(nameof(StatusSubtitle));
        OnPropertyChanged(nameof(TooltipSummary));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}
