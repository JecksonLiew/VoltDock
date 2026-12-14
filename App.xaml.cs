using System.Drawing;
using System.IO;
using System.Windows;
using VoltDock.Models;
using VoltDock.Services;
using VoltDock.Windows;
using WinForms = System.Windows.Forms;

namespace VoltDock;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private SettingsService _settings = null!;
    private BatteryMonitorService _monitor = null!;
    private UpdateService _updater = null!;
    private DesktopWidgetWindow _widgetWindow = null!;
    private TaskbarPillWindow _pillWindow = null!;
    private SettingsWindow? _settingsWindow;
    private UpdatePromptWindow? _updatePromptWindow;
    private WinForms.NotifyIcon? _trayIcon;
    private Icon? _currentTrayIcon;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, exArgs) =>
        {
            LogCrash("DispatcherUnhandledException", exArgs.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, exArgs) =>
        {
            if (exArgs.ExceptionObject is Exception ex)
                LogCrash("AppDomainUnhandledException", ex);
        };

        bool smokeTest = e.Args.Any(a => a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase));

        if (!smokeTest)
        {
            _singleInstanceMutex = new Mutex(true, "VoltDock_SingleInstance_Mutex_v1", out bool createdNew);
            if (!createdNew)
            {
                Shutdown();
                return;
            }
        }

        _settings = new SettingsService();
        if (smokeTest)
            _settings.Current.DemoMode = true;

        Loc.CurrentLanguage = _settings.Current.Language;
        ApplyThemeAndLanguageDictionaries(_settings.Current.IsDarkTheme, _settings.Current.Language);

        _monitor = new BatteryMonitorService(_settings);
        _monitor.DevicesUpdated += UpdateTrayIconAndTooltip;
        _monitor.LowBatteryAlert += ShowLowBatteryToast;

        _updater = new UpdateService(_settings);
        _updater.UpdateAvailable += ShowUpdatePrompt;

        _widgetWindow = new DesktopWidgetWindow(
            _monitor,
            _settings,
            OpenSettings,
            ToggleTheme,
            () => _pillWindow.SyncPinnedDevices());

        _pillWindow = new TaskbarPillWindow(
            _monitor,
            _settings,
            ToggleWidgetVisibility,
            OpenSettings);

        InitializeTrayIcon();

        bool startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if ((_settings.Current.ShowDesktopWidget && !startMinimized) || smokeTest)
            _widgetWindow.Show();

        if (_settings.Current.ShowTaskbarPill || smokeTest)
            _pillWindow.Show();

        _monitor.Start();
        if (!smokeTest)
            _updater.Start();

        if (smokeTest)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(1500);
                await Dispatcher.InvokeAsync(() =>
                {
                    // Test toggling Compact mode + English + Light theme live!
                    _settings.Current.CompactMode = true;
                    _settings.Current.Language = "en";
                    ApplyAllVisualSettings();
                });
                await Task.Delay(600);
                await Dispatcher.InvokeAsync(() =>
                {
                    _settings.Current.CompactMode = false;
                    _settings.Current.Language = "zh";
                    _settings.Current.DemoMode = false;
                    ExitApplication();
                });
            });
        }
    }

    private static void LogCrash(string kind, Exception ex)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "VoltDock");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "crash.log");
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {kind}: {ex}\r\n\r\n");
        }
        catch { }
    }

    private void InitializeTrayIcon()
    {
        _currentTrayIcon = IconGenerator.CreateTrayIcon(null, false);
        _trayIcon = new WinForms.NotifyIcon
        {
            Icon = _currentTrayIcon,
            Text = "VoltDock · by Jeckson",
            Visible = true
        };

        RebuildTrayContextMenu();
        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == WinForms.MouseButtons.Left)
                Dispatcher.Invoke(ToggleWidgetVisibility);
        };
    }

    private void RebuildTrayContextMenu()
    {
        if (_trayIcon == null) return;

        var menu = new WinForms.ContextMenuStrip();
        var itemToggleWidget = new WinForms.ToolStripMenuItem(Loc.Pick("显示 / 隐藏桌面小组件", "Show / Hide Desktop Widget"));
        itemToggleWidget.Click += (_, _) => Dispatcher.Invoke(ToggleWidgetVisibility);

        var itemTogglePill = new WinForms.ToolStripMenuItem(Loc.Pick("显示 / 隐藏任务栏胶囊", "Show / Hide Taskbar Pill"));
        itemTogglePill.Click += (_, _) => Dispatcher.Invoke(TogglePillVisibility);

        var itemRefresh = new WinForms.ToolStripMenuItem(Loc.Pick("立即刷新电量", "Refresh Now"));
        itemRefresh.Click += async (_, _) => await _monitor.RefreshAsync();

        var itemTheme = new WinForms.ToolStripMenuItem(Loc.Pick("切换深色毛玻璃 / 浅色主题", "Switch Dark / Light Theme"));
        itemTheme.Click += (_, _) => Dispatcher.Invoke(ToggleTheme);

        var itemLang = new WinForms.ToolStripMenuItem(Loc.Pick("Switch to English", "切换为简体中文"));
        itemLang.Click += (_, _) => Dispatcher.Invoke(ToggleLanguage);

        var itemSettings = new WinForms.ToolStripMenuItem(Loc.Pick("偏好设置与诊断...", "Preferences & Diagnostics..."));
        itemSettings.Click += (_, _) => Dispatcher.Invoke(OpenSettings);

        var itemCheckUpdate = new WinForms.ToolStripMenuItem(Loc.Pick("检查更新", "Check for Updates"));
        itemCheckUpdate.Click += async (_, _) => await ManualCheckUpdatesAsync();

        var itemExit = new WinForms.ToolStripMenuItem(Loc.Pick("退出 VoltDock", "Exit VoltDock"));
        itemExit.Click += (_, _) => Dispatcher.Invoke(ExitApplication);

        menu.Items.Add(itemToggleWidget);
        menu.Items.Add(itemTogglePill);
        menu.Items.Add(itemRefresh);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(itemTheme);
        menu.Items.Add(itemLang);
        menu.Items.Add(itemSettings);
        menu.Items.Add(itemCheckUpdate);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(itemExit);

        var oldMenu = _trayIcon.ContextMenuStrip;
        _trayIcon.ContextMenuStrip = menu;
        oldMenu?.Dispose();
    }

    private void UpdateTrayIconAndTooltip()
    {
        if (_trayIcon == null) return;

        var online = _monitor.Devices
            .Where(d => d.IsConnected && d.BatteryPercent.HasValue)
            .ToList();

        int? lowest = online.Count > 0 ? online.Min(d => d.BatteryPercent!.Value) : null;
        bool anyCharging = online.Any(d => d.IsCharging);

        var newIcon = IconGenerator.CreateTrayIcon(lowest, anyCharging, isDarkTaskbar: true);
        var oldIcon = _currentTrayIcon;
        _currentTrayIcon = newIcon;
        _trayIcon.Icon = newIcon;
        oldIcon?.Dispose();

        // NotifyIcon.Text limit is 63 chars in WinForms
        if (online.Count == 0)
        {
            _trayIcon.Text = Loc.Pick("VoltDock · 暂无在线无线外设", "VoltDock · No active peripherals");
        }
        else
        {
            string summary = string.Join("\n", online.Take(3).Select(d =>
            {
                string shortName = d.DisplayName.Length > 14 ? d.DisplayName[..13] + "…" : d.DisplayName;
                return $"{shortName}: {d.BatteryPercent}%";
            }));
            _trayIcon.Text = summary.Length > 63 ? summary[..62] + "…" : summary;
        }
    }

    private void ShowLowBatteryToast(DeviceBatteryInfo device)
    {
        Dispatcher.Invoke(() =>
        {
            var toast = new LowBatteryToastWindow(device);
            toast.Show();
        });
    }

    private void ToggleWidgetVisibility()
    {
        if (_widgetWindow.IsVisible)
        {
            _widgetWindow.Hide();
            _settings.Current.ShowDesktopWidget = false;
        }
        else
        {
            _widgetWindow.Show();
            _widgetWindow.Activate();
            _settings.Current.ShowDesktopWidget = true;
        }
        _settings.Save();
    }

    private void TogglePillVisibility()
    {
        if (_pillWindow.IsVisible)
        {
            _pillWindow.Hide();
            _settings.Current.ShowTaskbarPill = false;
        }
        else
        {
            _pillWindow.Show();
            _settings.Current.ShowTaskbarPill = true;
        }
        _settings.Save();
    }

    private void ToggleTheme()
    {
        _settings.Current.IsDarkTheme = !_settings.Current.IsDarkTheme;
        _settings.Save();
        ApplyAllVisualSettings();
    }

    private void ToggleLanguage()
    {
        _settings.Current.Language = Loc.IsEnglish ? "zh" : "en";
        _settings.Save();
        ApplyAllVisualSettings();
    }

    private void ApplyThemeAndLanguageDictionaries(bool isDark, string language)
    {
        Loc.CurrentLanguage = language;
        var themeUri = new Uri(isDark ? "Themes/DarkGlass.xaml" : "Themes/LightGlass.xaml", UriKind.Relative);
        var langUri = new Uri(Loc.IsEnglish ? "Resources/Strings.en.xaml" : "Resources/Strings.zh.xaml", UriKind.Relative);

        Resources.MergedDictionaries.Clear();
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = themeUri });
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = langUri });
    }

    private void ApplyAllVisualSettings()
    {
        ApplyThemeAndLanguageDictionaries(_settings.Current.IsDarkTheme, _settings.Current.Language);
        _monitor.RefreshLocalizedTexts();
        _widgetWindow.ApplyThemeAndBackdrop();
        _widgetWindow.RefreshLocalizedHeader();
        _pillWindow.SyncPinnedDevices();
        RebuildTrayContextMenu();
        UpdateTrayIconAndTooltip();

        if (_settings.Current.ShowDesktopWidget && !_widgetWindow.IsVisible)
            _widgetWindow.Show();
        else if (!_settings.Current.ShowDesktopWidget && _widgetWindow.IsVisible)
            _widgetWindow.Hide();

        if (_settings.Current.ShowTaskbarPill && !_pillWindow.IsVisible)
            _pillWindow.Show();
        else if (!_settings.Current.ShowTaskbarPill && _pillWindow.IsVisible)
            _pillWindow.Hide();
    }

    private void ShowUpdatePrompt(UpdateManifest manifest)
    {
        Dispatcher.Invoke(() =>
        {
            if (_updatePromptWindow is { IsVisible: true })
            {
                _updatePromptWindow.Activate();
                return;
            }

            _updatePromptWindow = new UpdatePromptWindow(
                manifest,
                _updater,
                exitApplication: ExitApplication,
                onDismiss: () => _updater.DismissCurrentOffer(!string.IsNullOrWhiteSpace(manifest.BuildId) ? manifest.BuildId : manifest.Version));

            _updatePromptWindow.Closed += (_, _) => _updatePromptWindow = null;
            _updatePromptWindow.Show();
            _updatePromptWindow.Activate();
        });
    }

    private async Task ManualCheckUpdatesAsync()
    {
        var manifest = await _updater.CheckNowAsync(manualTrigger: true);
        if (manifest == null)
        {
            Dispatcher.Invoke(() =>
                System.Windows.MessageBox.Show(
                    Loc.Pick(
                        $"当前 VoltDock v{_updater.InstalledVersion} 已是最新版本！",
                        $"VoltDock v{_updater.InstalledVersion} is already up to date!"),
                    Loc.Pick("VoltDock 更新检查", "VoltDock Update Check"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information));
        }
    }

    private void OpenSettings()
    {
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(
            _settings,
            _monitor,
            _updater,
            ApplyAllVisualSettings,
            ResetWindowPositions,
            () => _ = ManualCheckUpdatesAsync());
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ResetWindowPositions()
    {
        _settings.Current.WidgetLeft = null;
        _settings.Current.WidgetTop = null;
        _settings.Current.TaskbarPillLeft = null;
        _settings.Current.TaskbarPillTop = null;
        _settings.Save();

        var work = SystemParameters.WorkArea;
        _widgetWindow.Left = work.Right - _widgetWindow.Width - 18;
        _widgetWindow.Top = work.Bottom - Math.Max(_widgetWindow.ActualHeight, 260) - 18;
        _pillWindow.PositionOnTaskbar(forceReset: true);
    }

    private void ExitApplication()
    {
        _updater.Dispose();
        _monitor.Dispose();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _currentTrayIcon?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
