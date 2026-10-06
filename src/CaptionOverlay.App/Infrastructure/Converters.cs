using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace CaptionOverlay.App.Infrastructure;

/// <summary>Collapsed for null / empty strings / false, Visible otherwise.</summary>
public sealed class NullToCollapsedConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        null => Visibility.Collapsed,
        string s when string.IsNullOrWhiteSpace(s) => Visibility.Collapsed,
        false => Visibility.Collapsed,
        _ => Visibility.Visible,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>"#AARRGGBB" / named color → brush (transparent if invalid), for color previews.</summary>
public sealed class ColorToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        try
        {
            if (value is string s && ColorConverter.ConvertFromString(s) is Color c)
            {
                return new SolidColorBrush(c);
            }
        }
        catch (FormatException)
        {
        }
        return Brushes.Transparent;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Visible when the bound value equals the parameter (used for wizard steps).</summary>
public sealed class EqualsToVisibleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Font weight number (300 to 900) as its name ("Light", "Bold" ...) for sliders.</summary>
public sealed class FontWeightNameConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        int w = value is double d ? (int)Math.Round(d) : 400;
        return Loc.Get(w switch
        {
            <= 300 => "Ov_Weight_Light",
            <= 400 => "Ov_Weight_Regular",
            <= 500 => "Ov_Weight_Medium",
            <= 600 => "Ov_Weight_Semibold",
            <= 700 => "Ov_Weight_Bold",
            _ => "Ov_Weight_Heavy",
        });
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
