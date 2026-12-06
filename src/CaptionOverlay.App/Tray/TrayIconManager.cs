using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using CaptionOverlay.Core.Settings;

namespace CaptionOverlay.App.Tray;

/// <summary>Menu bar icon + menu. The menu is rebuilt every time it opens so it always reflects the current state.</summary>
public sealed class TrayIconManager : IDisposable
{
    private readonly AppController _app;
    private readonly TrayIcon _icon;
    private readonly NativeMenu _menu = new();

    public TrayIconManager(AppController app)
    {
        _app = app;
        _icon = new TrayIcon
        {
            ToolTipText = "CaptionOverlay",
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://CaptionOverlay/Assets/tray.png"))),
            Menu = _menu,
        };
        _menu.Opening += (_, _) => BuildMenu();
        _icon.Clicked += (_, _) => _app.ShowSettings();
        BuildMenu();
        _icon.IsVisible = true;
        // Attach to the application as well (the documented way); harmless if the icon already works on its own.
        TrayIcon.SetIcons(Application.Current!, [_icon]);
    }

    public void SetToolTip(string text) => _icon.ToolTipText = text.Length > 120 ? text[..120] : text;

    /// <summary>Notification Center banner (no click action: macOS notifications from scripts can't call back).</summary>
    public void Notify(string title, string message, Action? onClick = null)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        try
        {
            static string Esc(string s) => s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
            var info = new ProcessStartInfo("/usr/bin/osascript") { UseShellExecute = false };
            info.ArgumentList.Add("-e");
            info.ArgumentList.Add($"display notification \"{Esc(message)}\" with title \"{Esc(title)}\"");
            Process.Start(info)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // notifications are best effort
        }
    }

    public void Dispose() => _icon.Dispose();

    private void BuildMenu()
    {
        _menu.Items.Clear();
        _menu.Items.Add(Item(Loc.Get(_app.IsListening ? "Tray_StopListening" : "Tray_StartListening"), async () => await _app.ToggleListeningAsync()));
        _menu.Items.Add(Item(Loc.Get(_app.IsPaused ? "Tray_Resume" : "Tray_Pause"), _app.TogglePause, enabled: _app.IsListening));
        _menu.Items.Add(Item(Loc.Get("Tray_EditOverlay"), _app.ToggleEditMode));
        _menu.Items.Add(Item(Loc.Get("Tray_ClearOverlay"), _app.ClearOverlay));
        _menu.Items.Add(new NativeMenuItemSeparator());
        _menu.Items.Add(BuildEngineMenu());
        _menu.Items.Add(BuildLanguageMenu());
        _menu.Items.Add(new NativeMenuItemSeparator());
        _menu.Items.Add(Item(Loc.Get("Tray_CopyTranscript"), _app.CopyTranscript));
        _menu.Items.Add(Item(Loc.Get("Tray_SplitTranscript"), _app.SplitTranscriptNow, enabled: _app.Settings.Transcripts.AutoSave));
        _menu.Items.Add(Item(Loc.Get("Tray_OpenTranscripts"), _app.OpenTranscriptsFolder));
        _menu.Items.Add(new NativeMenuItemSeparator());
        _menu.Items.Add(Item(Loc.Get("Tray_Settings"), () => _app.ShowSettings()));
        _menu.Items.Add(Item(Loc.Get("Tray_Quit"), async () => await _app.QuitAsync()));
    }

    private NativeMenuItem BuildEngineMenu()
    {
        var engine = _app.Settings.Engine;
        var installed = _app.ModelStore.GetInstalled(_app.Catalog);
        string current = engine.Mode == EngineMode.Api
            ? Loc.Format("Tray_Api", CaptionOverlay.Core.Transcription.ApiProviderPreset.Find(_app.Settings.Api.Provider).Name)
            : Loc.Format("Tray_Local", installed.FirstOrDefault(m => m.Id == engine.ModelId)?.DisplayName ?? Loc.Get("Tray_NoModel"));
        var root = new NativeMenuItem(Loc.Format("Tray_Engine", current)) { Menu = new NativeMenu() };

        foreach (var model in installed)
        {
            root.Menu.Items.Add(Item(Loc.Format("Tray_Local", model.DisplayName), () => _app.SwitchEngine(EngineMode.Local, model.Id),
                checkedState: engine.Mode == EngineMode.Local && engine.ModelId == model.Id));
        }
        if (installed.Count == 0)
        {
            root.Menu.Items.Add(new NativeMenuItem(Loc.Get("Tray_NoLocalModels")) { IsEnabled = false });
        }
        root.Menu.Items.Add(new NativeMenuItemSeparator());
        root.Menu.Items.Add(Item(Loc.Format("Tray_Api", CaptionOverlay.Core.Transcription.ApiProviderPreset.Find(_app.Settings.Api.Provider).Name),
            () => _app.SwitchEngine(EngineMode.Api), checkedState: engine.Mode == EngineMode.Api));
        root.Menu.Items.Add(new NativeMenuItemSeparator());
        root.Menu.Items.Add(Item(Loc.Get("Tray_ManageModels"), () => _app.ShowSettings("Models")));
        return root;
    }

    /// <summary>Spoken language, switchable in two clicks (listening restarts with it); disabled when the model fixes it.</summary>
    private NativeMenuItem BuildLanguageMenu()
    {
        var languages = CaptionOverlay.App.Settings.SettingsViewModel.Languages;
        string LabelOf(string code) => languages.FirstOrDefault(c => c.Value == code)?.Label ?? code;

        if (_app.ModelForcedLanguage() is { } forced)
        {
            return new NativeMenuItem(Loc.Format("Tray_LanguageFixed", LabelOf(forced))) { IsEnabled = false };
        }
        string current = _app.Settings.Engine.Language;
        var root = new NativeMenuItem(Loc.Format("Tray_Language", LabelOf(current))) { Menu = new NativeMenu() };
        foreach (var choice in languages)
        {
            string code = choice.Value!;
            root.Menu!.Items.Add(Item(choice.Label, () => _app.SetSpokenLanguage(code), checkedState: code == current));
            if (code == "auto")
            {
                root.Menu.Items.Add(new NativeMenuItemSeparator());
            }
        }
        return root;
    }

    private static NativeMenuItem Item(string header, Action action, bool enabled = true, bool? checkedState = null)
    {
        var item = new NativeMenuItem(header) { IsEnabled = enabled };
        if (checkedState is { } isChecked)
        {
            item.ToggleType = MenuItemToggleType.CheckBox;
            item.IsChecked = isChecked;
        }
        item.Click += (_, _) => action();
        return item;
    }
}
