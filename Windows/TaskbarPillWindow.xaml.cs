using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using VoltDock.Models;
using VoltDock.Native;
using VoltDock.Services;

namespace VoltDock.Windows;

public partial class TaskbarPillWindow : Window
{
    private readonly BatteryMonitorService _monitor;
    private readonly SettingsService _settings;
    private readonly Action _toggleWidgetAction;
    private readonly Action _openSettingsAction;
    private readonly ObservableCollection<DeviceBatteryInfo> _pinnedOnline = new();
    private readonly DispatcherTimer _zOrderTimer;

    private System.Windows.Point _dragStartPoint;
    private bool _isDragging;

    public TaskbarPillWindow(
        BatteryMonitorService monitor,
        SettingsService settings,
        Action toggleWidgetAction,
        Action openSettingsAction)
    {
        InitializeComponent();
        _monitor = monitor;
        _settings = settings;
        _toggleWidgetAction = toggleWidgetAction;
        _openSettingsAction = openSettingsAction;

        PinnedDevicesList.ItemsSource = _pinnedOnline;
        _monitor.DevicesUpdated += SyncPinnedDevices;

        _zOrderTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.8) };
        _zOrderTimer.Tick += ZOrderTimer_Tick;

        Loaded += (_, _) =>
        {
            SyncPinnedDevices();
            PositionOnTaskbar(forceReset: false);
            _zOrderTimer.Start();
        };

        SizeChanged += (_, _) =>
        {
            if (!_settings.Current.TaskbarPillLeft.HasValue)
                PositionOnTaskbar(forceReset: false);
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DwmHelper.SetToolWindowStyle(this, noActivate: true);
    }

    public void SyncPinnedDevices()
    {
        bool hideStandby = _settings.Current.HideStandbyOnTaskbar;
        var active = _monitor.Devices
            .Where(d => d.IsConnected &&
                        (!hideStandby || !d.IsStandby) &&
                        d.BatteryPercent.HasValue &&
                        d.IsPinnedToTaskbar)
            .Take(6)
            .ToList();

        // Update incrementally so existing chips don't replay entrance animation, while newly awakened chips glide in!
        var activeIds = new HashSet<string>(active.Select(d => d.Id), StringComparer.OrdinalIgnoreCase);
        for (int i = _pinnedOnline.Count - 1; i >= 0; i--)
        {
            if (!activeIds.Contains(_pinnedOnline[i].Id))
                _pinnedOnline.RemoveAt(i);
        }

        for (int targetIdx = 0; targetIdx < active.Count; targetIdx++)
        {
            var dev = active[targetIdx];
            int curIdx = _pinnedOnline.IndexOf(dev);
            if (curIdx < 0)
                _pinnedOnline.Insert(targetIdx, dev);
            else if (curIdx != targetIdx)
                _pinnedOnline.Move(curIdx, targetIdx);
        }

        EmptyChip.Visibility = _pinnedOnline.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void PositionOnTaskbar(bool forceReset)
    {
        var work = SystemParameters.WorkArea;
        double screenW = SystemParameters.PrimaryScreenWidth;
        double screenH = SystemParameters.PrimaryScreenHeight;

        if (!forceReset && _settings.Current.TaskbarPillLeft.HasValue && _settings.Current.TaskbarPillTop.HasValue)
        {
            Left = Math.Clamp(_settings.Current.TaskbarPillLeft.Value, 0, Math.Max(0, screenW - 60));
            Top = Math.Clamp(_settings.Current.TaskbarPillTop.Value, 0, Math.Max(0, screenH - 36));
            return;
        }

        double pillW = ActualWidth > 0 ? ActualWidth : 240;
        double pillH = ActualHeight > 0 ? ActualHeight : 38;
        double taskbarHeight = Math.Max(0, screenH - work.Bottom);

        if (taskbarHeight >= 32)
        {
            // Anchor neatly inside the Windows taskbar right side, just left of the system tray chevron/clock
            Left = Math.Max(12, screenW - pillW - 265);
            Top = work.Bottom + (taskbarHeight - pillH) / 2.0;
        }
        else
        {
            // Auto-hide taskbar fallback: float subtly at bottom-right above taskbar edge
            Left = Math.Max(12, work.Right - pillW - 18);
            Top = work.Bottom - pillH - 8;
        }
    }

    private void ZOrderTimer_Tick(object? sender, EventArgs e)
    {
        if (!_settings.Current.ShowTaskbarPill) return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (_settings.Current.HidePillInFullscreen && DwmHelper.IsFullscreenAppActive(hwnd))
        {
            if (Visibility == Visibility.Visible)
                Visibility = Visibility.Hidden;
            return;
        }

        if (Visibility != Visibility.Visible)
            Visibility = Visibility.Visible;

        DwmHelper.AssertTopmostNoActivate(this);
    }

    private void Pill_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(this);
        _isDragging = false;
    }

    private void Pill_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        var pos = e.GetPosition(this);
        if (!_isDragging && (Math.Abs(pos.X - _dragStartPoint.X) > 6 || Math.Abs(pos.Y - _dragStartPoint.Y) > 6))
        {
            _isDragging = true;
            try
            {
                DragMove();
                _settings.Current.TaskbarPillLeft = Left;
                _settings.Current.TaskbarPillTop = Top;
                _settings.Save();
            }
            catch
            {
                // Ignore transient drag exceptions
            }
        }
    }

    private void Pill_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging)
        {
            _toggleWidgetAction();
        }
        _isDragging = false;
    }

    private void MenuToggleWidget_Click(object sender, RoutedEventArgs e) => _toggleWidgetAction();

    private async void MenuRefresh_Click(object sender, RoutedEventArgs e) => await _monitor.RefreshAsync();

    private void MenuResetPos_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.TaskbarPillLeft = null;
        _settings.Current.TaskbarPillTop = null;
        _settings.Save();
        PositionOnTaskbar(forceReset: true);
    }

    private void MenuSettings_Click(object sender, RoutedEventArgs e) => _openSettingsAction();

    private void MenuHidePill_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.ShowTaskbarPill = false;
        _settings.Save();
        Hide();
    }

    protected override void OnClosed(EventArgs e)
    {
        _zOrderTimer.Stop();
        base.OnClosed(e);
    }
}
