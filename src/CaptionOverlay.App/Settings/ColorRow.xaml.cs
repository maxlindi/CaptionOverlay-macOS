using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CaptionOverlay.App.Settings;

/// <summary>
/// Colour choice as a round swatch. A click opens a popover with ready-made colours and RGB sliders / a hex field for
/// any individual colour. <see cref="Value"/> is "#AARRGGBB" text.
/// </summary>
public partial class ColorRow : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(string), typeof(ColorRow),
        new FrameworkPropertyMetadata("#FFFFFFFF", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ColorRow)d).OnValueChanged()));

    private static readonly (string Key, string Hex)[] PresetColors =
    [
        ("Color_White", "#FFFFFF"), ("Color_LightGray", "#C8C8CC"), ("Color_Gray", "#8E8E93"), ("Color_DarkGray", "#2B2B2F"), ("Color_Black", "#000000"),
        ("Color_Yellow", "#FFE600"), ("Color_Orange", "#FF9500"), ("Color_Coral", "#FF5A4D"), ("Color_Red", "#E53935"), ("Color_Pink", "#FF5AA5"),
        ("Color_Purple", "#AF52DE"), ("Color_Blue", "#3B82F6"), ("Color_Cyan", "#00D1FF"), ("Color_Green", "#34C759"),
    ];

    private bool _updating;
    private DateTime _closedAt;

    public ColorRow()
    {
        InitializeComponent();
        Presets.ItemsSource = PresetColors.Select(p => new Preset(Loc.Get(p.Key), ToHex(Parse(p.Hex)), Frozen(Parse(p.Hex)))).ToList();
        Loaded += (_, _) => OnValueChanged();
    }

    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private sealed record Preset(string Name, string Hex, Brush Brush);

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Color Parse(string text) => (Color)ColorConverter.ConvertFromString(text);

    private static string ToHex(Color c) => $"#FF{c.R:X2}{c.G:X2}{c.B:X2}";

    private static bool TryParse(string? text, out Color color)
    {
        color = default;
        try
        {
            if (!string.IsNullOrWhiteSpace(text) && ColorConverter.ConvertFromString(text.Trim()) is Color c)
            {
                color = c;
                return true;
            }
        }
        catch (FormatException)
        {
        }
        return false;
    }

    private void SetColor(Color c) => Value = ToHex(c);

    private void OnValueChanged()
    {
        if (_updating || !TryParse(Value, out var color))
        {
            return;
        }
        _updating = true;
        try
        {
            WellFill.Fill = Frozen(color);
            RedSlider.Value = color.R;
            GreenSlider.Value = color.G;
            BlueSlider.Value = color.B;
            HexBox.Text = ToHex(color);
        }
        finally
        {
            _updating = false;
        }
    }

    private void Well_OnClick(object sender, RoutedEventArgs e)
    {
        // A click on the swatch while the popover is open first closes it (click outside); do not reopen it right away.
        if (DateTime.UtcNow - _closedAt > TimeSpan.FromMilliseconds(250))
        {
            Pop.IsOpen = true;
        }
    }

    private void Pop_OnClosed(object? sender, EventArgs e) => _closedAt = DateTime.UtcNow;

    private void Preset_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string hex } && TryParse(hex, out var c))
        {
            SetColor(c);
        }
    }

    private void Slider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_updating && IsLoaded)
        {
            SetColor(Color.FromRgb((byte)RedSlider.Value, (byte)GreenSlider.Value, (byte)BlueSlider.Value));
        }
    }

    private void HexBox_OnLostFocus(object sender, RoutedEventArgs e) => ApplyHex();

    private void HexBox_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyHex();
        }
    }

    private void ApplyHex()
    {
        if (TryParse(HexBox.Text, out var c))
        {
            SetColor(c);
        }
        else
        {
            OnValueChanged(); // invalid text: back to the current colour
        }
    }
}
