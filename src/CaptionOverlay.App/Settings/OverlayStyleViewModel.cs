using CaptionOverlay.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CaptionOverlay.App.Settings;

/// <summary>
/// The editable look of one overlay part (Caption or Fast Reading). Both parts use this same set of properties and the
/// same editor in Settings; each one is stored separately in <see cref="OverlayTextStyle"/>.
/// </summary>
public sealed partial class OverlayStyleViewModel : ObservableObject
{
    [ObservableProperty] public partial string FontFamily { get; set; } = "";
    [ObservableProperty] public partial double FontSize { get; set; }
    [ObservableProperty] public partial double FontWeight { get; set; }
    [ObservableProperty] public partial string TextColor { get; set; } = "";
    [ObservableProperty] public partial string OutlineColor { get; set; } = "";
    [ObservableProperty] public partial double OutlineThickness { get; set; }
    [ObservableProperty] public partial string BackgroundColor { get; set; } = "";
    [ObservableProperty] public partial double BackgroundOpacity { get; set; }

    private double _lastOpacity = 0.7;

    /// <summary>Simple on/off for the background: off sets the opacity to 0, on brings back the last opacity.</summary>
    public bool ShowBackground
    {
        get => BackgroundOpacity > 0.001;
        set
        {
            if (value == ShowBackground)
            {
                return;
            }
            BackgroundOpacity = value ? _lastOpacity : 0;
        }
    }

    partial void OnBackgroundOpacityChanged(double value)
    {
        if (value > 0.001)
        {
            _lastOpacity = value;
        }
        OnPropertyChanged(nameof(ShowBackground));
    }

    /// <summary>Font names for the font drop-down (shared list, set by the settings view model).</summary>
    public IReadOnlyList<string> FontFamilies { get; init; } = [];

    /// <summary>Raised when the user changed any value (not while loading), so the overlay updates live.</summary>
    public event Action? Edited;

    public bool IsLoading { get; private set; }

    public void LoadFrom(OverlayTextStyle s)
    {
        IsLoading = true;
        try
        {
            FontFamily = s.FontFamily;
            FontSize = s.FontSize;
            FontWeight = s.FontWeight;
            TextColor = s.TextColor;
            OutlineColor = s.OutlineColor;
            OutlineThickness = s.OutlineThickness;
            BackgroundColor = s.BackgroundColor;
            BackgroundOpacity = s.BackgroundOpacity;
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Takes over the properties all display modes share (everything except the size). Raises <see cref="Edited"/> once
    /// when <paramref name="notify"/> is set, not once per property.
    /// </summary>
    public void CopyCommonFrom(OverlayStyleViewModel s, bool notify)
    {
        IsLoading = true;
        try
        {
            FontFamily = s.FontFamily;
            FontWeight = s.FontWeight;
            TextColor = s.TextColor;
            OutlineColor = s.OutlineColor;
            OutlineThickness = s.OutlineThickness;
            BackgroundColor = s.BackgroundColor;
            BackgroundOpacity = s.BackgroundOpacity;
        }
        finally
        {
            IsLoading = false;
        }
        if (notify)
        {
            Edited?.Invoke();
        }
    }

    public void SaveTo(OverlayTextStyle s)
    {
        s.FontFamily = string.IsNullOrWhiteSpace(FontFamily) ? "Segoe UI" : FontFamily;
        s.FontSize = Math.Clamp(FontSize, 8, 160);
        s.FontWeight = (int)FontWeight;
        s.TextColor = TextColor;
        s.OutlineColor = OutlineColor;
        s.OutlineThickness = OutlineThickness;
        s.BackgroundColor = BackgroundColor;
        s.BackgroundOpacity = BackgroundOpacity;
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (!IsLoading)
        {
            Edited?.Invoke();
        }
    }
}
