using VoltDock.Models;

namespace VoltDock.Services;

/// <summary>
/// Estimates remaining battery runtime ("还能用几久") using:
/// 1. Adaptive live drain-rate measurement (learns real %/hr drain per device over time)
/// 2. Accurate hardware model battery-life baselines as initial estimates
/// 3. Charging time-to-full estimation when plugged in
/// </summary>
public class BatteryRuntimeEstimator
{
    private sealed class DrainTracker
    {
        public DateTime AnchorTime { get; set; }
        public int AnchorPercent { get; set; }
        public double? LearnedFullHours { get; set; }
    }

    private readonly Dictionary<string, DrainTracker> _trackers = new(StringComparer.OrdinalIgnoreCase);

    public void SeedLearnedHours(string deviceId, double? savedFullHours)
    {
        if (!savedFullHours.HasValue || savedFullHours.Value <= 1.0) return;
        if (!_trackers.TryGetValue(deviceId, out var t))
        {
            t = new DrainTracker();
            _trackers[deviceId] = t;
        }
        t.LearnedFullHours ??= savedFullHours.Value;
    }

    /// <summary>
    /// Updates drain telemetry for a connected device and returns (EstimatedFullHours, RemainingMinutes, FormattedText).
    /// </summary>
    public (double FullHours, int? RemainingMinutes, string DisplayText) Estimate(
        string deviceId,
        string deviceName,
        DeviceCategory category,
        int? batteryPercent,
        bool isCharging,
        bool isConnected,
        bool isStandby,
        int? pollingRateHz = null)
    {
        if (!isConnected || !batteryPercent.HasValue)
            return (0, null, string.Empty);

        int pct = Math.Clamp(batteryPercent.Value, 0, 100);
        double baselineFullHours = GetBaselineFullBatteryHours(deviceName, category, pollingRateHz);

        if (!_trackers.TryGetValue(deviceId, out var tracker))
        {
            tracker = new DrainTracker
            {
                AnchorTime = DateTime.Now,
                AnchorPercent = pct
            };
            _trackers[deviceId] = tracker;
        }

        // Handle charging state
        if (isCharging)
        {
            // Reset discharge anchor whenever charging
            tracker.AnchorTime = DateTime.Now;
            tracker.AnchorPercent = pct;

            if (pct >= 100)
                return (tracker.LearnedFullHours ?? baselineFullHours, 0, Loc.Pick("已充满", "Fully charged"));

            // Typical wireless peripheral charges 0->100% in ~90-120 minutes depending on category
            double fullChargeMinutes = category switch
            {
                DeviceCategory.Earbuds => 55,
                DeviceCategory.Mouse => 85,
                DeviceCategory.Headset => 120,
                DeviceCategory.Gamepad => 150,
                DeviceCategory.Keyboard => 180,
                _ => 100
            };

            int minsToFull = Math.Max(1, (int)Math.Round(fullChargeMinutes * (100 - pct) / 100.0));
            return (tracker.LearnedFullHours ?? baselineFullHours, minsToFull, FormatTimeToFull(minsToFull));
        }

        // Discharging: learn actual drain rate if we observe >= 2% drop over >= 15 minutes (only while actively awake)
        if (!isStandby)
        {
            if (pct > tracker.AnchorPercent)
            {
                // Device was charged externally -> reset anchor
                tracker.AnchorTime = DateTime.Now;
                tracker.AnchorPercent = pct;
            }
            else if (pct <= tracker.AnchorPercent - 2)
            {
                double elapsedHours = (DateTime.Now - tracker.AnchorTime).TotalHours;
                int dropped = tracker.AnchorPercent - pct;
                if (elapsedHours >= 0.25 && elapsedHours <= 24.0)
                {
                    double observedFullHours = Math.Clamp(elapsedHours * (100.0 / dropped), 3.0, 240.0);
                    tracker.LearnedFullHours = tracker.LearnedFullHours.HasValue
                        ? (tracker.LearnedFullHours.Value * 0.65 + observedFullHours * 0.35)
                        : (baselineFullHours * 0.5 + observedFullHours * 0.5);

                    // Advance anchor for next measurement window
                    tracker.AnchorTime = DateTime.Now;
                    tracker.AnchorPercent = pct;
                }
            }
        }

        double effectiveFullHours = tracker.LearnedFullHours ?? baselineFullHours;
        double remainingHours = effectiveFullHours * (pct / 100.0);
        int remainingMinutes = Math.Max(1, (int)Math.Round(remainingHours * 60.0));

        return (effectiveFullHours, remainingMinutes, FormatRemainingDuration(remainingMinutes));
    }

    private static double GetBaselineFullBatteryHours(string name, DeviceCategory category, int? pollingRateHz)
    {
        string lower = name.ToLowerInvariant();

        // Razer Viper V4 Pro official specs: 180h @ 1000Hz, 45h @ 8000Hz
        if (lower.Contains("viper v4 pro"))
        {
            return pollingRateHz switch
            {
                >= 8000 => 45.0,
                >= 4000 => 72.0,
                >= 2000 => 115.0,
                >= 125 => 180.0,
                _ => 150.0
            };
        }

        // Razer Viper V3 Pro official specs: 95h @ 1000Hz, 17h @ 8000Hz
        if (lower.Contains("viper v3 pro"))
        {
            return pollingRateHz switch
            {
                >= 8000 => 17.0,
                >= 4000 => 30.0,
                >= 2000 => 55.0,
                >= 125 => 95.0,
                _ => 80.0
            };
        }

        // Logitech PRO X 2 DEX / SUPERLIGHT 2 official specs: 95h @ 1000Hz, ~24h @ 8000Hz
        if (lower.Contains("pro x 2 dex") || lower.Contains("superlight 2"))
        {
            return pollingRateHz switch
            {
                >= 8000 => 24.0,
                >= 4000 => 38.0,
                >= 2000 => 60.0,
                >= 125 => 95.0,
                _ => 85.0
            };
        }

        // Logitech popular models
        if (lower.Contains("pro x 2") && lower.Contains("lightspeed")) return 50.0;
        if (lower.Contains("superlight")) return 70.0;
        if (lower.Contains("g502 x")) return 90.0;
        if (lower.Contains("mx master")) return 120.0;
        if (lower.Contains("g733")) return 29.0;
        if (lower.Contains("g535")) return 33.0;
        if (lower.Contains("g435")) return 18.0;

        // Other Razer models
        if (lower.Contains("viper v2 pro") || lower.Contains("deathadder v3 pro"))
        {
            return pollingRateHz switch
            {
                >= 8000 => 17.0,
                >= 4000 => 28.0,
                >= 2000 => 52.0,
                _ => 90.0
            };
        }
        if (lower.Contains("basilisk v3 pro")) return 90.0;
        if (lower.Contains("blackshark v2 pro")) return 70.0;
        if (lower.Contains("barracuda")) return 40.0;

        // ASUS ROG / SteelSeries / Corsair / HyperX popular models
        if (lower.Contains("harpe ace") || lower.Contains("keris ii") || lower.Contains("gladius iii")) return 85.0;
        if (lower.Contains("rog azoth")) return 120.0;
        if (lower.Contains("arctis nova 7") || lower.Contains("arctis 7+")) return 38.0;
        if (lower.Contains("arctis nova 5")) return 60.0;
        if (lower.Contains("aerox")) return 80.0;
        if (lower.Contains("hs80 max")) return 65.0;
        if (lower.Contains("hs80") || lower.Contains("virtuoso") || lower.Contains("void")) return 20.0;
        if (lower.Contains("cloud alpha wireless")) return 260.0;
        if (lower.Contains("cloud iii wireless")) return 120.0;
        if (lower.Contains("cloud ii wireless") || lower.Contains("cloud flight")) return 30.0;

        // Gamepads
        if (lower.Contains("vader 5") || lower.Contains("vader 4") || lower.Contains("vader 3")) return 22.0;
        if (lower.Contains("apex 4") || lower.Contains("apex 5")) return 20.0;
        if (lower.Contains("xbox")) return 32.0;
        if (lower.Contains("dualsense")) return 11.0;
        if (lower.Contains("dualshock")) return 8.0;

        // Audio
        if (lower.Contains("airpods")) return 6.0;
        if (lower.Contains("wh-1000xm") || lower.Contains("quietcomfort")) return 30.0;
        if (lower.Contains("wf-1000xm")) return 8.0;

        return category switch
        {
            DeviceCategory.Mouse => 65.0,
            DeviceCategory.Headset => 35.0,
            DeviceCategory.Earbuds => 6.5,
            DeviceCategory.Gamepad => 22.0,
            DeviceCategory.Keyboard => 45.0,
            DeviceCategory.Speaker => 14.0,
            _ => 20.0
        };
    }

    private static string FormatRemainingDuration(int totalMinutes)
    {
        if (totalMinutes < 60)
        {
            return Loc.Pick($"约可用 {totalMinutes} 分钟", $"~{totalMinutes}m left");
        }

        double hours = totalMinutes / 60.0;
        if (hours < 10.0)
        {
            string h = hours.ToString("0.#");
            return Loc.Pick($"约可用 {h} 小时", $"~{h}h left");
        }

        int roundedHours = (int)Math.Round(hours);
        return Loc.Pick($"约可用 {roundedHours} 小时", $"~{roundedHours}h left");
    }

    private static string FormatTimeToFull(int minsToFull)
    {
        if (minsToFull < 60)
        {
            return Loc.Pick($"约 {minsToFull} 分钟充满", $"~{minsToFull}m to full");
        }

        double hours = minsToFull / 60.0;
        string h = hours.ToString("0.#");
        return Loc.Pick($"约 {h} 小时充满", $"~{h}h to full");
    }
}
