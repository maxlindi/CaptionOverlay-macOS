using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace CaptionOverlay.App.Infrastructure;

/// <summary>Small replacements for the WPF MessageBox / OpenFileDialog.</summary>
public static class Dialogs
{
    /// <summary>The window to use as owner: the active one, else any visible one.</summary>
    public static Window? TopWindow()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            return desktop.Windows.FirstOrDefault(w => w.IsActive && w.IsVisible) ?? desktop.Windows.LastOrDefault(w => w.IsVisible);
        }
        return null;
    }

    /// <summary>Yes/No question; false when no window is available to show it.</summary>
    public static async Task<bool> ConfirmAsync(string text, string title = "CaptionOverlay")
    {
        var owner = TopWindow();
        if (owner is null)
        {
            return false;
        }
        bool result = false;
        var yes = new Button { Content = Loc.Get("Common_Yes"), MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        var no = new Button { Content = Loc.Get("Common_No"), MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        var dialog = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 16,
                Children =
                {
                    new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { yes, no } },
                },
            },
        };
        yes.Click += (_, _) =>
        {
            result = true;
            dialog.Close();
        };
        no.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
        return result;
    }

    /// <summary>Opens a file picker. <paramref name="filter"/> uses the WPF notation "Name (*.a)|*.a;*.b|All|*.*".</summary>
    public static async Task<string?> PickFileAsync(string title, string filter)
    {
        var owner = TopWindow();
        if (owner is null)
        {
            return null;
        }
        var types = new List<FilePickerFileType>();
        string[] parts = filter.Split('|');
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            string[] patterns = parts[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            types.Add(new FilePickerFileType(parts[i]) { Patterns = patterns });
        }
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = types,
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
