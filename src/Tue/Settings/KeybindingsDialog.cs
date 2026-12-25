using System.Text;
using Tue.App;
using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.Settings;

/// <summary>Every command with its keys. The user presses the new ones. What changes is saved at once.</summary>
sealed class KeybindingsDialog
{
    const int DialogWidth = 70, MostRows = 12;

    readonly Workbench _workbench;
    readonly InputBox _input;
    readonly RowList _list;
    readonly KeyRecorder _footer;
    readonly Dialog _dialog;
    IReadOnlyList<Command> _commands = [];

    KeybindingsDialog(Workbench workbench)
    {
        _workbench = workbench;
        _input = new InputBox("コマンドの名前、ID、キーで絞り込み") { HasPrompt = true, Intercept = Press };
        _list = new RowList
        {
            IsPopup = true, Count = () => _commands.Count, Placeholder = () => "見つかりませんでした",
            Draw = (buffer, row, area, style) => RowOf(_commands[row], row == _list!.Selected).Draw(buffer, area, style),
            Pressed = (_, _) => Stop(), DoubleClicked = (_, _) => Record(),
        };
        _footer = new KeyRecorder(workbench.Commands, Save, Stop,
            ("閉じる", () => _dialog!.Close()), ("変更", Record), ("リセット", () => Set(null)), ("解除", () => Set([])),
            ("JSON で編集", () => { _dialog!.Close(); workbench.Post(workbench.OpenKeybindings); }));
        _input.Edited += Search;
        _dialog = workbench.Show(new VStack(_input, new Divider(), _list, new Divider(), new KeyNote(NoteOf), _footer) { VerticalAlignment = Align.Stretch }, default, DialogWidth);
        Search();
        workbench.Focus(_input);
    }

    public static void Show(Workbench workbench) => _ = new KeybindingsDialog(workbench);

    Command? Selected => _list.Selected >= 0 && _list.Selected < _commands.Count ? _commands[_list.Selected] : null;

    void Search()
    {
        var words = _input.Value.Split([' ', '\u3000'], StringSplitOptions.RemoveEmptyEntries);
        _commands = [.. _workbench.Commands.All.Where(command => $"{command.Title} {command.Id} {string.Join(' ', command.Keys)}" is var text && words.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase)))];
        _dialog.Height = 7 + Math.Clamp(_commands.Count, 1, MostRows);
        _list.Select(0);
    }

    KeyEncoding Encoding => Stroke.EncodingOf(_dialog.App);

    ListRow RowOf(Command command, bool isSelected)
    {
        // The user knows better which keys arrive.
        var keys = string.Join("、", command.Keys.Where(keys => command.OwnKeys is not null || keys.IsSentBy(Encoding)).Select(keys => keys.Shown));
        if (command.OwnKeys is not null) keys = $"* {(keys.Length > 0 ? keys : "なし")}";
        return new((command.Title, Palette.Text)) { Right = [isSelected && _footer.IsRecording ? (_footer.Pressed?.Shown ?? "キーを押してください…", Palette.Text) : (keys, Palette.Muted)] };
    }

    /// <summary>What else to know about the selected command or the keys that were just pressed.</summary>
    (string Text, bool IsWarning) NoteOf()
    {
        if (Selected is not { } command) return ("", false);
        if (_footer.IsRecording && _footer.Problem is { } problem) return (problem, true);
        IEnumerable<Shortcut> shown = !_footer.IsRecording ? command.Keys : _footer.Pressed is { } pressed ? [pressed] : [];
        foreach (var keys in shown)
            if (RivalsOf(keys) is [var first, ..] rivals) return ($"{keys.Shown} は「{first.Title}」{(rivals.Length > 1 ? $"など {rivals.Length} 件" : "")}も使っています", true);
        var lost = command.Keys.Where(keys => !keys.First.Cmd && !keys.IsSentBy(Encoding)).Select(keys => keys.Shown).ToArray();
        return (_footer.IsRecording || lost.Length == 0 ? command.Id : $"{command.Id}  この端末からは届かないキー: {string.Join("、", lost)}", false);
    }

    Command[] RivalsOf(Shortcut keys) => [.. _workbench.Commands.RivalsOf(Selected!.Id, keys)];

    bool Press(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case TerminalKey.Enter: Record(); break;
            case TerminalKey.Delete: Set([]); break;
            case TerminalKey.Tab: _footer.Enter(e.Modifiers.HasFlag(TerminalModifiers.Shift)); break;
            default: return _list.Move(e.Key);
        }
        return true;
    }

    void Record()
    {
        if (Selected is null) return;
        _footer.Record(keys => RivalsOf(keys).Length > 0);
        _list.Redraw();
    }

    void Save(Shortcut keys)
    {
        Set([keys]);
        Stop();
    }

    void Set(IReadOnlyList<Shortcut>? keys)
    {
        if (Selected is { } command) _workbench.SetKeys(command.Id, keys);
        _list.Redraw();
    }

    void Stop()
    {
        _footer.Stop();
        _workbench.Focus(_input);
        _list.Redraw();
    }
}

sealed class KeyNote : Visual
{
    readonly Func<(string Text, bool IsWarning)> _text;

    public KeyNote(Func<(string, bool)> text) => (_text, HorizontalAlignment) = (text, Align.Stretch);

    protected override SizeHints MeasureCore(in LayoutConstraints constraints) => SizeHints.Flex(new Size(0, 1), new Size(0, 1), new Size(int.MaxValue, 1), 1, 0, 1, 0);

    protected override void RenderOverride(CellBuffer buffer)
    {
        var (text, isWarning) = _text();
        buffer.Write(Bounds.X + 1, Bounds.Y, CellText.Fit(text, Bounds.Width - 2), Palette.PopupBase.WithForeground(isWarning ? Palette.Warning : Palette.Muted));
    }
}

/// <summary>The buttons below the commands. While the user presses new keys it has the focus and takes every key.</summary>
sealed class KeyRecorder : Visual
{
    readonly CommandTable _commands;
    readonly Action<Shortcut> _done;
    readonly Action _left;
    readonly (string Label, Action Run)[] _buttons;
    readonly State<int> _version = new(0);
    Func<Shortcut, bool> _asks = _ => false;
    int _selected;

    /// <param name="left">The focus goes back to the field.</param>
    public KeyRecorder(CommandTable commands, Action<Shortcut> done, Action left, params (string Label, Action Run)[] buttons)
    {
        (_commands, _done, _left, _buttons) = (commands, done, left, buttons);
        Focusable = true;
        HorizontalAlignment = Align.Stretch;
    }

    public bool IsRecording { get; private set; }
    public Shortcut? Pressed { get; private set; }
    public string? Problem { get; private set; }

    /// <param name="asks">Whether two keys need Enter too, because the user should see what they mean already.</param>
    public void Record(Func<Shortcut, bool> asks)
    {
        (IsRecording, Pressed, Problem, _asks) = (true, null, null, asks);
        App!.Focus(this);
        _version.Value++;
    }

    public void Stop()
    {
        (IsRecording, Pressed, Problem) = (false, null, null);
        _version.Value++;
    }

    public void Enter(bool atEnd)
    {
        _selected = atEnd ? _buttons.Length - 1 : 0;
        App!.Focus(this);
        _version.Value++;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        // The character must not end up in the field, which has the focus again when it arrives.
        if (e.Char is { } c && !char.IsControl(c)) TextGate.DropTextOf(c);
        if (_commands.StrokeOf(e.RawEvent) is not { } stroke) return;
        if (IsRecording) Take(stroke);
        else Choose(stroke.ToString());
        _version.Value++;
    }

    void Take(Stroke stroke)
    {
        if (stroke == new Stroke("escape")) { _left(); return; }
        if (stroke == new Stroke("enter")) { if (Pressed is { } pressed) _done(pressed); else _left(); return; }
        if (Pressed is { Second: null } first)
        {
            Pressed = first with { Second = stroke };
            if (!_asks(Pressed.Value)) _done(Pressed.Value);
            return;
        }
        // Without this the user could never type the character again.
        var types = (stroke.Key.Length == 1 || stroke.Key == "space") && !stroke.Ctrl && !stroke.Alt && !stroke.Cmd;
        Pressed = types ? null : new Shortcut(stroke);
        Problem = types ? "文字のキーは、Ctrl か Alt と一緒に押してください" : null;
    }

    void Choose(string key)
    {
        switch (key)
        {
            case "tab" or "right" when _selected < _buttons.Length - 1: _selected++; break;
            case "shift+tab" or "left" when _selected > 0: _selected--; break;
            case "tab" or "shift+tab" or "escape" or "up" or "down": _left(); break;
            case "enter" or "space": _buttons[_selected].Run(); break;
        }
    }

    IEnumerable<(int Index, string Text, int Start, int End)> Buttons
    {
        get
        {
            var widths = _buttons.Select(button => CellText.Width(button.Label, 4) + 2).ToArray();
            yield return (0, $" {_buttons[0].Label} ", Bounds.X, Bounds.X + widths[0]);
            var x = Math.Max(Bounds.X + widths[0], Bounds.Right - widths[1..].Sum());
            for (var i = 1; i < widths.Length; x += widths[i++]) yield return (i, $" {_buttons[i].Label} ", x, x + widths[i]);
        }
    }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints) => SizeHints.Flex(new Size(0, 1), new Size(0, 1), new Size(int.MaxValue, 1), 1, 0, 1, 0);

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        for (var x = Bounds.X; x < Bounds.Right; x++) buffer.SetCell(x, Bounds.Y, new Rune(' '), Palette.PopupBase);
        if (IsRecording) buffer.Write(Bounds.X + 1, Bounds.Y, CellText.Fit(Pressed is null ? "新しいキーを押してください。Esc で取り消し" : Pressed.Value.Second is null ? "Enter で決定。続けてもう1つ押すと2つのキー。Esc で取り消し" : "Enter で決定。Esc で取り消し", Bounds.Width - 2), Palette.PopupDim);
        else foreach (var (i, text, start, _) in Buttons) buffer.Write(start, Bounds.Y, CellText.Fit(text, Bounds.Right - start), i == _selected && HasFocus ? Palette.ButtonFocused : Palette.Button);
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button != TerminalMouseButton.Left) return;
        e.Handled = true;
        if (e.IsSecondReport() || IsRecording) return;
        foreach (var (i, _, start, end) in Buttons.ToArray())
        {
            if (e.UiX < start || e.UiX >= end) continue;
            _left();
            _buttons[i].Run();
        }
    }
}
