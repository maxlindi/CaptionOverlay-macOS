using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace CaptionOverlay.App.Infrastructure;

/// <summary>False for null / empty strings / false, true otherwise (bind to IsVisible).</summary>
public sealed class NullToCollapsedConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        null => false,
        string s when string.IsNullOrWhiteSpace(s) => false,
        false => false,
        _ => true,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>"#AARRGGBB" / named color → brush (transparent if invalid), for color previews.</summary>
public sealed class ColorToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s && Color.TryParse(s, out var c) ? new SolidColorBrush(c) : Brushes.Transparent;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>True when the bound value equals the parameter (used for wizard steps).</summary>
public sealed class EqualsToVisibleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.Ordinal);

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
