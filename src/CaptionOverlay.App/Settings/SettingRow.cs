using System.Windows;
using System.Windows.Controls;

namespace CaptionOverlay.App.Settings;

/// <summary>One line of a settings card: title (and optional explanation) on the left, the control (content) on the right.</summary>
public sealed class SettingRow : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingRow));
    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(SettingRow));

    /// <summary>First visible row of its card: no divider line above it (set by <see cref="SettingsCard"/>).</summary>
    public static readonly DependencyProperty IsFirstProperty = DependencyProperty.Register(nameof(IsFirst), typeof(bool), typeof(SettingRow));

    static SettingRow() => DefaultStyleKeyProperty.OverrideMetadata(typeof(SettingRow), new FrameworkPropertyMetadata(typeof(SettingRow)));

    public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    public string? Subtitle { get => (string?)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }

    public bool IsFirst { get => (bool)GetValue(IsFirstProperty); set => SetValue(IsFirstProperty, value); }
}

/// <summary>The rows of one card, one below the other. Rows that are hidden for the chosen display do not leave a stray divider line.</summary>
public sealed class SettingsCard : StackPanel
{
    protected override Size MeasureOverride(Size constraint)
    {
        bool first = true;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                continue;
            }
            if (child is SettingRow row)
            {
                row.IsFirst = first;
            }
            first = false;
        }
        return base.MeasureOverride(constraint);
    }
}
