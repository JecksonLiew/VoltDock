using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using VoltDock.Models;

namespace VoltDock.Controls;

public partial class DeviceIconControl : System.Windows.Controls.UserControl
{
    public static readonly DependencyProperty CategoryProperty = DependencyProperty.Register(
        nameof(Category), typeof(DeviceCategory), typeof(DeviceIconControl),
        new PropertyMetadata(DeviceCategory.BluetoothOther, OnVisualChanged));

    public static readonly DependencyProperty IsChargingProperty = DependencyProperty.Register(
        nameof(IsCharging), typeof(bool), typeof(DeviceIconControl),
        new PropertyMetadata(false, OnVisualChanged));

    public static readonly DependencyProperty IconSizeProperty = DependencyProperty.Register(
        nameof(IconSize), typeof(double), typeof(DeviceIconControl),
        new PropertyMetadata(18.0));

    public static readonly DependencyProperty IconBrushProperty = DependencyProperty.Register(
        nameof(IconBrush), typeof(System.Windows.Media.Brush), typeof(DeviceIconControl),
        new PropertyMetadata(System.Windows.Media.Brushes.White));

    public DeviceCategory Category
    {
        get => (DeviceCategory)GetValue(CategoryProperty);
        set => SetValue(CategoryProperty, value);
    }

    public bool IsCharging
    {
        get => (bool)GetValue(IsChargingProperty);
        set => SetValue(IsChargingProperty, value);
    }

    public double IconSize
    {
        get => (double)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    public System.Windows.Media.Brush IconBrush
    {
        get => (System.Windows.Media.Brush)GetValue(IconBrushProperty);
        set => SetValue(IconBrushProperty, value);
    }

    public DeviceIconControl()
    {
        InitializeComponent();
        UpdateVisuals();
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DeviceIconControl ctrl)
            ctrl.UpdateVisuals();
    }

    private void UpdateVisuals()
    {
        string pathData = Category switch
        {
            // Sleek ergonomic mouse with wheel
            DeviceCategory.Mouse =>
                "M12,3 C8.7,3 6,5.7 6,9 L6,15 C6,18.3 8.7,21 12,21 C15.3,21 18,18.3 18,15 L18,9 C18,5.7 15.3,3 12,3 Z M12,7 L12,10.5",

            // Over-ear gaming headset
            DeviceCategory.Headset =>
                "M4,13 L4,11 C4,6.6 7.6,3 12,3 C16.4,3 20,6.6 20,11 L20,13 M4,13 C2.9,13 2,13.9 2,15 L2,17 C2,18.1 2.9,19 4,19 L5.5,19 C6.3,19 7,18.3 7,17.5 L7,14.5 C7,13.7 6.3,13 5.5,13 Z M20,13 C21.1,13 22,13.9 22,15 L22,17 C22,18.1 21.1,19 20,19 L18.5,19 C17.7,19 17,18.3 17,17.5 L17,14.5 C17,13.7 17.7,13 18.5,13 Z",

            // True wireless earbuds
            DeviceCategory.Earbuds =>
                "M7,6 C5.3,6 4,7.3 4,9 C4,10.7 5.3,12 7,12 L8.5,12 L8.5,18.5 C8.5,19.3 9.2,20 10,20 M17,6 C18.7,6 20,7.3 20,9 C20,10.7 18.7,12 17,12 L15.5,12 L15.5,18.5 C15.5,19.3 14.8,20 14,20",

            // Modern wireless gamepad
            DeviceCategory.Gamepad =>
                "M6,8 L18,8 C20.2,8 22,9.8 22,12 L21.2,17 C20.9,18.5 19.6,19.5 18.2,19.2 L15.5,16.5 L8.5,16.5 L5.8,19.2 C4.4,19.5 3.1,18.5 2.8,17 L2,12 C2,9.8 3.8,8 6,8 Z M7,11 L7,14 M5.5,12.5 L8.5,12.5 M16,11.5 L16.1,11.5 M18,13.5 L18.1,13.5",

            // Compact mechanical keyboard
            DeviceCategory.Keyboard =>
                "M3,7 C2.4,7 2,7.4 2,8 L2,16 C2,16.6 2.4,17 3,17 L21,17 C21.6,17 22,16.6 22,16 L22,8 C22,7.4 21.6,7 21,7 Z M6,10 L7,10 M10,10 L11,10 M14,10 L15,10 M18,10 L18.5,10 M8,14 L16,14",

            // Wireless speaker
            DeviceCategory.Speaker =>
                "M6,3 L18,3 C19.1,3 20,3.9 20,5 L20,19 C20,20.1 19.1,21 18,21 L6,21 C4.9,21 4,20.1 4,19 L4,5 C4,3.9 4.9,3 6,3 Z M12,7.5 A1,1 0 1 1 11.99,7.5 M12,11.5 A3.2,3.2 0 1 1 11.99,11.5",

            // Bluetooth rune
            _ =>
                "M7,7.5 L17,16.5 L12,21 L12,3 L17,7.5 L7,16.5"
        };

        IconPath.Data = Geometry.Parse(pathData);
        ChargingBadge.Visibility = IsCharging ? Visibility.Visible : Visibility.Collapsed;

        if (IsCharging)
        {
            var opAnim = new DoubleAnimation(0.72, 1.0, TimeSpan.FromMilliseconds(850))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };
            var scAnim = new DoubleAnimation(0.92, 1.12, TimeSpan.FromMilliseconds(850))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };
            ChargingBadge.BeginAnimation(OpacityProperty, opAnim);
            BadgeScale.BeginAnimation(ScaleTransform.ScaleXProperty, scAnim);
            BadgeScale.BeginAnimation(ScaleTransform.ScaleYProperty, scAnim);
        }
        else
        {
            ChargingBadge.BeginAnimation(OpacityProperty, null);
            BadgeScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            BadgeScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            ChargingBadge.Opacity = 1.0;
            BadgeScale.ScaleX = 1.0;
            BadgeScale.ScaleY = 1.0;
        }
    }
}
