using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VoltDock.Models;
using VoltDock.Native;

namespace VoltDock.Windows;

public partial class LowBatteryToastWindow : Window
{
    private readonly DispatcherTimer _closeTimer;

    public LowBatteryToastWindow(DeviceBatteryInfo device)
    {
        InitializeComponent();
        DevIcon.Category = device.Category;
        DevIcon.IsCharging = false;
        DeviceNameText.Text = device.DisplayName;
        int pct = device.BatteryPercent ?? 0;
        PercentText.Text = $"{pct}%";
        BatteryDetailText.Text = pct <= 10
            ? Services.Loc.Pick($"电量告急（仅剩 {pct}%），请立即充电", $"Critical battery ({pct}%), charge immediately")
            : Services.Loc.Pick($"剩余电量仅 {pct}%，建议尽快充电", $"Only {pct}% remaining, consider charging soon");

        _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        _closeTimer.Tick += (_, _) => DismissWithFade();

        Loaded += (_, _) =>
        {
            var work = SystemParameters.WorkArea;
            Left = work.Right - ActualWidth - 10;
            Top = work.Bottom - ActualHeight - 10;

            Opacity = 0;
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
            _closeTimer.Start();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DwmHelper.SetToolWindowStyle(this, noActivate: true);
    }

    private void Toast_Click(object sender, MouseButtonEventArgs e) => DismissWithFade();

    private void DismissWithFade()
    {
        _closeTimer.Stop();
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(200));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }
}
