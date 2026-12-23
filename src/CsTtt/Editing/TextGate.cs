using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Input;

namespace CsTtt.Editing;

/// <summary>Repairs text input before a text field sees it. Every field that takes text must use one.</summary>
/// <remarks>
/// Three gaps are covered. A shortcut such as Ctrl+K E still delivers the text "e" after its command ran.
/// Keys that arrive together, such as "あ", Backspace, Backspace, are delivered as three keys without a name and then as one text with everything in it.
/// Windows delivers characters outside the BMP (𠮟, emoji) as two key events and no text at all. Other systems
/// send the same two key events but the text as well, so there the keys must be ignored.
/// </remarks>
sealed class TextGate(Visual field, Action<string> insert, Action backspace)
{
    const char Delete = '\x7f';

    static char? _shortcutText;
    char _high;
    int _deletes;

    public bool JoinsSurrogateKeys { get; init; } = OperatingSystem.IsWindows();

    /// <summary>Drops the text that belongs to the key which just completed a shortcut.</summary>
    public static void DropTextOf(char? key) => _shortcutText = key;

    /// <summary>Call first for every key. True means that the key needs nothing more.</summary>
    public bool OnKey(KeyEventArgs e)
    {
        _shortcutText = null;
        if (e is { Key: TerminalKey.Unknown, Modifiers: TerminalModifiers.None, Char: { } c } && (c == Delete || !char.IsControl(c)))
        {
            // A text that has the same Backspace in its right place may follow. Without one, it counts once these events are done.
            if (c == Delete && _deletes++ == 0) field.App?.Post(() => Flush(0));
            if (JoinsSurrogateKeys && char.IsSurrogate(c))
            {
                if (char.IsHighSurrogate(c)) _high = c;
                else if (_high != 0) { insert(new string([_high, c])); _high = '\0'; }
                e.Handled = true;
            }
            e.Handled |= c == Delete;
        }
        else Flush(0);
        return e.Handled;
    }

    public void OnText(TextInputEventArgs e)
    {
        e.Handled = true;
        var dropped = _shortcutText is { } key && e.Text.Length == 1 && char.ToLowerInvariant(e.Text[0]) == char.ToLowerInvariant(key);
        _shortcutText = null;
        if (dropped) return;
        var parts = e.Text.Split(Delete);
        Flush(parts.Length - 1);
        _deletes = 0;
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0) backspace();
            if (parts[i].Length > 0) insert(parts[i]);
        }
    }

    void Flush(int keep)
    {
        for (; _deletes > keep; _deletes--) backspace();
    }
}
