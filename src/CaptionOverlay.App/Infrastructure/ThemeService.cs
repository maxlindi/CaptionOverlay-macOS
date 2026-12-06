using Avalonia;
using Avalonia.Styling;
using CaptionOverlay.Core.Settings;

namespace CaptionOverlay.App.Infrastructure;

/// <summary>Light/dark mode through Avalonia's Fluent theme. "System" follows macOS live; Light/Dark pin it.</summary>
public static class ThemeService
{
    public static void Apply(AppTheme theme)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = theme switch
            {
                AppTheme.Light => ThemeVariant.Light,
                AppTheme.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
        }
    }
}
