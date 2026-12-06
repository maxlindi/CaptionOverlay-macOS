using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using CaptionOverlay.App.Hotkeys;
using CaptionOverlay.App.Infrastructure;

namespace CaptionOverlay.App.Settings;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _vm;
    private readonly ApiKeyField _keyField;

    public SettingsWindow(SettingsViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        _keyField = new ApiKeyField(ApiKeyBox);
        _keyField.Show(vm.HasStoredApiKey);
        vm.PropertyChanged += OnViewModelChanged;
        foreach (var box in new[] { HotkeyEditBox, HotkeyPauseBox, HotkeyClearBox })
        {
            // Tunnel: the key is taken before the text box handles it itself.
            box.AddHandler(KeyDownEvent, Hotkey_OnPreviewKeyDown, RoutingStrategies.Tunnel);
        }
        Closed += (_, _) =>
        {
            vm.PropertyChanged -= OnViewModelChanged;
            vm.Dispose();
        };
    }

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.HasStoredApiKey))
        {
            _keyField.Show(_vm.HasStoredApiKey); // other provider, or the key was saved/removed
        }
    }

    /// <summary>Selects a tab by its English name ("Models"), matching the TabItem's x:Name ("ModelsTab"); headers are localized.</summary>
    public void SelectTab(string? name)
    {
        if (name is null)
        {
            return;
        }
        foreach (var item in Tabs.Items)
        {
            if (item is TabItem tab && string.Equals(tab.Name, name + "Tab", StringComparison.OrdinalIgnoreCase))
            {
                Tabs.SelectedItem = tab;
            }
        }
    }

    private void ManageModels_OnClick(object? sender, RoutedEventArgs e) => Tabs.SelectedItem = ModelsTab;

    private void OpenApiTab_OnClick(object? sender, RoutedEventArgs e) => Tabs.SelectedItem = ApiTab;

    private void SaveKey_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_keyField.EnteredKey is { } key)
        {
            _vm.SetApiKey(key); // empty removes the key
        }
    }

    /// <summary>Captures a key combination into the hotkey text box.</summary>
    private void Hotkey_OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox box)
        {
            return;
        }
        var key = e.Key;
        if (key is Key.Tab)
        {
            return; // leave the field
        }
        e.Handled = true;
        if (key is Key.Back or Key.Delete)
        {
            box.Text = "";
        }
        else if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None)
        {
            return; // wait for the actual key
        }
        else if (e.KeyModifiers != KeyModifiers.None)
        {
            box.Text = new Hotkey(e.KeyModifiers, key).ToString();
        }
    }
}
