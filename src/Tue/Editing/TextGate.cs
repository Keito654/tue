using Tue.App;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Input;

namespace Tue.Editing;

interface ITakesText
{
    TextGate Gate { get; }
}

/// <remarks>
/// Three gaps are covered. A shortcut such as Ctrl+K E still delivers the text "e" after its command ran.
/// Keys that are read together, such as "あ", Backspace, Ctrl+A and "い", arrive one by one without a name, and then
/// again as one text with everything in it. Whatever follows a letter has to wait here until that text comes.
/// Windows delivers characters outside the BMP (𠮟, emoji) as two surrogate key events (and, with VT input,
/// lone-surrogate text events for each half). Other systems send the complete text as well, so there the keys must be ignored.
/// </remarks>
sealed class TextGate(Visual field, Action<string> insert, Action<KeyEventArgs> press)
{
    readonly record struct Input(char Letter, TerminalKeyEvent? Key = null, Action? Run = null);
    /// <summary><see cref="Refused"/> is the second key of a shortcut that does not exist. Alone it is no text, but an input method may have sent it with others.</summary>
    enum Use { Text, Command, Refused }

    static readonly TimeSpan LongestWait = TimeSpan.FromMilliseconds(50);

    static readonly List<(char Letter, Use Use)> _seen = [];
    static List<Input> _waiting = [];
    readonly bool? _joinsSurrogateKeys;
    char _high;

    public bool JoinsSurrogateKeys
    {
        get => _joinsSurrogateKeys ?? (OperatingSystem.IsWindows() && @field.App?.Terminal.Backend.GetType().Name == "WindowsConsoleTerminalBackend");
        init => _joinsSurrogateKeys = value;
    }

    /// <summary>Notes a letter that ran a command. The text that follows has it as well.</summary>
    public static void DropTextOf(char letter) => _seen.Add((letter, Use.Command));

    public static void Refuse(Visual? focused, char letter)
    {
        _seen.Add((letter, Use.Refused));
        if (focused is ITakesText) _waiting.Add(new(letter));
    }

    public static void InOrder(Visual? focused, Action run)
    {
        if (focused is ITakesText { Gate: var gate } && _waiting.Count > 0) gate.Wait(new('\0', Run: run));
        else run();
    }

    void Wait(Input input)
    {
        var batch = _waiting;
        batch.Add(input);
        // The text could go to something else, when the focus moves at this very moment.
        Task.Delay(LongestWait).ContinueWith(_ => field.App?.Post(() => { if (_waiting == batch) ProcessAll(withLetters: false); }), TaskScheduler.Default);
    }

    void ProcessAll(bool withLetters)
    {
        var batch = _waiting;
        _waiting = [];
        for (var i = 0; i < batch.Count; i++)
        {
            var gate = (field.App?.FocusedElement as ITakesText)?.Gate ?? this;
            if (batch[i].Run is { } run) run();
            else if (batch[i].Key is { } key) gate.Press(key);
            else
            {
                var start = i;
                while (i + 1 < batch.Count && batch[i + 1] is { Key: null, Run: null }) i++;
                if (withLetters) gate.Insert(string.Concat(batch[start..(i + 1)].Select(input => input.Letter)));
            }
        }
    }

    void Insert(string text) => insert(text);
    void Press(TerminalKeyEvent key) => press(new KeyEventArgs { RawEvent = key });

    public void OnKey(KeyEventArgs e)
    {
        if (CommandRoot.Press(field, e)) return;
        if (CommandRoot.TakesOptionArrows(field) && Stroke.OptionArrow(e.RawEvent) is var arrow && arrow != e.RawEvent)
        {
            e.Handled = true;
            e = new KeyEventArgs { RawEvent = arrow };
        }
        if (e is not { Key: TerminalKey.Unknown, Char: { } c }) { _high = '\0'; _seen.Clear(); press(e); return; }
        if (char.IsControl(c))
        {
            _high = '\0';
            _seen.Clear();
            var name = Named(e);
            if (_waiting.Count == 0 && name is null) { press(e); return; }
            var key = name is null ? e.RawEvent : new TerminalKeyEvent { Key = name.Value, Char = c };
            if (_waiting.Count > 0) Wait(new('\0', key)); else Press(key);
            e.Handled = true;
        }
        else if (JoinsSurrogateKeys && char.IsSurrogate(c))
        {
            if (char.IsHighSurrogate(c)) _high = c;
            else if (_high != 0)
            {
                var pair = new string([_high, c]);
                _high = '\0';
                if (_waiting.Count > 0) Wait(new('\0', Run: () => insert(pair)));
                else insert(pair);
            }
            e.Handled = true;
        }
        else
        {
            _high = '\0';
            press(e);
            if (e.Handled) DropTextOf(c);
            else if ((e.Modifiers & (TerminalModifiers.Ctrl | TerminalModifiers.Alt | TerminalModifiers.Meta)) == 0) { _seen.Add((c, Use.Text)); _waiting.Add(new(c)); }
        }
    }

    /// <remarks>With the kitty protocol, Ctrl+M, Ctrl+I and Ctrl+H are keys of their own.</remarks>
    TerminalKey? Named(KeyEventArgs e) => (e.Char, e.Modifiers.HasFlag(TerminalModifiers.Ctrl)) switch
    {
        ('\r' or '\n', false) => TerminalKey.Enter,
        ('\t', false) => TerminalKey.Tab,
        ('\x7f', false) => TerminalKey.Backspace,
        ('\b', _) when Stroke.EncodingOf(field.App) != KeyEncoding.Kitty => TerminalKey.Backspace,
        _ => null,
    };

    public void OnText(TextInputEventArgs e)
    {
        e.Handled = true;
        if (JoinsSurrogateKeys && e.Text.Length == 1 && char.IsSurrogate(e.Text[0])) return;
        // Older letters may still be there, when their text went to something else.
        var seen = _seen.TakeLast(e.Text.Length).ToArray();
        var isSeen = e.Text.Equals(string.Concat(seen.Select(key => key.Letter)), StringComparison.OrdinalIgnoreCase);
        _seen.Clear();
        if (e.Text.Any(char.IsControl) || _waiting.Any(input => input.Key is not null || input.Run is not null)) { ProcessAll(withLetters: true); return; }
        _waiting = [];
        var text = isSeen ? string.Concat(e.Text.Where((_, i) => seen[i].Use is Use.Text || seen[i].Use is Use.Refused && e.Text.Length > 1)) : e.Text;
        if (text.Length > 0) insert(text);
    }
}
