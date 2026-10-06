using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CaptionOverlay.Core.Localization;

namespace CaptionOverlay.App.Settings;

/// <summary>
/// Colour choice: a list of preset colours, and under "Advanced" a grid of colour swatches, RGB sliders and a hex field
/// for any individual colour. <see cref="Value"/> is "#AARRGGBB" text.
/// </summary>
public partial class ColorPicker : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(string), typeof(ColorPicker),
        new FrameworkPropertyMetadata("#FFFFFFFF", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ColorPicker)d).OnValueChanged()));

    private static readonly (string Key, string Hex)[] Presets =
    [
        ("Color_White", "#FFFFFF"), ("Color_LightGray", "#C8C8CC"), ("Color_Gray", "#8E8E93"), ("Color_DarkGray", "#2B2B2F"), ("Color_Black", "#000000"),
        ("Color_Yellow", "#FFE600"), ("Color_Orange", "#FF9500"), ("Color_Coral", "#FF5A4D"), ("Color_Red", "#E53935"), ("Color_Pink", "#FF5AA5"),
        ("Color_Purple", "#AF52DE"), ("Color_Blue", "#3B82F6"), ("Color_Cyan", "#00D1FF"), ("Color_Green", "#34C759"),
    ];

    private bool _updating;

    public ColorPicker()
    {
        InitializeComponent();
        foreach (var (key, hex) in Presets)
        {
            PresetBox.Items.Add(new ComboBoxItem { Content = Row(Loc.Get(key), hex), Tag = hex });
        }
        PresetBox.Items.Add(new ComboBoxItem { Content = Row(Loc.Get("Color_Custom"), null), Tag = null });
        Palette.ItemsSource = BuildPalette();
        Loaded += (_, _) => OnValueChanged();
    }

    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private static FrameworkElement Row(string name, string? hex)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new Border
        {
            Width = 18,
            Height = 18,
            Margin = new Thickness(0, 0, 8, 0),
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Background = hex is null ? Brushes.Transparent : new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
        });
        panel.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }

    private sealed record Swatch(string Hex, Brush Brush);

    private static List<Swatch> BuildPalette()
    {
        var list = new List<Swatch>();
        for (int i = 0; i < 10; i++)
        {
            list.Add(Make(Color.FromRgb((byte)(i * 255 / 9), (byte)(i * 255 / 9), (byte)(i * 255 / 9))));
        }
        (double S, double V)[] rows = [(1, 1), (0.6, 1), (1, 0.65), (0.3, 1)];
        foreach (var (s, v) in rows)
        {
            for (int h = 0; h < 10; h++)
            {
                list.Add(Make(FromHsv(h * 36, s, v)));
            }
        }
        return list;

        static Swatch Make(Color c)
        {
            var brush = new SolidColorBrush(c);
            brush.Freeze();
            return new Swatch(ToHex(c), brush);
        }
    }

    private static Color FromHsv(double h, double s, double v)
    {
        double c = v * s;
        double x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        double m = v - c;
        (double r, double g, double b) = (int)(h / 60) switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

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

    private void SetValue(Color c) => Value = ToHex(c);

    /// <summary>Shows the current value in the preset list, the sliders and the hex field.</summary>
    private void OnValueChanged()
    {
        if (_updating)
        {
            return;
        }
        _updating = true;
        try
        {
            bool ok = TryParse(Value, out var color);
            ComboBoxItem? match = null;
            if (ok)
            {
                foreach (ComboBoxItem item in PresetBox.Items)
                {
                    if (item.Tag is string hex && TryParse(hex, out var p) && p.R == color.R && p.G == color.G && p.B == color.B)
                    {
                        match = item;
                        break;
                    }
                }
            }
            PresetBox.SelectedItem = match ?? PresetBox.Items[^1];
            if (ok)
            {
                RedSlider.Value = color.R;
                GreenSlider.Value = color.G;
                BlueSlider.Value = color.B;
                HexBox.Text = ToHex(color);
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private void PresetBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && PresetBox.SelectedItem is ComboBoxItem { Tag: string hex } && TryParse(hex, out var c))
        {
            SetValue(c);
        }
        else if (!_updating)
        {
            Advanced.IsExpanded = true; // "Custom": go on in the advanced part
        }
    }

    private void Swatch_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string hex } && TryParse(hex, out var c))
        {
            SetValue(c);
        }
    }

    private void Slider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_updating && IsLoaded)
        {
            SetValue(Color.FromRgb((byte)RedSlider.Value, (byte)GreenSlider.Value, (byte)BlueSlider.Value));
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
            SetValue(c);
        }
        else
        {
            OnValueChanged(); // invalid text: back to the current colour
        }
    }
}
