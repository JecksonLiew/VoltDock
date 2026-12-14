using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace VoltDock.Controls;

/// <summary>
/// DataTemplate-safe attached behavior that plays a silky glide + fade-in entrance animation
/// whenever a sleeping/standby peripheral wakes up or connects, and softly dims when entering standby.
/// </summary>
public static class WakeUpAnimator
{
    public static readonly DependencyProperty IsAwakeProperty = DependencyProperty.RegisterAttached(
        "IsAwake",
        typeof(bool),
        typeof(WakeUpAnimator),
        new PropertyMetadata(false, OnIsAwakeChanged));

    public static readonly DependencyProperty AnimateOnLoadProperty = DependencyProperty.RegisterAttached(
        "AnimateOnLoad",
        typeof(bool),
        typeof(WakeUpAnimator),
        new PropertyMetadata(false, OnAnimateOnLoadChanged));

    public static bool GetIsAwake(DependencyObject obj) => (bool)obj.GetValue(IsAwakeProperty);
    public static void SetIsAwake(DependencyObject obj, bool value) => obj.SetValue(IsAwakeProperty, value);

    public static bool GetAnimateOnLoad(DependencyObject obj) => (bool)obj.GetValue(AnimateOnLoadProperty);
    public static void SetAnimateOnLoad(DependencyObject obj, bool value) => obj.SetValue(AnimateOnLoadProperty, value);

    private static void OnAnimateOnLoadChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement fe && e.NewValue is true)
        {
            fe.Loaded -= Fe_Loaded;
            fe.Loaded += Fe_Loaded;
        }
    }

    private static void Fe_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && GetIsAwake(fe))
        {
            PlayWakeAnimation(fe, fromOpacity: 0.0, slideOffsetY: 6.0);
        }
    }

    private static void OnIsAwakeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || !fe.IsLoaded) return;

        bool wasAwake = e.OldValue is true;
        bool nowAwake = e.NewValue is true;

        if (!wasAwake && nowAwake)
        {
            PlayWakeAnimation(fe, fromOpacity: 0.35, slideOffsetY: 8.0);
        }
        else if (wasAwake && !nowAwake)
        {
            // Gently fade down to translucent standby opacity
            var dimAnim = new DoubleAnimation(fe.Opacity, 0.36, TimeSpan.FromMilliseconds(420))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            fe.BeginAnimation(UIElement.OpacityProperty, dimAnim);
        }
    }

    private static void PlayWakeAnimation(FrameworkElement fe, double fromOpacity, double slideOffsetY)
    {
        if (fe.RenderTransform is not TranslateTransform tt || tt.IsFrozen)
        {
            tt = new TranslateTransform(0, 0);
            fe.RenderTransform = tt;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var slideAnim = new DoubleAnimation(slideOffsetY, 0, TimeSpan.FromMilliseconds(360))
        {
            EasingFunction = ease
        };
        var fadeAnim = new DoubleAnimation(fromOpacity, 1.0, TimeSpan.FromMilliseconds(360))
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };

        tt.BeginAnimation(TranslateTransform.YProperty, slideAnim);
        fe.BeginAnimation(UIElement.OpacityProperty, fadeAnim);
    }
}
