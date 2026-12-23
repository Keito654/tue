using XenoAtom.Terminal.UI.Input;

namespace CsTtt.Editing;

/// <summary>Repairs text input before a text field sees it. Every field that takes text must use one.</summary>
/// <remarks>
/// Two gaps are covered. A shortcut such as Ctrl+K E still delivers the text "e" after its command ran.
/// Windows delivers characters outside the BMP (𠮟, emoji) as two key events and no text at all. Other systems
/// send the same two key events but the text as well, so there the keys must be ignored.
/// </remarks>
sealed class TextGate(bool joinSurrogateKeys)
{
    public TextGate() : this(OperatingSystem.IsWindows()) { }

    // One per UI thread, like the framework's own focus and binding state.
    [ThreadStatic] static char? _shortcutText;
    char _high;

    /// <summary>Drops the text that belongs to the key which just completed a shortcut.</summary>
    public static void DropTextOf(char? key) => _shortcutText = key;

    /// <summary>Call first for every key. Returns text when the key completed a surrogate pair.</summary>
    public string? OnKey(KeyEventArgs e)
    {
        _shortcutText = null;
        if (!joinSurrogateKeys || e.Char is not { } c || !char.IsSurrogate(c)) return null;
        e.Handled = true;
        if (char.IsHighSurrogate(c)) { _high = c; return null; }
        var text = _high == 0 ? null : new string([_high, c]);
        _high = '\0';
        return text;
    }

    /// <summary>Whether this text was typed for the field.</summary>
    public static bool Accepts(TextInputEventArgs e)
    {
        var dropped = _shortcutText is { } key && e.Text.Length == 1 && char.ToLowerInvariant(e.Text[0]) == char.ToLowerInvariant(key);
        _shortcutText = null;
        return !dropped;
    }
}
