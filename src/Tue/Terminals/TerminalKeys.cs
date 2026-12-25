using XenoAtom.Terminal;
using XenoAtom.Terminal.UI.Input;
using XTerm.Input;

namespace Tue.Terminals;

static class TerminalKeys
{
    /// <summary>What a key sends, or null when it also arrives as text.</summary>
    public static string? Encode(KeyEventArgs e, XTerm.Terminal screen)
    {
        var (shift, alt, ctrl) = (e.Modifiers.HasFlag(TerminalModifiers.Shift), e.Modifiers.HasFlag(TerminalModifiers.Alt), e.Modifiers.HasFlag(TerminalModifiers.Ctrl));
        switch (e.Key)
        {
            // Ctrl+J arrives as Enter with a line feed.
            case TerminalKey.Enter when e.Char == '\n': return "\n";
            // Shift+Enter has no code of its own. Programs with multi-line input take Escape and Enter as a line break.
            case TerminalKey.Enter: return shift || alt ? "\e\r" : "\r";
            case TerminalKey.Escape: return alt ? "\e\e" : "\e";
            case TerminalKey.Tab when alt: return "\e\t";
            case TerminalKey.Space when ctrl && !alt: return "\0";
        }
        Key? named = e.Key switch
        {
            TerminalKey.Tab => Key.Tab,
            TerminalKey.Backspace => Key.Backspace,
            TerminalKey.Up => Key.UpArrow,
            TerminalKey.Down => Key.DownArrow,
            TerminalKey.Left => Key.LeftArrow,
            TerminalKey.Right => Key.RightArrow,
            TerminalKey.Home => Key.Home,
            TerminalKey.End => Key.End,
            TerminalKey.PageUp => Key.PageUp,
            TerminalKey.PageDown => Key.PageDown,
            TerminalKey.Insert => Key.Insert,
            TerminalKey.Delete => Key.Delete,
            >= TerminalKey.F1 and <= TerminalKey.F12 => Key.F1 + (e.Key - TerminalKey.F1),
            _ => null,
        };
        if (named is { } key) return screen.GenerateKeyInput(key, Modifiers(e.Modifiers));
        if (e.Char is not { } c) return null;
        if (ctrl && alt && !char.IsControl(c)) return null;
        if (alt) return $"\e{(shift ? char.ToUpperInvariant(c) : c)}";
        // The library knows this one only as Ctrl+^.
        if (ctrl && c == '6') return "\x1e";
        return ctrl || char.IsControl(c) ? c.ToString() : null;
    }

    public static KeyModifiers Modifiers(TerminalModifiers modifiers)
        => (modifiers.HasFlag(TerminalModifiers.Shift) ? KeyModifiers.Shift : 0)
         | (modifiers.HasFlag(TerminalModifiers.Alt) ? KeyModifiers.Alt : 0)
         | (modifiers.HasFlag(TerminalModifiers.Ctrl) ? KeyModifiers.Control : 0);
}
