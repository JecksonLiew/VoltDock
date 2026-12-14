using System.Windows;
using VoltDock.Models;
using VoltDock.Native;
using VoltDock.Services;

namespace VoltDock.Windows;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settings;
    private readonly BatteryMonitorService _monitor;
    private readonly UpdateService _updater;
    private readonly Action _applyChangesCallback;
    private readonly Action _resetPositionsCallback;
    private readonly Action _checkUpdateCallback;
    private bool _isInitializing = true;

    public SettingsWindow(
        SettingsService settings,
        BatteryMonitorService monitor,
        UpdateService updater,
        Action applyChangesCallback,
        Action resetPositionsCallback,
        Action checkUpdateCallback)
    {
        InitializeComponent();
        _settings = settings;
        _monitor = monitor;
        _updater = updater;
        _applyChangesCallback = applyChangesCallback;
        _resetPositionsCallback = resetPositionsCallback;
        _checkUpdateCallback = checkUpdateCallback;

        LoadFromSettings();
        WireEvents();
        RefreshDiagnosticsView();
        ConfigPathHint.Text = $"VoltDock v{_updater.InstalledVersion} · Crafted by Jeckson";
        _isInitializing = false;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DwmHelper.ApplyGlassBackdrop(this, _settings.Current.IsDarkTheme, useWin11Acrylic: false);
    }

    private void LoadFromSettings()
    {
        var s = _settings.Current;
        ChkShowWidget.IsChecked = s.ShowDesktopWidget;
        ChkShowPill.IsChecked = s.ShowTaskbarPill;
        ChkAlwaysOnTop.IsChecked = s.WidgetAlwaysOnTop;
        ChkHideFullscreen.IsChecked = s.HidePillInFullscreen;
        ChkKeepIdleOnline.IsChecked = s.KeepIdleDevicesOnline;
        ChkHideStandbyPill.IsChecked = s.HideStandbyOnTaskbar;
        ChkHideStandbyWidget.IsChecked = s.HideStandbyInWidget;
        ChkShowDisconnected.IsChecked = s.ShowDisconnectedDevices;
        ChkDarkTheme.IsChecked = s.IsDarkTheme;
        CmbLanguage.SelectedIndex = s.Language.Equals("en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        SliderOpacity.Value = s.WidgetOpacity;
        OpacityValText.Text = $"{(int)Math.Round(s.WidgetOpacity * 100)}%";
        ChkFastCharge.IsChecked = s.FastChargeDetection;
        ChkLowBatteryAlert.IsChecked = s.EnableLowBatteryAlerts;
        SliderThreshold.Value = s.LowBatteryThreshold;
        ThresholdValText.Text = $"{s.LowBatteryThreshold}%";
        SliderInterval.Value = s.RefreshIntervalSeconds;
        IntervalValText.Text = $"{s.RefreshIntervalSeconds}s";
        ChkStartWithWindows.IsChecked = s.StartWithWindows;
        ChkAutoCheckUpdates.IsChecked = s.AutoCheckUpdates;
        TxtGitHubRepo.Text = _updater.EffectiveGitHubRepo;
        ChkDemoMode.IsChecked = s.DemoMode;
    }

    private void WireEvents()
    {
        RoutedEventHandler toggleHandler = (_, _) => SaveAndApply(rescan: false);
        ChkShowWidget.Checked += toggleHandler;
        ChkShowWidget.Unchecked += toggleHandler;
        ChkShowPill.Checked += toggleHandler;
        ChkShowPill.Unchecked += toggleHandler;
        ChkAlwaysOnTop.Checked += toggleHandler;
        ChkAlwaysOnTop.Unchecked += toggleHandler;
        ChkHideFullscreen.Checked += toggleHandler;
        ChkHideFullscreen.Unchecked += toggleHandler;
        ChkDarkTheme.Checked += toggleHandler;
        ChkDarkTheme.Unchecked += toggleHandler;
        ChkFastCharge.Checked += toggleHandler;
        ChkFastCharge.Unchecked += toggleHandler;
        ChkLowBatteryAlert.Checked += toggleHandler;
        ChkLowBatteryAlert.Unchecked += toggleHandler;
        ChkAutoCheckUpdates.Checked += toggleHandler;
        ChkAutoCheckUpdates.Unchecked += toggleHandler;

        RoutedEventHandler rescanHandler = (_, _) => SaveAndApply(rescan: true);
        ChkKeepIdleOnline.Checked += rescanHandler;
        ChkKeepIdleOnline.Unchecked += rescanHandler;
        ChkHideStandbyPill.Checked += rescanHandler;
        ChkHideStandbyPill.Unchecked += rescanHandler;
        ChkHideStandbyWidget.Checked += rescanHandler;
        ChkHideStandbyWidget.Unchecked += rescanHandler;
        ChkShowDisconnected.Checked += rescanHandler;
        ChkShowDisconnected.Unchecked += rescanHandler;
        ChkDemoMode.Checked += rescanHandler;
        ChkDemoMode.Unchecked += rescanHandler;

        ChkStartWithWindows.Checked += (_, _) => { if (!_isInitializing) _settings.SetStartWithWindows(true); };
        ChkStartWithWindows.Unchecked += (_, _) => { if (!_isInitializing) _settings.SetStartWithWindows(false); };

        CmbLanguage.SelectionChanged += (_, _) => SaveAndApply(rescan: false);
        TxtGitHubRepo.LostFocus += (_, _) => SaveAndApply(rescan: false);

        SliderOpacity.ValueChanged += (_, _) =>
        {
            OpacityValText.Text = $"{(int)Math.Round(SliderOpacity.Value * 100)}%";
            SaveAndApply(rescan: false);
        };

        SliderThreshold.ValueChanged += (_, _) =>
        {
            ThresholdValText.Text = $"{(int)SliderThreshold.Value}%";
            SaveAndApply(rescan: false);
        };

        SliderInterval.ValueChanged += (_, _) =>
        {
            IntervalValText.Text = $"{(int)SliderInterval.Value}s";
            SaveAndApply(rescan: false);
        };
    }

    private async void SaveAndApply(bool rescan)
    {
        if (_isInitializing) return;

        var s = _settings.Current;
        s.ShowDesktopWidget = ChkShowWidget.IsChecked == true;
        s.ShowTaskbarPill = ChkShowPill.IsChecked == true;
        s.WidgetAlwaysOnTop = ChkAlwaysOnTop.IsChecked == true;
        s.HidePillInFullscreen = ChkHideFullscreen.IsChecked == true;
        s.KeepIdleDevicesOnline = ChkKeepIdleOnline.IsChecked == true;
        s.HideStandbyOnTaskbar = ChkHideStandbyPill.IsChecked == true;
        s.HideStandbyInWidget = ChkHideStandbyWidget.IsChecked == true;
        s.ShowDisconnectedDevices = ChkShowDisconnected.IsChecked == true;
        s.IsDarkTheme = ChkDarkTheme.IsChecked == true;
        s.Language = CmbLanguage.SelectedIndex == 1 ? "en" : "zh";
        s.WidgetOpacity = Math.Round(SliderOpacity.Value, 2);
        s.FastChargeDetection = ChkFastCharge.IsChecked == true;
        s.EnableLowBatteryAlerts = ChkLowBatteryAlert.IsChecked == true;
        s.LowBatteryThreshold = (int)SliderThreshold.Value;
        s.RefreshIntervalSeconds = (int)SliderInterval.Value;
        s.AutoCheckUpdates = ChkAutoCheckUpdates.IsChecked == true;
        s.GitHubRepo = TxtGitHubRepo.Text.Trim();
        s.DemoMode = ChkDemoMode.IsChecked == true;

        _settings.Save();
        _applyChangesCallback();

        if (rescan)
        {
            await _monitor.RefreshAsync();
            RefreshDiagnosticsView();
        }
    }

    private void RefreshDiagnosticsView()
    {
        DiagnosticsBox.Text = _monitor.LastDiagnostics.Count > 0
            ? string.Join(Environment.NewLine, _monitor.LastDiagnostics)
            : "暂无扫描日志，请点击右上角“重新扫描硬件”。";
    }

    private async void CopyDiagBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string text = DiagnosticsBox.Text ?? string.Empty;
            if (!string.IsNullOrEmpty(text))
                System.Windows.Clipboard.SetText(text);

            CopyDiagBtn.Content = Loc.Pick("已复制 ✓", "Copied ✓");
            await Task.Delay(1500);
            CopyDiagBtn.SetResourceReference(ContentProperty, "Str_BtnCopyAll");
        }
        catch { }
    }

    private async void RescanDiagBtn_Click(object sender, RoutedEventArgs e)
    {
        // If Demo Mode is currently enabled, automatically disable it when user explicitly requests a real hardware scan
        if (_settings.Current.DemoMode)
        {
            _isInitializing = true;
            ChkDemoMode.IsChecked = false;
            _isInitializing = false;
            _settings.Current.DemoMode = false;
            _settings.Save();
            _applyChangesCallback();
        }

        DiagnosticsBox.Text = Loc.Pick(
            "正在扫描蓝牙 / BLE GATT / Logitech HID++ & Centurion / Razer HID / 游戏手柄...",
            "Scanning Bluetooth / BLE GATT / Logitech HID++ & Centurion / Razer HID / Gamepads...");
        await _monitor.RefreshAsync();
        RefreshDiagnosticsView();
    }

    private void CheckUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        _checkUpdateCallback();
    }

    private async void RestoreHiddenBtn_Click(object sender, RoutedEventArgs e)
    {
        foreach (var ov in _settings.Current.DeviceOverrides.Values)
            ov.IsHidden = false;
        _settings.Save();
        await _monitor.RefreshAsync();
        System.Windows.MessageBox.Show(
            Loc.Pick("已恢复所有隐藏设备。", "All hidden devices have been restored."),
            "VoltDock", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void TestAlertBtn_Click(object sender, RoutedEventArgs e)
    {
        var sample = _monitor.Devices.FirstOrDefault(d => d.IsConnected) ?? new DeviceBatteryInfo
        {
            Name = "Razer Viper V4 Pro",
            Category = DeviceCategory.Mouse,
            BatteryPercent = 15,
            IsConnected = true
        };
        var toast = new LowBatteryToastWindow(new DeviceBatteryInfo
        {
            Name = sample.DisplayName,
            Category = sample.Category,
            BatteryPercent = Math.Min(sample.BatteryPercent ?? 15, _settings.Current.LowBatteryThreshold),
            IsConnected = true
        });
        toast.Show();
    }

    private void ResetPosBtn_Click(object sender, RoutedEventArgs e)
    {
        _resetPositionsCallback();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
}
