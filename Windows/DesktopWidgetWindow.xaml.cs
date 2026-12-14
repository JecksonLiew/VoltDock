using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using VoltDock.Models;
using VoltDock.Native;
using VoltDock.Services;

namespace VoltDock.Windows;

public partial class DesktopWidgetWindow : Window
{
    private readonly BatteryMonitorService _monitor;
    private readonly SettingsService _settings;
    private readonly Action _openSettingsAction;
    private readonly Action _toggleThemeAction;
    private readonly Action _onOverridesChanged;

    private System.Windows.Point _reorderDragStart;
    private DeviceBatteryInfo? _draggingDevice;
    private CancellationTokenSource? _usbRefreshDebounce;
    private IntPtr _usbNotifyHandle;
    private IntPtr _hidNotifyHandle;

    private const int WM_DEVICECHANGE = 0x0219;

    public DesktopWidgetWindow(
        BatteryMonitorService monitor,
        SettingsService settings,
        Action openSettingsAction,
        Action toggleThemeAction,
        Action onOverridesChanged)
    {
        InitializeComponent();
        _monitor = monitor;
        _settings = settings;
        _openSettingsAction = openSettingsAction;
        _toggleThemeAction = toggleThemeAction;
        _onOverridesChanged = onOverridesChanged;

        DevicesList.ItemsSource = _monitor.Devices;
        _monitor.DevicesUpdated += UpdateSummaryUi;

        Loaded += (_, _) =>
        {
            ApplySettings();
            RestorePosition();
            UpdateSummaryUi();
        };

        LocationChanged += (_, _) => SavePositionIfValid();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DwmHelper.SetToolWindowStyle(this, noActivate: false);
        DwmHelper.ApplyGlassBackdrop(this, _settings.Current.IsDarkTheme, useWin11Acrylic: true);

        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            source.AddHook(WndProcHook);
            _usbNotifyHandle = DwmHelper.RegisterDeviceInterfaceNotification(source.Handle, DwmHelper.GUID_DEVINTERFACE_USB_DEVICE);
            _hidNotifyHandle = DwmHelper.RegisterDeviceInterfaceNotification(source.Handle, DwmHelper.GUID_DEVINTERFACE_HID);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_usbNotifyHandle != IntPtr.Zero) DwmHelper.UnregisterDeviceNotification(_usbNotifyHandle);
        if (_hidNotifyHandle != IntPtr.Zero) DwmHelper.UnregisterDeviceNotification(_hidNotifyHandle);
        base.OnClosed(e);
    }

    private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_DEVICECHANGE && !_settings.Current.DemoMode)
        {
            // Debounce USB / HID plug & unplug events to refresh charging state within ~0.6s!
            _usbRefreshDebounce?.Cancel();
            _usbRefreshDebounce = new CancellationTokenSource();
            var token = _usbRefreshDebounce.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(550, token);
                    await _monitor.FastChargePollAsync();
                    await Task.Delay(900, token);
                    await _monitor.RefreshAsync();
                }
                catch (OperationCanceledException) { }
            }, token);
        }
        return IntPtr.Zero;
    }

    public void ApplyThemeAndBackdrop()
    {
        DwmHelper.ApplyGlassBackdrop(this, _settings.Current.IsDarkTheme, useWin11Acrylic: true);
        ApplySettings();
    }

    public void ApplySettings()
    {
        Topmost = _settings.Current.WidgetAlwaysOnTop;
        Opacity = Math.Clamp(_settings.Current.WidgetOpacity, 0.5, 1.0);
        PinBtn.Foreground = _settings.Current.WidgetAlwaysOnTop
            ? (System.Windows.Media.Brush)FindResource("AccentBrush")
            : (System.Windows.Media.Brush)FindResource("SecondaryTextBrush");
        CompactBtn.Foreground = _settings.Current.CompactMode
            ? (System.Windows.Media.Brush)FindResource("AccentBrush")
            : (System.Windows.Media.Brush)FindResource("SecondaryTextBrush");
        DevicesList.ItemTemplate = (DataTemplate)FindResource(_settings.Current.CompactMode
            ? "CompactDeviceTemplate"
            : "CardDeviceTemplate");
        DemoBadgeChip.Visibility = _settings.Current.DemoMode ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RestorePosition()
    {
        var work = SystemParameters.WorkArea;
        if (_settings.Current.WidgetLeft.HasValue && _settings.Current.WidgetTop.HasValue)
        {
            double l = _settings.Current.WidgetLeft.Value;
            double t = _settings.Current.WidgetTop.Value;
            // Ensure visible on screen
            Left = Math.Clamp(l, work.Left - 40, work.Right - 80);
            Top = Math.Clamp(t, work.Top, work.Bottom - 80);
        }
        else
        {
            // Default: sleek bottom-right corner right above the taskbar
            Left = work.Right - Width - 18;
            Top = work.Bottom - Math.Max(ActualHeight, 260) - 18;
        }
    }

    private void SavePositionIfValid()
    {
        if (!IsLoaded || double.IsNaN(Left) || double.IsNaN(Top)) return;
        _settings.Current.WidgetLeft = Left;
        _settings.Current.WidgetTop = Top;
    }

    private void SnapToEdges()
    {
        const double snapMargin = 18;
        const double threshold = 24;
        var work = SystemParameters.WorkArea;

        if (Math.Abs(Left - work.Left) < threshold) Left = work.Left + snapMargin;
        else if (Math.Abs((Left + ActualWidth) - work.Right) < threshold) Left = work.Right - ActualWidth - snapMargin;

        if (Math.Abs(Top - work.Top) < threshold) Top = work.Top + snapMargin;
        else if (Math.Abs((Top + ActualHeight) - work.Bottom) < threshold) Top = work.Bottom - ActualHeight - snapMargin;

        _settings.Current.WidgetLeft = Left;
        _settings.Current.WidgetTop = Top;
        _settings.Save();
    }

    public void RefreshLocalizedHeader() => UpdateSummaryUi();

    private void UpdateSummaryUi()
    {
        int activeOnline = _monitor.Devices.Count(d => d.IsActivelyAwake);
        int standbyCount = _monitor.Devices.Count(d => d.IsConnected && d.IsStandby);
        int total = _monitor.Devices.Count;

        OnlineCountText.Text = total == 0
            ? Loc.Pick("未检测到设备", "No devices")
            : standbyCount > 0
                ? Loc.Pick($"{activeOnline} 活跃 · {standbyCount} 休眠", $"{activeOnline} Active · {standbyCount} Sleep")
                : Loc.Pick($"{activeOnline} 台在线", $"{activeOnline} Online");

        EmptyStatePanel.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;

        bool anyLow = _monitor.Devices.Any(d => d.IsConnected && !d.IsCharging && d.BatteryPercent <= _settings.Current.LowBatteryThreshold);
        var dotColor = total == 0
            ? (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#94A3B8")
            : anyLow
                ? (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F87171")
                : (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#34D399");

        LiveDot.Fill = new SolidColorBrush(dotColor);
        if (_monitor.LastUpdated != DateTime.MinValue)
        {
            FooterStatusText.Text = Loc.Pick(
                $"更新于 {_monitor.LastUpdated:HH:mm:ss}",
                $"Updated {_monitor.LastUpdated:HH:mm:ss}");
        }
        DemoBadgeChip.Visibility = _settings.Current.DemoMode ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
                SnapToEdges();
            }
            catch
            {
                // Ignore if mouse already released
            }
        }
    }

    private async void RefreshBtn_Click(object sender, RoutedEventArgs e)
    {
        var rotate = new RotateTransform(0);
        RefreshIcon.RenderTransform = rotate;
        var anim = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(550))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        rotate.BeginAnimation(RotateTransform.AngleProperty, anim);

        await _monitor.RefreshAsync();
    }

    private void CompactBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.CompactMode = !_settings.Current.CompactMode;
        _settings.Save();
        ApplySettings();
    }

    private void PinBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.WidgetAlwaysOnTop = !_settings.Current.WidgetAlwaysOnTop;
        _settings.Save();
        ApplySettings();
    }

    private void ThemeBtn_Click(object sender, RoutedEventArgs e) => _toggleThemeAction();

    private void SettingsBtn_Click(object sender, RoutedEventArgs e) => _openSettingsAction();

    private void HideBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.ShowDesktopWidget = false;
        _settings.Save();
        Hide();
    }

    private async void EnableDemoBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.DemoMode = true;
        _settings.Save();
        await _monitor.RefreshAsync();
    }

    private void DemoBadgeText_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // Prevent Window DragMove from swallowing the click!
    }

    private async void DemoBadgeText_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _settings.Current.DemoMode = false;
        _settings.Save();
        DemoBadgeChip.Visibility = Visibility.Collapsed;
        await _monitor.RefreshAsync();
    }

    private DeviceBatteryInfo? GetDeviceFromMenuItem(object sender)
    {
        if (sender is MenuItem mi && mi.Parent is ContextMenu cm && cm.PlacementTarget is FrameworkElement fe)
            return fe.Tag as DeviceBatteryInfo;
        return null;
    }

    private async void MenuSetColor_Click(object sender, RoutedEventArgs e)
    {
        var device = GetDeviceFromMenuItem(sender);
        if (device == null) return;
        await OpenColorPickerForDeviceAsync(device);
    }

    private void DragHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement fe && fe.Tag is DeviceBatteryInfo dev)
        {
            _reorderDragStart = e.GetPosition(this);
            _draggingDevice = dev;
        }
    }

    private void DragHandle_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _draggingDevice == null)
            return;

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.Y - _reorderDragStart.Y) > 5 || Math.Abs(pos.X - _reorderDragStart.X) > 5)
        {
            var dev = _draggingDevice;
            _draggingDevice = null;
            var data = new System.Windows.DataObject("VoltDockDeviceId", dev.Id);
            DragDrop.DoDragDrop((DependencyObject)sender, data, System.Windows.DragDropEffects.Move);
        }
    }

    private void DeviceCard_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent("VoltDockDeviceId"))
        {
            e.Effects = System.Windows.DragDropEffects.None;
            return;
        }

        e.Effects = System.Windows.DragDropEffects.Move;
        e.Handled = true;

        if (sender is Border border)
        {
            border.BorderBrush = (System.Windows.Media.Brush)FindResource("AccentBrush");
        }
    }

    private void DeviceCard_DragLeave(object sender, System.Windows.DragEventArgs e)
    {
        if (sender is Border border)
        {
            border.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        }
    }

    private void DeviceCard_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (sender is Border border)
        {
            border.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
        }

        if (!e.Data.GetDataPresent("VoltDockDeviceId")) return;
        string? sourceId = e.Data.GetData("VoltDockDeviceId") as string;
        if (string.IsNullOrEmpty(sourceId)) return;

        if (sender is FrameworkElement fe && fe.Tag is DeviceBatteryInfo targetDevice)
        {
            int targetIdx = _monitor.Devices.IndexOf(targetDevice);
            if (targetIdx >= 0)
            {
                _monitor.ReorderDevice(sourceId, targetIdx);
                _onOverridesChanged();
            }
        }
        e.Handled = true;
    }

    private void MenuMoveTop_Click(object sender, RoutedEventArgs e)
    {
        var device = GetDeviceFromMenuItem(sender);
        if (device == null) return;
        _monitor.MoveDeviceToTop(device.Id);
        _onOverridesChanged();
    }

    private void MenuMoveUp_Click(object sender, RoutedEventArgs e)
    {
        var device = GetDeviceFromMenuItem(sender);
        if (device == null) return;
        _monitor.MoveDeviceRelative(device.Id, -1);
        _onOverridesChanged();
    }

    private void MenuMoveDown_Click(object sender, RoutedEventArgs e)
    {
        var device = GetDeviceFromMenuItem(sender);
        if (device == null) return;
        _monitor.MoveDeviceRelative(device.Id, +1);
        _onOverridesChanged();
    }

    private void IconTile_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // Prevent Window DragMove from swallowing the click on the color icon tile
    }

    private async void IconTile_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement fe && fe.Tag is DeviceBatteryInfo device)
        {
            await OpenColorPickerForDeviceAsync(device);
        }
    }

    private async Task OpenColorPickerForDeviceAsync(DeviceBatteryInfo device)
    {
        var picker = new DeviceColorPickerWindow(device, _settings.Current.IsDarkTheme)
        {
            Owner = this
        };
        picker.ShowDialog();
        if (!picker.Confirmed) return;

        if (!_settings.Current.DeviceOverrides.TryGetValue(device.Id, out var ov))
        {
            ov = new DeviceOverride();
            _settings.Current.DeviceOverrides[device.Id] = ov;
        }

        ov.CustomColorHex = picker.SelectedColorHex;
        _settings.Save();

        device.CustomColorHex = picker.SelectedColorHex;
        _onOverridesChanged();
        await _monitor.RefreshAsync();
    }

    private async void MenuRenameDevice_Click(object sender, RoutedEventArgs e)
    {
        var device = GetDeviceFromMenuItem(sender);
        if (device == null) return;

        string? newName = PromptRenameDialog(device.DisplayName, device.Name);
        if (newName == null) return;

        if (!_settings.Current.DeviceOverrides.TryGetValue(device.Id, out var ov))
        {
            ov = new DeviceOverride();
            _settings.Current.DeviceOverrides[device.Id] = ov;
        }

        ov.CustomName = string.IsNullOrWhiteSpace(newName) ? null : newName.Trim();
        _settings.Save();
        await _monitor.RefreshAsync();
        _onOverridesChanged();
    }

    private async void MenuTogglePinTaskbar_Click(object sender, RoutedEventArgs e)
    {
        var device = GetDeviceFromMenuItem(sender);
        if (device == null) return;

        if (!_settings.Current.DeviceOverrides.TryGetValue(device.Id, out var ov))
        {
            ov = new DeviceOverride();
            _settings.Current.DeviceOverrides[device.Id] = ov;
        }

        ov.IsPinnedToTaskbar = !device.IsPinnedToTaskbar;
        _settings.Save();
        await _monitor.RefreshAsync();
        _onOverridesChanged();
    }

    private async void MenuHideDevice_Click(object sender, RoutedEventArgs e)
    {
        var device = GetDeviceFromMenuItem(sender);
        if (device == null) return;

        if (!_settings.Current.DeviceOverrides.TryGetValue(device.Id, out var ov))
        {
            ov = new DeviceOverride();
            _settings.Current.DeviceOverrides[device.Id] = ov;
        }

        ov.IsHidden = true;
        _settings.Save();
        await _monitor.RefreshAsync();
        _onOverridesChanged();
    }

    private string? PromptRenameDialog(string currentDisplayName, string originalName)
    {
        var dlg = new Window
        {
            Title = Loc.Pick("重命名设备", "Rename Device"),
            Width = 340,
            Height = 155,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.ToolWindow,
            Background = (System.Windows.Media.Brush)FindResource("SettingsBgBrush")
        };

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = Loc.Pick($"原始名称：{originalName}（留空则恢复默认）", $"Original: {originalName} (leave blank to reset)"),
            Foreground = (System.Windows.Media.Brush)FindResource("SecondaryTextBrush"),
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 0, 8),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var tb = new System.Windows.Controls.TextBox
        {
            Text = currentDisplayName,
            Height = 30,
            Padding = new Thickness(8, 4, 8, 4),
            FontSize = 13
        };
        panel.Children.Add(tb);

        var btnRow = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };

        string? result = null;
        var cancelBtn = new System.Windows.Controls.Button { Content = Loc.Pick("取消", "Cancel"), Width = 70, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
        cancelBtn.Click += (_, _) => dlg.Close();

        var okBtn = new System.Windows.Controls.Button { Content = Loc.Pick("确定", "OK"), Width = 70, Height = 28, IsDefault = true };
        okBtn.Click += (_, _) =>
        {
            result = tb.Text;
            dlg.Close();
        };

        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(okBtn);
        panel.Children.Add(btnRow);

        dlg.Content = panel;
        tb.SelectAll();
        tb.Focus();
        dlg.ShowDialog();
        return result;
    }
}
