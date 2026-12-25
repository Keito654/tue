using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;

namespace Tue.App;

/// <summary>How the terminal sends keys.</summary>
enum KeyEncoding
{
    /// <summary>The bytes that terminals have always sent. Many keys look the same, and some send nothing.</summary>
    Vt,
    /// <summary>The kitty keyboard protocol.</summary>
    Kitty,
    /// <summary>The Windows console, which sends the same bytes with a few differences.</summary>
    Windows,
}

/// <summary>One key press under its name in keybindings.json, such as "ctrl+shift+p", "alt+left" or "f12".</summary>
/// <remarks>A symbol goes by the key that has it on a US keyboard, so "ctrl+?" is the same as "ctrl+shift+/".</remarks>
readonly record struct Stroke(string Key, TerminalModifiers Modifiers = TerminalModifiers.None)
{
    const string Shifted = "~!@#$%^&*()_+{}|:\"<>?";
    const string Unshifted = "`1234567890-=[]\\;',./";

    static readonly Dictionary<TerminalKey, string> Names = Enum.GetValues<TerminalKey>().Where(key => key != TerminalKey.Unknown).ToDictionary(key => key, key => key.ToString().ToLowerInvariant());

    public bool Ctrl => Modifiers.HasFlag(TerminalModifiers.Ctrl);
    public bool Shift => Modifiers.HasFlag(TerminalModifiers.Shift);
    public bool Alt => Modifiers.HasFlag(TerminalModifiers.Alt);
    public bool Cmd => Modifiers.HasFlag(TerminalModifiers.Meta);

    public static KeyEncoding EncodingOf(TerminalApp? app) => app?.Terminal.Capabilities.ExtendedKeyProtocol switch
    {
        TerminalExtendedKeyProtocol.KittyKeyboard => KeyEncoding.Kitty,
        TerminalExtendedKeyProtocol.WindowsConsole => KeyEncoding.Windows,
        _ => KeyEncoding.Vt,
    };

    /// <exception cref="FormatException">With a message for the user.</exception>
    public static Stroke Parse(string text)
    {
        var (key, modifiers) = (text.ToLowerInvariant(), TerminalModifiers.None);
        while (key.IndexOf('+') is > 0 and var at && at < key.Length - 1)
        {
            modifiers |= key[..at] switch
            {
                "ctrl" => TerminalModifiers.Ctrl,
                "shift" => TerminalModifiers.Shift,
                "alt" => TerminalModifiers.Alt,
                "cmd" or "meta" or "super" or "win" => TerminalModifiers.Meta,
                var other => throw new FormatException($"「{other}」というキーはありません"),
            };
            key = key[(at + 1)..];
        }
        key = key switch { "esc" => "escape", "return" => "enter", "pgup" => "pageup", "pgdn" => "pagedown", "backtick" => "`", " " => "space", _ => key };
        if (key is [var c]) return Named(c, modifiers);
        return Names.ContainsValue(key) ? new(key, modifiers) : throw new FormatException($"「{text}」というキーはありません");
    }

    static Stroke Named(char c, TerminalModifiers modifiers) => c switch
    {
        ' ' => new("space", modifiers),
        _ when Shifted.IndexOf(c) is >= 0 and var at => new(Unshifted[at].ToString(), modifiers | TerminalModifiers.Shift),
        _ when char.IsUpper(c) => new(char.ToLowerInvariant(c).ToString(), modifiers | TerminalModifiers.Shift),
        _ => new(c.ToString(), modifiers),
    };

    /// <summary>The key that an event stands for, or null when it has no name.</summary>
    public static Stroke? From(TerminalKeyEvent e, KeyEncoding encoding)
    {
        const TerminalModifiers ctrl = TerminalModifiers.Ctrl, shift = TerminalModifiers.Shift;
        // With the kitty protocol Ctrl+J has a name, so this is Shift+Enter in a terminal that is set up for chat programs.
        if (e is { Key: TerminalKey.Enter or TerminalKey.Unknown, Char: '\n', Modifiers: TerminalModifiers.None } && encoding != KeyEncoding.Kitty)
            return encoding == KeyEncoding.Windows ? new("enter", ctrl) : new("j", ctrl);
        if (e.Key != TerminalKey.Unknown) return new(Names[e.Key], e.Modifiers);
        if (e.Char is not { } c) return null;
        var isShifted = e.Modifiers.HasFlag(shift);
        switch (c)
        {
            // The byte of Ctrl+H is also what Ctrl+Backspace sends, and Backspace in some terminals.
            case '\b' when encoding != KeyEncoding.Kitty: return new("backspace");
            case '\r' or '\t' when !e.Modifiers.HasFlag(ctrl): return new(c == '\r' ? "enter" : "tab");
            case '\x7f': return e.Modifiers.HasFlag(ctrl) ? new("/", e.Modifiers | shift) : new("backspace");
            // Ctrl+Space has a name in the kitty protocol, so this is Ctrl+@. Japanese keyboards have the @ where VS Code looks for the `.
            case '\0': return encoding == KeyEncoding.Kitty ? new("`", e.Modifiers | ctrl) : new("space", e.Modifiers | ctrl);
            case '\x1b': return new("[", e.Modifiers | ctrl);
            case '\x1c': return new("\\", e.Modifiers | ctrl);
            case '\x1d': return new("]", e.Modifiers | ctrl);
            // Some terminals report the shifted symbol, and then ~ and ^ end up as the same control character.
            case '\x1e': return new(isShifted ? "`" : "6", e.Modifiers | ctrl);
            case '\x1f': return new("/", e.Modifiers | ctrl);
            case < ' ': return new(((char)('a' + c - 1)).ToString(), e.Modifiers | ctrl);
            default: return Named(c, e.Modifiers);
        }
    }

    /// <summary>
    /// Terminals on macOS send Option+Left and Option+Right as ESC b and ESC f, which shells take for moves by a word.
    /// Alt+B and Alt+F look the same then, but few people have an Option key that works as Alt.
    /// </summary>
    public static TerminalKeyEvent OptionArrow(TerminalKeyEvent e) => e is { Key: TerminalKey.Unknown, Modifiers: TerminalModifiers.Alt, Char: 'b' or 'f' }
        ? new TerminalKeyEvent { Key = e.Char == 'b' ? TerminalKey.Left : TerminalKey.Right, Modifiers = TerminalModifiers.Alt }
        : e;

    /// <summary>What else the user may have pressed as the second of two keys, where nothing depends on the key itself.</summary>
    public Stroke AsSecond(KeyEncoding encoding) => this switch
    {
        // CapsLock.
        { Modifiers: TerminalModifiers.Shift, Key: [var c] } when char.IsLetter(c) => new(Key),
        { Modifiers: TerminalModifiers.None } when encoding != KeyEncoding.Kitty => Key switch
        {
            "tab" => new("i", TerminalModifiers.Ctrl),
            "enter" => new("m", TerminalModifiers.Ctrl),
            "backspace" => new("h", TerminalModifiers.Ctrl),
            _ => this,
        },
        _ => this,
    };

    /// <summary>Whether tue can tell the key from every other one. The Command key never counts, because most terminals use it themselves.</summary>
    public bool IsSentBy(KeyEncoding encoding)
    {
        if (Cmd) return false;
        // XenoAtom.Terminal drops the codes that the kitty protocol has for these.
        if (encoding == KeyEncoding.Kitty) return Key switch
        {
            "f1" or "f2" or "f4" => Modifiers != TerminalModifiers.None,
            "f3" => false,
            "space" => Modifiers != TerminalModifiers.Shift,
            _ => true,
        };
        return Key switch
        {
            "enter" => Modifiers == TerminalModifiers.None || (encoding == KeyEncoding.Windows && Modifiers == TerminalModifiers.Ctrl),
            "tab" => !Ctrl && !Alt,
            "escape" or "backspace" => Modifiers == TerminalModifiers.None,
            "space" => !Shift && !Alt,
            [var c] when Ctrl => !Shift && !Alt && (c is '\\' or ']' or '/' || (char.IsAsciiLetter(c) && c is not ('h' or 'i' or 'm') && (c != 'j' || encoding == KeyEncoding.Vt))),
            // ESC O, ESC P and ESC X begin longer codes, and XenoAtom.Terminal drops ESC before most symbols.
            [var c] when Alt => char.IsAsciiLetter(c) ? !Shift || c is not ('o' or 'p' or 'x') : !Shift && (char.IsAsciiDigit(c) || c is '`' or ';' or '=' or '\\'),
            _ => true,
        };
    }

    /// <summary>Whether a program in a terminal can do something with the key. The others arrive there as a different key.</summary>
    public bool IsForPrograms => !Cmd && !(Ctrl && (Key == "tab" || (Key is [var c] && (Shift || !(char.IsAsciiLetter(c) || c is '\\' or ']' or '[' or '/' or '-' or '6')))));

    public override string ToString() => $"{(Ctrl ? "ctrl+" : "")}{(Shift ? "shift+" : "")}{(Alt ? "alt+" : "")}{(Cmd ? "cmd+" : "")}{Key}";

    public string Shown => string.Join('+', ToString().Split('+').Select(part => part switch { "pageup" => "PageUp", "pagedown" => "PageDown", _ => char.ToUpperInvariant(part[0]) + part[1..] }));
}

/// <summary>One key, or two that are pressed one after the other.</summary>
readonly record struct Shortcut(Stroke First, Stroke? Second = null)
{
    /// <exception cref="FormatException">With a message for the user.</exception>
    public static Shortcut Parse(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries) switch
    {
        [var only] => new(Stroke.Parse(only)),
        [var first, var second] => new(Stroke.Parse(first), Stroke.Parse(second)),
        [] => throw new FormatException("キーが空です"),
        _ => throw new FormatException($"「{text}」のように3つ以上続けて押すキーは使えません"),
    };

    public bool IsSentBy(KeyEncoding encoding) => First.IsSentBy(encoding) && Second?.IsSentBy(encoding) != false;
    public override string ToString() => Second is { } second ? $"{First} {second}" : First.ToString();
    public string Shown => Second is { } second ? $"{First.Shown} {second.Shown}" : First.Shown;
}
