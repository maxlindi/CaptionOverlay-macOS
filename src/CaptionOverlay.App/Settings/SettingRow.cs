using Avalonia;
using Avalonia.Controls;

namespace CaptionOverlay.App.Settings;

/// <summary>One line of a settings card: title (and optional explanation) on the left, the control (content) on the right.</summary>
public sealed class SettingRow : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<SettingRow, string?>(nameof(Title));
    public static readonly StyledProperty<string?> SubtitleProperty = AvaloniaProperty.Register<SettingRow, string?>(nameof(Subtitle));

    /// <summary>First visible row of its card: no divider line above it (set by <see cref="SettingsCard"/>).</summary>
    public static readonly StyledProperty<bool> IsFirstProperty = AvaloniaProperty.Register<SettingRow, bool>(nameof(IsFirst));

    static SettingRow() => IsFirstProperty.Changed.AddClassHandler<SettingRow>((r, e) => r.PseudoClasses.Set(":first", e.NewValue is true));

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    public string? Subtitle { get => GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }

    public bool IsFirst { get => GetValue(IsFirstProperty); set => SetValue(IsFirstProperty, value); }
}

/// <summary>The rows of one card, one below the other. Rows that are hidden for the chosen display do not leave a stray divider line.</summary>
public sealed class SettingsCard : StackPanel
{
    protected override Type StyleKeyOverride => typeof(StackPanel);

    protected override Size MeasureOverride(Size availableSize)
    {
        bool first = true;
        foreach (var child in Children)
        {
            if (!child.IsVisible)
            {
                continue;
            }
            if (child is SettingRow row)
            {
                row.IsFirst = first;
            }
            first = false;
        }
        return base.MeasureOverride(availableSize);
    }
}
