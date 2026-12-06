using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace CaptionOverlay.App.Settings;

/// <summary>
/// Colour choice as a round swatch. A click opens a flyout with ready-made colours and RGB sliders / a hex field for
/// any individual colour. <see cref="Value"/> is "#AARRGGBB" text.
/// </summary>
public partial class ColorRow : UserControl
{
    public static readonly StyledProperty<string> ValueProperty =
        AvaloniaProperty.Register<ColorRow, string>(nameof(Value), "#FFFFFFFF", defaultBindingMode: BindingMode.TwoWay);

    private static readonly (string Key, string Hex)[] PresetColors =
    [
        ("Color_White", "#FFFFFF"), ("Color_LightGray", "#C8C8CC"), ("Color_Gray", "#8E8E93"), ("Color_DarkGray", "#2B2B2F"), ("Color_Black", "#000000"),
        ("Color_Yellow", "#FFE600"), ("Color_Orange", "#FF9500"), ("Color_Coral", "#FF5A4D"), ("Color_Red", "#E53935"), ("Color_Pink", "#FF5AA5"),
        ("Color_Purple", "#AF52DE"), ("Color_Blue", "#3B82F6"), ("Color_Cyan", "#00D1FF"), ("Color_Green", "#34C759"),
    ];

    private bool _updating;

    static ColorRow() => ValueProperty.Changed.AddClassHandler<ColorRow>((r, _) => r.OnValueChanged());

    public ColorRow()
    {
        InitializeComponent();
        Presets.ItemsSource = PresetColors.Select(p => new Preset(Loc.Get(p.Key), ToHex(Color.Parse(p.Hex)), new SolidColorBrush(Color.Parse(p.Hex)))).ToList();
        RedSlider.PropertyChanged += OnSliderChanged;
        GreenSlider.PropertyChanged += OnSliderChanged;
        BlueSlider.PropertyChanged += OnSliderChanged;
        HexBox.LostFocus += (_, _) => ApplyHex();
        HexBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                ApplyHex();
            }
        };
        OnValueChanged();
    }

    public string Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private sealed record Preset(string Name, string Hex, IBrush Brush);

    private static string ToHex(Color c) => $"#FF{c.R:X2}{c.G:X2}{c.B:X2}";

    private static bool TryParse(string? text, out Color color)
    {
        color = default;
        return !string.IsNullOrWhiteSpace(text) && Color.TryParse(text.Trim(), out color);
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
            WellFill.Fill = new SolidColorBrush(color);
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

    private void Preset_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: string hex } && TryParse(hex, out var c))
        {
            SetColor(c);
        }
    }

    private void OnSliderChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == RangeBase.ValueProperty && !_updating)
        {
            SetColor(Color.FromRgb((byte)RedSlider.Value, (byte)GreenSlider.Value, (byte)BlueSlider.Value));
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
