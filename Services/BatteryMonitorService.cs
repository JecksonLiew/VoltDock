using System.Collections.ObjectModel;
using System.Windows;
using VoltDock.Models;

namespace VoltDock.Services;

public class BatteryMonitorService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly List<IBatteryProvider> _providers;
    private readonly List<IBatteryProvider> _fastHidProviders;
    private readonly BatteryRuntimeEstimator _runtimeEstimator = new();
    private readonly SemaphoreSlim _scanLock = new(1, 1);
    private readonly Dictionary<string, DateTime> _alertCooldowns = new();
    private CancellationTokenSource? _loopCts;

    public ObservableCollection<DeviceBatteryInfo> Devices { get; } = new();
    public List<string> LastDiagnostics { get; private set; } = new();
    public DateTime LastUpdated { get; private set; } = DateTime.MinValue;
    public bool IsScanning { get; private set; }

    public event Action? DevicesUpdated;
    public event Action<DeviceBatteryInfo>? LowBatteryAlert;

    public BatteryMonitorService(SettingsService settings)
    {
        _settings = settings;
        foreach (var snap in _settings.Current.KnownDevices)
        {
            _runtimeEstimator.SeedLearnedHours(snap.Id, snap.EstimatedFullHours);
        }
        var logi = new LogitechHidppProvider();
        var razer = new RazerHidProvider();
        var rog = new AsusRogHidProvider();
        var ss = new SteelSeriesHidProvider();
        var corsair = new CorsairHidProvider();
        var hyperx = new HyperXHidProvider();

        _fastHidProviders = new List<IBatteryProvider>
        {
            logi, razer, rog, ss, corsair, hyperx
        };

        _providers = new List<IBatteryProvider>
        {
            new WindowsBluetoothProvider(),
            new BleGattBatteryProvider(),
            logi,
            razer,
            rog,
            ss,
            corsair,
            hyperx,
            new GamepadBatteryProvider()
        };
    }

    public void Start()
    {
        Stop();
        _loopCts = new CancellationTokenSource();
        var token = _loopCts.Token;

        _ = Task.Run(async () =>
        {
            // Immediate initial full scan
            await RefreshAsync();

            var lastFullScan = DateTime.UtcNow;

            while (!token.IsCancellationRequested)
            {
                int fullIntervalSec = Math.Clamp(_settings.Current.RefreshIntervalSeconds, 3, 300);
                bool fastMode = _settings.Current.FastChargeDetection && !_settings.Current.DemoMode;
                int stepMs = fastMode ? Math.Min(2500, fullIntervalSec * 1000) : fullIntervalSec * 1000;

                try
                {
                    await Task.Delay(stepMs, token);

                    if ((DateTime.UtcNow - lastFullScan).TotalSeconds >= fullIntervalSec)
                    {
                        await RefreshAsync();
                        lastFullScan = DateTime.UtcNow;
                    }
                    else if (fastMode)
                    {
                        await FastChargePollAsync();
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, token);
    }

    /// <summary>
    /// Ultra-lightweight (~25ms) poll of 2.4G HID receivers only, skipping heavy Windows PnP full-tree scans.
    /// Detects wall-charger / dock / USB-C charging changes within ~2.5 seconds with negligible CPU.
    /// </summary>
    public async Task FastChargePollAsync()
    {
        if (_settings.Current.DemoMode) return;
        if (!await _scanLock.WaitAsync(0)) return;

        try
        {
            var fastReadings = await Task.Run(() =>
            {
                var found = new List<BatteryReading>();
                var dummyDiag = new List<string>();
                foreach (var provider in _fastHidProviders)
                {
                    var task = Task.Run(() => provider.QueryDevices(dummyDiag));
                    try
                    {
                        if (task.Wait(TimeSpan.FromMilliseconds(1500)))
                            found.AddRange(task.Result);
                    }
                    catch { }
                }
                return found;
            });

            if (fastReadings.Count == 0) return;

            await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
            {
                bool anyChanged = false;
                bool wokeHiddenDevice = false;

                foreach (var r in fastReadings)
                {
                    if (!r.IsConnected || !r.BatteryPercent.HasValue) continue;

                    string rNorm = DeviceClassifier.NormalizeKey(r.Name);
                    var model = Devices.FirstOrDefault(d =>
                        d.Id.Equals(r.Id, StringComparison.OrdinalIgnoreCase) ||
                        DeviceClassifier.NormalizeKey(d.Name) == rNorm);

                    if (model == null)
                    {
                        // A previously hidden/sleeping device just woke up!
                        wokeHiddenDevice = true;
                        continue;
                    }

                    bool stateChanged =
                        model.IsCharging != r.IsCharging ||
                        model.BatteryPercent != r.BatteryPercent ||
                        (r.PollingRateHz.HasValue && model.PollingRateHz != r.PollingRateHz) ||
                        model.IsStandby ||
                        !model.IsConnected;

                    if (stateChanged)
                    {
                        model.IsConnected = true;
                        model.IsStandby = false;
                        model.IsCharging = r.IsCharging;
                        model.BatteryPercent = r.BatteryPercent;
                        if (r.PollingRateHz.HasValue) model.PollingRateHz = r.PollingRateHz;
                        model.LastSeen = DateTime.Now;

                        var est = _runtimeEstimator.Estimate(
                            model.Id, model.Name, model.Category,
                            model.BatteryPercent, model.IsCharging, true, false, model.PollingRateHz);
                        model.RemainingTimeText = est.DisplayText;
                        anyChanged = true;
                    }
                }

                if (anyChanged)
                {
                    LastUpdated = DateTime.Now;
                    DevicesUpdated?.Invoke();
                }

                if (wokeHiddenDevice)
                {
                    _ = Task.Run(() => RefreshAsync());
                }
            });
        }
        finally
        {
            _scanLock.Release();
        }
    }

    public void Stop()
    {
        _loopCts?.Cancel();
        _loopCts?.Dispose();
        _loopCts = null;
    }

    public async Task RefreshAsync()
    {
        if (!await _scanLock.WaitAsync(0))
            return;

        IsScanning = true;
        try
        {
            var diagnostics = new List<string>
            {
                $"[{DateTime.Now:HH:mm:ss}] 开始扫描外设电量 (DemoMode={_settings.Current.DemoMode})"
            };

            List<BatteryReading> mergedReadings;
            if (_settings.Current.DemoMode)
            {
                mergedReadings = BuildDemoReadings();
                diagnostics.Add("[Demo] 已启用演示数据模式 (Logitech / Razer / Xbox)");
            }
            else
            {
                mergedReadings = await Task.Run(() => RunAllProvidersAndMerge(diagnostics));
            }

            LastDiagnostics = diagnostics;
            LastUpdated = DateTime.Now;

            await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
            {
                SyncObservableCollection(mergedReadings);
                DevicesUpdated?.Invoke();
            });
        }
        finally
        {
            IsScanning = false;
            _scanLock.Release();
        }
    }

    private List<BatteryReading> RunAllProvidersAndMerge(List<string> diagnostics)
    {
        var rawReadings = new List<BatteryReading>();

        foreach (var provider in _providers)
        {
            var providerDiag = new List<string>();
            var queryTask = Task.Run(() => provider.QueryDevices(providerDiag));
            try
            {
                if (queryTask.Wait(TimeSpan.FromSeconds(4)))
                {
                    rawReadings.AddRange(queryTask.Result);
                    diagnostics.AddRange(providerDiag);
                }
                else
                {
                    diagnostics.Add($"[{provider.ProviderName}] 扫描超时 (>4s)，已跳过避免阻塞");
                }
            }
            catch (Exception ex)
            {
                diagnostics.Add($"[{provider.ProviderName}] Exception: {ex.GetBaseException().Message}");
            }
        }

        // Deduplicate & merge by ContainerKey or normalized name
        var merged = new List<BatteryReading>();
        foreach (var reading in rawReadings)
        {
            int existingIdx = FindMatchIndex(merged, reading);
            if (existingIdx < 0)
            {
                merged.Add(reading);
            }
            else
            {
                merged[existingIdx] = MergeReadings(merged[existingIdx], reading);
            }
        }

        // Merge with known historical devices so recently used offline peripherals still show as Disconnected
        var known = _settings.Current.KnownDevices;
        bool knownChanged = false;

        foreach (var item in merged.Where(r => r.IsConnected && r.BatteryPercent.HasValue))
        {
            var snap = known.FirstOrDefault(k =>
                k.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase) ||
                DeviceClassifier.NormalizeKey(k.Name) == DeviceClassifier.NormalizeKey(item.Name));

            if (snap == null)
            {
                known.Add(new KnownDeviceSnapshot
                {
                    Id = item.Id,
                    Name = item.Name,
                    Vendor = item.Vendor,
                    Category = item.Category,
                    Protocol = item.Protocol,
                    LastBatteryPercent = item.BatteryPercent,
                    LastPollingRateHz = item.PollingRateHz,
                    LastSeen = DateTime.Now
                });
                knownChanged = true;
            }
            else
            {
                snap.Name = item.Name;
                snap.Vendor = item.Vendor;
                snap.Category = item.Category;
                snap.Protocol = item.Protocol;
                snap.LastBatteryPercent = item.BatteryPercent;
                if (item.PollingRateHz.HasValue) snap.LastPollingRateHz = item.PollingRateHz;
                snap.LastSeen = DateTime.Now;
                knownChanged = true;
            }
        }

        // Prune very old snapshots (> 30 days)
        known.RemoveAll(k => (DateTime.Now - k.LastSeen).TotalDays > 30);

        if (knownChanged)
            _settings.Save();

        // Preserve standby state for recently active 2.4G devices that temporarily entered idle sleep.
        // Explicitly disconnected Bluetooth devices (Windows Aep_IsConnected == false) remain Disconnected.
        bool keepIdle = _settings.Current.KeepIdleDevicesOnline;
        for (int i = 0; i < merged.Count; i++)
        {
            var r = merged[i];
            if (!r.IsConnected && keepIdle &&
                r.Protocol is not (ConnectionProtocol.Bluetooth or ConnectionProtocol.BluetoothLE))
            {
                var snap = known.FirstOrDefault(k =>
                    k.LastBatteryPercent.HasValue &&
                    (DateTime.Now - k.LastSeen).TotalHours <= 12 &&
                    (k.Id.Equals(r.Id, StringComparison.OrdinalIgnoreCase) ||
                     DeviceClassifier.NormalizeKey(k.Name) == DeviceClassifier.NormalizeKey(r.Name)));

                if (snap != null)
                {
                    merged[i] = r with
                    {
                        BatteryPercent = snap.LastBatteryPercent,
                        IsConnected = true,
                        IsStandby = true,
                        IsCharging = false,
                        PollingRateHz = r.PollingRateHz ?? snap.LastPollingRateHz
                    };
                }
            }
        }

        // Add offline/standby historical devices that aren't already present
        foreach (var snap in known)
        {
            bool alreadyExists = merged.Any(m =>
                m.Id.Equals(snap.Id, StringComparison.OrdinalIgnoreCase) ||
                DeviceClassifier.NormalizeKey(m.Name) == DeviceClassifier.NormalizeKey(snap.Name));

            if (!alreadyExists)
            {
                bool retainAsStandby = keepIdle && snap.LastBatteryPercent.HasValue &&
                                       (DateTime.Now - snap.LastSeen).TotalHours <= 12;

                merged.Add(new BatteryReading(
                    Id: snap.Id,
                    Name: snap.Name,
                    Vendor: snap.Vendor,
                    Category: snap.Category,
                    Protocol: snap.Protocol,
                    BatteryPercent: retainAsStandby ? snap.LastBatteryPercent : null,
                    IsCharging: false,
                    IsConnected: retainAsStandby,
                    ProviderSource: retainAsStandby ? "休眠待机保持" : "历史记录",
                    IsStandby: retainAsStandby,
                    PollingRateHz: retainAsStandby ? snap.LastPollingRateHz : null
                ));
            }
        }

        diagnostics.Add($"[{DateTime.Now:HH:mm:ss}] 扫描完成：共识别 {merged.Count} 台设备（在线 {merged.Count(m => m.IsConnected)} 台）");
        return merged;
    }

    private static int FindMatchIndex(List<BatteryReading> list, BatteryReading candidate)
    {
        string candNorm = DeviceClassifier.NormalizeKey(candidate.Name);

        for (int i = 0; i < list.Count; i++)
        {
            var existing = list[i];
            if (existing.Id.Equals(candidate.Id, StringComparison.OrdinalIgnoreCase))
                return i;

            if (!string.IsNullOrEmpty(existing.ContainerKey) &&
                !string.IsNullOrEmpty(candidate.ContainerKey) &&
                existing.ContainerKey.Equals(candidate.ContainerKey, StringComparison.OrdinalIgnoreCase))
                return i;

            string existNorm = DeviceClassifier.NormalizeKey(existing.Name);
            if (!string.IsNullOrEmpty(candNorm) && candNorm == existNorm)
                return i;

            // Special case: XInput "Xbox Wireless Controller" matches Bluetooth "Xbox Wireless Controller"
            if (existing.Category == DeviceCategory.Gamepad && candidate.Category == DeviceCategory.Gamepad &&
                existNorm.Contains("xbox") && candNorm.Contains("xbox"))
                return i;
        }

        return -1;
    }

    private static BatteryReading MergeReadings(BatteryReading a, BatteryReading b)
    {
        // Choose best battery value: connected with exact % wins over coarse or null
        int? battery = a.BatteryPercent;
        bool isExact = a.IsExactPercent;
        string source = a.ProviderSource;

        if (b.BatteryPercent.HasValue)
        {
            bool bBetter = !a.BatteryPercent.HasValue ||
                           (b.IsExactPercent && !a.IsExactPercent) ||
                           (b.IsConnected && !a.IsConnected);
            if (bBetter)
            {
                battery = b.BatteryPercent;
                isExact = b.IsExactPercent;
                source = $"{a.ProviderSource} + {b.ProviderSource}";
            }
        }

        // Prefer dedicated 2.4GHz protocol badge when HID++ / Razer detects it
        ConnectionProtocol proto = a.Protocol is ConnectionProtocol.Lightspeed24G or ConnectionProtocol.RazerHyperSpeed
            ? a.Protocol
            : b.Protocol is ConnectionProtocol.Lightspeed24G or ConnectionProtocol.RazerHyperSpeed
                ? b.Protocol
                : a.Protocol != ConnectionProtocol.Unknown ? a.Protocol : b.Protocol;

        // Prefer richer name (longer non-generic product name)
        string name = a.Name.Length >= b.Name.Length ? a.Name : b.Name;
        string vendor = !string.IsNullOrWhiteSpace(a.Vendor) ? a.Vendor : b.Vendor;
        DeviceCategory cat = a.Category != DeviceCategory.BluetoothOther ? a.Category : b.Category;

        return new BatteryReading(
            Id: a.Id,
            Name: name,
            Vendor: vendor,
            Category: cat,
            Protocol: proto,
            BatteryPercent: battery,
            IsCharging: a.IsCharging || b.IsCharging,
            IsConnected: a.IsConnected || b.IsConnected,
            ProviderSource: source,
            IsExactPercent: isExact,
            ContainerKey: a.ContainerKey ?? b.ContainerKey,
            PollingRateHz: a.PollingRateHz ?? b.PollingRateHz
        );
    }

    private void SyncObservableCollection(List<BatteryReading> readings)
    {
        var overrides = _settings.Current.DeviceOverrides;
        var customOrder = _settings.Current.DeviceOrder;

        // Build lookup for user's custom priority order
        var orderMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < customOrder.Count; i++)
        {
            if (!orderMap.ContainsKey(customOrder[i]))
                orderMap[customOrder[i]] = i;
        }

        // Apply user overrides & sort:
        // 1. Connected/Standby first, Disconnected last
        // 2. User's custom drag/priority order (exact index in DeviceOrder)
        // 3. Fallback default category order + name
        var ordered = readings
            .Select(r =>
            {
                overrides.TryGetValue(r.Id, out var ov);
                int customIdx = orderMap.TryGetValue(r.Id, out int idx) ? idx : int.MaxValue;
                return (Reading: r, Override: ov, CustomIdx: customIdx);
            })
            .Where(x => x.Override?.IsHidden != true)
            .Where(x => !_settings.Current.HideStandbyInWidget || !x.Reading.IsStandby)
            .Where(x => _settings.Current.ShowDisconnectedDevices || x.Reading.IsConnected)
            .OrderByDescending(x => x.Reading.IsConnected)
            .ThenBy(x => x.CustomIdx)
            .ThenByDescending(x => x.Reading.BatteryPercent.HasValue)
            .ThenBy(x => GetCategorySortOrder(x.Override?.CategoryOverride ?? x.Reading.Category))
            .ThenBy(x => x.Override?.CustomName ?? x.Reading.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var existingById = Devices.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
        var desiredIds = new HashSet<string>(ordered.Select(x => x.Reading.Id), StringComparer.OrdinalIgnoreCase);

        // Remove stale entries
        for (int i = Devices.Count - 1; i >= 0; i--)
        {
            if (!desiredIds.Contains(Devices[i].Id))
                Devices.RemoveAt(i);
        }

        // Update or insert in sorted order
        for (int targetIndex = 0; targetIndex < ordered.Count; targetIndex++)
        {
            var (r, ov, _) = ordered[targetIndex];
            if (existingById.TryGetValue(r.Id, out var model))
            {
                model.Name = r.Name;
                model.CustomName = ov?.CustomName;
                model.CustomColorHex = ov?.CustomColorHex;
                model.Vendor = r.Vendor;
                model.Category = ov?.CategoryOverride ?? r.Category;
                model.Protocol = r.Protocol;
                model.BatteryPercent = r.BatteryPercent;
                model.IsCharging = r.IsCharging;
                model.IsConnected = r.IsConnected;
                model.IsStandby = r.IsStandby;
                model.PollingRateHz = r.PollingRateHz;
                model.IsPinnedToTaskbar = ov?.IsPinnedToTaskbar ?? true;
                model.ProviderSource = r.ProviderSource;
                model.IsExactPercent = r.IsExactPercent;
                if (r.IsConnected) model.LastSeen = DateTime.Now;

                var est = _runtimeEstimator.Estimate(model.Id, model.Name, model.Category, model.BatteryPercent, model.IsCharging, model.IsConnected, model.IsStandby, model.PollingRateHz);
                model.RemainingTimeText = est.DisplayText;
                SaveEstimatedFullHours(model.Id, est.FullHours);

                int currentIdx = Devices.IndexOf(model);
                if (currentIdx != targetIndex && currentIdx >= 0)
                    Devices.Move(currentIdx, targetIndex);
            }
            else
            {
                model = new DeviceBatteryInfo
                {
                    Id = r.Id,
                    Name = r.Name,
                    CustomName = ov?.CustomName,
                    CustomColorHex = ov?.CustomColorHex,
                    Vendor = r.Vendor,
                    Category = ov?.CategoryOverride ?? r.Category,
                    Protocol = r.Protocol,
                    BatteryPercent = r.BatteryPercent,
                    IsCharging = r.IsCharging,
                    IsConnected = r.IsConnected,
                    IsStandby = r.IsStandby,
                    PollingRateHz = r.PollingRateHz,
                    IsPinnedToTaskbar = ov?.IsPinnedToTaskbar ?? true,
                    ProviderSource = r.ProviderSource,
                    IsExactPercent = r.IsExactPercent,
                    LastSeen = DateTime.Now
                };
                var est = _runtimeEstimator.Estimate(model.Id, model.Name, model.Category, model.BatteryPercent, model.IsCharging, model.IsConnected, model.IsStandby, model.PollingRateHz);
                model.RemainingTimeText = est.DisplayText;
                SaveEstimatedFullHours(model.Id, est.FullHours);
                Devices.Insert(targetIndex, model);
            }

            CheckLowBatteryAlert(model);
        }
    }

    private void CheckLowBatteryAlert(DeviceBatteryInfo device)
    {
        if (!_settings.Current.EnableLowBatteryAlerts) return;
        if (!device.IsConnected || device.IsCharging || !device.BatteryPercent.HasValue) return;

        int threshold = _settings.Current.LowBatteryThreshold;
        int pct = device.BatteryPercent.Value;

        if (pct > threshold + 10)
        {
            _alertCooldowns.Remove(device.Id);
            return;
        }

        if (pct <= threshold)
        {
            if (_alertCooldowns.TryGetValue(device.Id, out var lastAlert) &&
                (DateTime.Now - lastAlert).TotalMinutes < 30)
            {
                return;
            }

            _alertCooldowns[device.Id] = DateTime.Now;
            LowBatteryAlert?.Invoke(device);
        }
    }

    /// <summary>
    /// Moves a device to a specific index in the current visual list and persists the custom priority order.
    /// </summary>
    public void ReorderDevice(string sourceDeviceId, int targetIndex)
    {
        int oldIndex = -1;
        for (int i = 0; i < Devices.Count; i++)
        {
            if (Devices[i].Id.Equals(sourceDeviceId, StringComparison.OrdinalIgnoreCase))
            {
                oldIndex = i;
                break;
            }
        }

        if (oldIndex < 0) return;
        targetIndex = Math.Clamp(targetIndex, 0, Devices.Count - 1);
        if (oldIndex == targetIndex) return;

        Devices.Move(oldIndex, targetIndex);
        PersistCurrentOrder();
        DevicesUpdated?.Invoke();
    }

    public void MoveDeviceRelative(string deviceId, int delta)
    {
        int idx = -1;
        for (int i = 0; i < Devices.Count; i++)
        {
            if (Devices[i].Id.Equals(deviceId, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
                break;
            }
        }

        if (idx < 0) return;
        ReorderDevice(deviceId, idx + delta);
    }

    public void MoveDeviceToTop(string deviceId)
    {
        ReorderDevice(deviceId, 0);
    }

    public void RefreshLocalizedTexts()
    {
        foreach (var d in Devices)
        {
            var est = _runtimeEstimator.Estimate(d.Id, d.Name, d.Category, d.BatteryPercent, d.IsCharging, d.IsConnected, d.IsStandby, d.PollingRateHz);
            d.RemainingTimeText = est.DisplayText;
            d.RefreshLocalizedStrings();
        }
        DevicesUpdated?.Invoke();
    }

    private void SaveEstimatedFullHours(string deviceId, double fullHours)
    {
        if (fullHours <= 1.0) return;
        var snap = _settings.Current.KnownDevices.FirstOrDefault(k =>
            k.Id.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
        if (snap != null && (!snap.EstimatedFullHours.HasValue || Math.Abs(snap.EstimatedFullHours.Value - fullHours) > 1.5))
        {
            snap.EstimatedFullHours = Math.Round(fullHours, 1);
        }
    }

    private void PersistCurrentOrder()
    {
        var currentIds = Devices.Select(d => d.Id).ToList();
        // Preserve any currently unseen IDs after the active ones
        foreach (string oldId in _settings.Current.DeviceOrder)
        {
            if (!currentIds.Contains(oldId, StringComparer.OrdinalIgnoreCase))
                currentIds.Add(oldId);
        }
        _settings.Current.DeviceOrder = currentIds;
        _settings.Save();
    }

    private static int GetCategorySortOrder(DeviceCategory cat) => cat switch
    {
        DeviceCategory.Headset => 0,
        DeviceCategory.Earbuds => 1,
        DeviceCategory.Mouse => 2,
        DeviceCategory.Gamepad => 3,
        DeviceCategory.Keyboard => 4,
        DeviceCategory.Speaker => 5,
        _ => 6
    };

    private static List<BatteryReading> BuildDemoReadings() => new()
    {
        new("demo_gprox2", "Logitech G PRO X 2 LIGHTSPEED", "Logitech", DeviceCategory.Headset, ConnectionProtocol.Lightspeed24G, 79, false, true, "Demo"),
        new("demo_prox2dex", "PRO X 2 DEX", "Logitech", DeviceCategory.Mouse, ConnectionProtocol.Lightspeed24G, 93, true, true, "Demo", PollingRateHz: 4000),
        new("demo_viperv4", "Razer Viper V4 Pro", "Razer", DeviceCategory.Mouse, ConnectionProtocol.RazerHyperSpeed, 91, false, true, "Demo", PollingRateHz: 1000),
        new("demo_airpods", "AirPods Pro 2", "Apple", DeviceCategory.Earbuds, ConnectionProtocol.Bluetooth, 18, false, true, "Demo"),
        new("demo_xbox", "Xbox Wireless Controller", "Microsoft", DeviceCategory.Gamepad, ConnectionProtocol.XboxWireless, null, false, false, "Demo")
    };

    public void Dispose()
    {
        Stop();
        _scanLock.Dispose();
    }
}
