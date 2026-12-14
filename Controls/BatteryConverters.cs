using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;
using WpfPoint = System.Windows.Point;

namespace VoltDock.Controls;

public class BatteryStateToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        string state = value as string ?? "Disconnected";
        return state switch
        {
            "Charging" => MakeGradient("#0EA5E9", "#38BDF8"),
            "High" => MakeGradient("#10B981", "#34D399"),
            "Medium" => MakeGradient("#22C55E", "#84CC16"),
            "Low" => MakeGradient("#F59E0B", "#FBBF24"),
            "Critical" => MakeGradient("#EF4444", "#F87171"),
            _ => new SolidColorBrush(MediaColor.FromArgb(80, 148, 163, 184))
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotImplementedException();

    private static LinearGradientBrush MakeGradient(string startHex, string endHex)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new WpfPoint(0, 0.5),
            EndPoint = new WpfPoint(1, 0.5)
        };
        brush.GradientStops.Add(new GradientStop((MediaColor)MediaColorConverter.ConvertFromString(startHex), 0.0));
        brush.GradientStops.Add(new GradientStop((MediaColor)MediaColorConverter.ConvertFromString(endHex), 1.0));
        brush.Freeze();
        return brush;
    }
}

public class BatteryStateToSolidColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        string state = value as string ?? "Disconnected";
        string hex = state switch
        {
            "Charging" => "#38BDF8",
            "High" => "#34D399",
            "Medium" => "#84CC16",
            "Low" => "#FBBF24",
            "Critical" => "#F87171",
            _ => "#94A3B8"
        };
        return new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString(hex));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

public class BatteryFractionToWidthConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2) return 0.0;
        if (values[0] is double fraction && values[1] is double totalWidth && totalWidth > 0)
        {
            if (fraction <= 0) return 0.0;
            return Math.Max(6.0, Math.Clamp(fraction, 0.0, 1.0) * totalWidth);
        }
        return 0.0;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

public class BoolToOpacityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? 1.0 : 0.48;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

public class BoolToVisConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = value is true;
        if (parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase))
            flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

/// <summary>
/// Returns the user's CustomColorHex brush if set, otherwise falls back to BatteryLevelState color.
/// </summary>
public class DeviceIconBrushConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length >= 1 && values[0] is string hex && !string.IsNullOrWhiteSpace(hex))
        {
            if (TryParseColor(hex, out var customColor))
                return new SolidColorBrush(customColor);
        }

        string state = values.Length >= 2 ? values[1] as string ?? "Disconnected" : "Disconnected";
        string fallbackHex = state switch
        {
            "Charging" => "#38BDF8",
            "High" => "#34D399",
            "Medium" => "#84CC16",
            "Low" => "#FBBF24",
            "Critical" => "#F87171",
            _ => "#94A3B8"
        };
        return new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString(fallbackHex));
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotImplementedException();

    internal static bool TryParseColor(string hex, out MediaColor color)
    {
        try
        {
            object? converted = MediaColorConverter.ConvertFromString(hex.Trim());
            if (converted is MediaColor c)
            {
                color = c;
                return true;
            }
        }
        catch { }

        color = default;
        return false;
    }
}

/// <summary>
/// Returns a soft translucent tint brush for the icon badge background when CustomColorHex is set,
/// or falls back to a neutral translucent brush.
/// </summary>
public class CustomColorToTintBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string hex && !string.IsNullOrWhiteSpace(hex) &&
            DeviceIconBrushConverter.TryParseColor(hex, out var c))
        {
            return new SolidColorBrush(MediaColor.FromArgb(44, c.R, c.G, c.B));
        }

        return new SolidColorBrush(MediaColor.FromArgb(26, 148, 163, 184));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

/// <summary>
/// Returns a solid brush for the subtle left colorway accent strip on device cards.
/// </summary>
public class CustomColorToAccentBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string hex && !string.IsNullOrWhiteSpace(hex) &&
            DeviceIconBrushConverter.TryParseColor(hex, out var c))
        {
            return new SolidColorBrush(c);
        }

        return System.Windows.Media.Brushes.Transparent;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotImplementedException();
}
