using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using MediaColor = System.Windows.Media.Color;

namespace VoltDock.Controls;

/// <summary>
/// Crash-proof, DataTemplate-safe charging shimmer light sweep overlay.
/// Uses direct code-behind BeginAnimation instead of Style.Triggers BeginStoryboard (which crashes WPF inside DataTemplates).
/// </summary>
public class ChargingShimmerControl : Grid
{
    public static readonly DependencyProperty IsChargingProperty = DependencyProperty.Register(
        nameof(IsCharging), typeof(bool), typeof(ChargingShimmerControl),
        new PropertyMetadata(false, OnIsChargingChanged));

    public bool IsCharging
    {
        get => (bool)GetValue(IsChargingProperty);
        set => SetValue(IsChargingProperty, value);
    }

    private readonly System.Windows.Shapes.Rectangle _shimmerRect;
    private readonly TranslateTransform _translate;

    public ChargingShimmerControl()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;

        _translate = new TranslateTransform(-50, 0);

        var gradient = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(1, 0)
        };
        gradient.GradientStops.Add(new GradientStop(MediaColor.FromArgb(0, 255, 255, 255), 0.0));
        gradient.GradientStops.Add(new GradientStop(MediaColor.FromArgb(220, 255, 255, 255), 0.5));
        gradient.GradientStops.Add(new GradientStop(MediaColor.FromArgb(0, 255, 255, 255), 1.0));
        gradient.Freeze();

        _shimmerRect = new System.Windows.Shapes.Rectangle
        {
            Width = 44,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            Fill = gradient,
            RenderTransform = _translate
        };

        Children.Add(_shimmerRect);

        SizeChanged += (_, _) => UpdateAnimation();
        Loaded += (_, _) => UpdateAnimation();
        Unloaded += (_, _) => StopAnimation();
    }

    private static void OnIsChargingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ChargingShimmerControl ctrl)
            ctrl.UpdateAnimation();
    }

    private void UpdateAnimation()
    {
        if (!IsCharging || !IsLoaded)
        {
            StopAnimation();
            Visibility = Visibility.Collapsed;
            return;
        }

        Visibility = Visibility.Visible;
        double span = ActualWidth > 10 ? ActualWidth + 52 : 180;
        double rectW = Math.Clamp(ActualWidth * 0.42, 20, 56);
        _shimmerRect.Width = rectW;

        var anim = new DoubleAnimation
        {
            From = -rectW - 4,
            To = span,
            Duration = TimeSpan.FromMilliseconds(1500),
            RepeatBehavior = RepeatBehavior.Forever
        };
        _translate.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    private void StopAnimation()
    {
        _translate.BeginAnimation(TranslateTransform.XProperty, null);
    }
}
