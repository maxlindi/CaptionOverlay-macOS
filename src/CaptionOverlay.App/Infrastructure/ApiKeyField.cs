using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace CaptionOverlay.App.Infrastructure;

/// <summary>
/// Makes a password <see cref="TextBox"/> show a stored API key as a row of dots without ever holding the key: the box is filled
/// with placeholder characters, and the first edit (typing, pasting, Backspace/Delete) replaces them. Saving the untouched
/// placeholder changes nothing; saving an empty box removes the key.
/// </summary>
public sealed class ApiKeyField
{
    private static readonly string Placeholder = new('•', 20);
    private readonly TextBox _box;
    private bool _showingStored;

    public ApiKeyField(TextBox box)
    {
        _box = box;
        box.PasswordChar = '•';
        box.AddHandler(InputElement.TextInputEvent, (_, _) => DropPlaceholder(), RoutingStrategies.Tunnel);
        box.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key is (Key.Back or Key.Delete) && DropPlaceholder())
            {
                e.Handled = true; // the placeholder goes as a whole, nothing more to delete
            }
        }, RoutingStrategies.Tunnel);
        box.PastingFromClipboard += (_, _) => DropPlaceholder();
    }

    /// <summary>The text to save, or null when the box still shows the stored key (nothing to change).</summary>
    public string? EnteredKey => _showingStored ? null : _box.Text ?? "";

    /// <summary>Shows dots when a key is stored, an empty box otherwise.</summary>
    public void Show(bool keyStored)
    {
        _box.Text = keyStored ? Placeholder : "";
        _showingStored = keyStored;
    }

    /// <returns>Whether the placeholder was shown (and is now gone).</returns>
    private bool DropPlaceholder()
    {
        if (!_showingStored)
        {
            return false;
        }
        _showingStored = false;
        _box.Text = "";
        _box.CaretIndex = 0;
        return true;
    }
}
