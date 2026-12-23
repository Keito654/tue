using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Input;

namespace CsTtt.Editing;

/// <summary>Every control that takes typed text is one of these.</summary>
interface ITakesText
{
    TextGate Gate { get; }
}

/// <summary>Repairs keyboard input before a field sees it.</summary>
/// <param name="insert">Takes typed text.</param>
/// <param name="press">Takes a key. It leaves letters that are text unhandled.</param>
/// <remarks>
/// Three gaps are covered. A shortcut such as Ctrl+K E still delivers the text "e" after its command ran.
/// Keys that are read together, such as "あ", Backspace, Ctrl+A and "い", arrive one by one without a name, and then
/// again as one text with everything in it. Whatever follows a letter has to wait here until that text comes.
/// Windows delivers characters outside the BMP (𠮟, emoji) as two key events and no text at all. Other systems
/// send the same two key events but the text as well, so there the keys must be ignored.
/// </remarks>
sealed class TextGate(Visual field, Action<string> insert, Action<KeyEventArgs> press)
{
    /// <summary>A letter, a key that types nothing, or a command.</summary>
    readonly record struct Input(char Letter, TerminalKeyEvent? Key = null, Action? Run = null);

    static readonly TimeSpan LongestWait = TimeSpan.FromMilliseconds(50);

    static char? _shortcutText;
    /// <summary>What came since the last text. There is one keyboard, so all fields share it.</summary>
    static List<Input> _waiting = [];
    char _high;

    public bool JoinsSurrogateKeys { get; init; } = OperatingSystem.IsWindows();

    /// <summary>Drops the text that belongs to the key which just completed a shortcut.</summary>
    public static void DropTextOf(char? key) => _shortcutText = key;

    /// <summary>Runs a command now, or after the letters that were typed before it.</summary>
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
            // A command may have moved the focus, and what was typed after it belongs there.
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

    /// <summary>Takes every key of the field.</summary>
    public void OnKey(KeyEventArgs e)
    {
        _shortcutText = null;
        if (e is not { Key: TerminalKey.Unknown, Char: { } c }) { press(e); return; }
        if (char.IsControl(c))
        {
            var name = Named(c);
            if (_waiting.Count == 0 && name is null) { press(e); return; }
            var key = name is null ? e.RawEvent : new TerminalKeyEvent { Key = name.Value, Char = c };
            if (_waiting.Count > 0) Wait(new('\0', key)); else Press(key);
            e.Handled = true;
        }
        else if (JoinsSurrogateKeys && char.IsSurrogate(c))
        {
            if (char.IsHighSurrogate(c)) _high = c;
            else if (_high != 0) { insert(new string([_high, c])); _high = '\0'; }
            e.Handled = true;
        }
        else
        {
            press(e);
            // Lists have letters as shortcuts. What such a letter opened must not get it as text.
            if (e.Handled) DropTextOf(c);
            else if (e.Modifiers == TerminalModifiers.None) _waiting.Add(new(c));
        }
    }

    /// <summary>The names that these keys have when they arrive alone.</summary>
    static TerminalKey? Named(char c) => c switch
    {
        '\r' or '\n' => TerminalKey.Enter, '\t' => TerminalKey.Tab, '\b' or '\x7f' => TerminalKey.Backspace, _ => null,
    };

    public void OnText(TextInputEventArgs e)
    {
        e.Handled = true;
        var dropped = _shortcutText is { } key && e.Text.Length == 1 && char.ToLowerInvariant(e.Text[0]) == char.ToLowerInvariant(key);
        _shortcutText = null;
        // The text also has the keys of commands, which never came here.
        if (e.Text.Any(char.IsControl) || _waiting.Any(input => input.Key is not null || input.Run is not null)) { ProcessAll(withLetters: true); return; }
        _waiting = [];
        if (!dropped) insert(e.Text);
    }
}
