using System.Text;
using Tue.Editing;
using Tue.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.App;

/// <remarks>The framework's TextBox measures half-width kana such as ﾊﾞ differently from terminals, which puts the IME one cell off.</remarks>
sealed class InputBox : Visual, ICursorProvider, IHasScope, ITakesText
{
    readonly TextBuffer _buffer;
    readonly State<int> _version = new(0);
    Selection _selection;
    int _leftCell;
    bool _dragging;

    public InputBox(string placeholder = "", string text = "")
    {
        Placeholder = placeholder;
        Gate = new TextGate(this, typed => Replace(_selection.Span, typed, typing: true), OnKey);
        _buffer = new TextBuffer(OneLine(text));
        _selection = Selection.At(_buffer.End);
        Focusable = true;
        HorizontalAlignment = Align.Stretch;
    }

    public TextGate Gate { get; }
    public Scope Scope { get; init; } = Scope.App;
    public string Placeholder { get; set { field = value; _version.Value++; } }
    public string Value => _buffer[0];

    /// <summary>Whether the field starts with "❯", as fields in panels and dialogs do.</summary>
    public bool HasPrompt { get; init; }
    /// <summary>Buttons at the end of the field.</summary>
    public FieldAction[] Actions { get; init; } = [];

    public Func<KeyEventArgs, bool>? Intercept { get; set; }
    public event Action? Edited;

    public void SetText(string text)
    {
        if (text == Value) return;
        _buffer.Replace(new TextSpan(default, _buffer.End), OneLine(text));
        Select(Selection.At(_buffer.End));
    }

    public void SelectAll() => Select(new(default, _buffer.End));

    static string OneLine(string text) => text.ReplaceLineEndings(" ");

    void Select(Selection selection)
    {
        int Whole(Position p) => CellText.Snap(Value, p.Column, forward: true);
        _selection = new(new(0, Whole(selection.Anchor)), new(0, Whole(selection.Caret)));
        _version.Value++;
    }

    void Replace(TextSpan span, string text, bool typing = false)
    {
        var before = Value;
        Select(_buffer.Edit(_selection, () => Selection.At(_buffer.Replace(span, OneLine(text))), typing).Main);
        if (Value != before) Edited?.Invoke();
    }

    void Restore(Selections? selections)
    {
        if (selections is not { Main: var selection }) return;
        Select(selection);
        Edited?.Invoke();
    }

    protected override void OnTextInput(TextInputEventArgs e) => Gate.OnText(e);

    protected override void OnPaste(PasteEventArgs e)
    {
        Replace(_selection.Span, e.Text.TrimEnd('\r', '\n'));
        e.Handled = true;
    }

    void DeleteTo(int column) => Replace(_selection.IsEmpty ? TextSpan.Between(_selection.Caret, new(0, column)) : _selection.Span, "", typing: _selection.IsEmpty);

    protected override void OnKeyDown(KeyEventArgs e) => Gate.OnKey(e);

    void OnKey(KeyEventArgs e)
    {
        e.Handled = true;
        if (Intercept?.Invoke(e) == true) return;
        var shift = e.Modifiers.HasFlag(TerminalModifiers.Shift);
        var ctrl = e.Modifiers.HasFlag(TerminalModifiers.Ctrl);
        var word = ctrl || e.Modifiers.HasFlag(TerminalModifiers.Alt);
        var caret = _selection.Caret.Column;
        var left = word ? CellText.Snap(Value, Words.Previous(Value, caret), forward: false) : caret > 0 ? CellText.Previous(Value, caret) : 0;
        var right = word ? CellText.Snap(Value, Words.Next(Value, caret), forward: true) : CellText.Next(Value, caret);
        void MoveTo(int column) => Select(shift ? _selection with { Caret = new(0, column) } : Selection.At(new(0, column)));
        // The Command key does what Ctrl does.
        switch (e.Key, e.Modifiers == TerminalModifiers.Meta && e.Char is { } c ? (char)(c & 0x1f) : e.Char)
        {
            case (TerminalKey.Left, _): MoveTo(_selection.IsEmpty || shift ? left : _selection.Span.Start.Column); break;
            case (TerminalKey.Right, _): MoveTo(_selection.IsEmpty || shift ? right : _selection.Span.End.Column); break;
            case (TerminalKey.Home, _): MoveTo(0); break;
            case (TerminalKey.End, _): MoveTo(Value.Length); break;
            case (TerminalKey.Backspace, _): DeleteTo(e.Modifiers == TerminalModifiers.Meta ? 0 : left); break;
            case (TerminalKey.Delete, _): DeleteTo(right); break;
            case (_, TerminalChar.CtrlA): SelectAll(); break;
            case (_, TerminalChar.CtrlE) when ctrl && CommandRoot.IsMac(this): MoveTo(Value.Length); break;
            case (_, TerminalChar.CtrlU) when ctrl && CommandRoot.IsMac(this): DeleteTo(0); break;
            case (_, TerminalChar.CtrlC): if (!_selection.IsEmpty) Clipboard.Copy(App, _buffer.GetText(_selection.Span)); break;
            case (_, TerminalChar.CtrlX) when !_selection.IsEmpty: Clipboard.Copy(App, _buffer.GetText(_selection.Span)); DeleteTo(0); break;
            case (_, TerminalChar.CtrlV): Replace(_selection.Span, Clipboard.Text(App).TrimEnd('\n')); break;
            case (_, TerminalChar.CtrlZ): Restore(_buffer.Undo()); break;
            case (_, TerminalChar.CtrlY): Restore(_buffer.Redo()); break;
            default: e.Handled = false; break;
        }
    }

    Position At(int localX) => new(0, CellText.ColumnAt(Value, Math.Max(0, localX - Start + _leftCell), 4, nearest: true));

    int Start => HasPrompt ? 3 : 1;
    /// <summary>The cells for text, with one after it for the cursor.</summary>
    int Room => Math.Max(1, Bounds.Width - Start - 1 - ActionCells.Sum(action => action.Width + 1));
    IEnumerable<(FieldAction Action, int Width)> ActionCells => ShownActions.Select(action => (action, CellText.Width(action.Text(), 4)));
    /// <summary>In a narrow field the text needs the room.</summary>
    FieldAction[] ShownActions => Bounds.Width - Start - 1 - Actions.Sum(action => CellText.Width(action.Text(), 4) + 1) < 4 ? [] : Actions;

    FieldAction? ActionAt(int localX)
    {
        var x = Bounds.Width - 1;
        foreach (var (action, width) in ActionCells.Reverse())
        {
            if (localX < x && localX >= x - width) return action;
            x -= width + 1;
        }
        return null;
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button != TerminalMouseButton.Left) return;
        e.Handled = true;
        if (ActionAt(e.LocalX) is { } action) { if (!e.IsSecondReport()) action.Click(); return; }
        if (e.IsSecondReport() && Words.Around(Value, At(e.LocalX).Column) is var (start, end)) Select(new(new(0, start), new(0, end)));
        else { _dragging = true; Select(Selection.At(At(e.LocalX))); }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_dragging) Select(_selection with { Caret = At(e.LocalX) });
    }

    protected override void OnPointerReleased(PointerEventArgs e) => _dragging = false;

    int CaretCell => CellText.CellAt(Value, _selection.Caret.Column, 4);

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(new Size(3, 1), new Size(20, 1), new Size(int.MaxValue, 1), 1, 0, 1, 0);

    /// <summary>Scrolls to the caret. The framework asks for the cursor before it draws, so both need this.</summary>
    void Reveal()
    {
        var room = Room;
        _leftCell = Math.Clamp(_leftCell, Math.Max(0, CaretCell - room + 1), Math.Max(0, CaretCell - Math.Min(4, room / 2)));
        if (CellText.Width(Value, 4) < room) _leftCell = 0;
    }

    public bool TryGetCursorCell(out int x, out int y)
    {
        Reveal();
        (x, y) = (Bounds.X + Start + CaretCell - _leftCell, Bounds.Y);
        return HasFocus && x >= Bounds.X && x < Bounds.Right;
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        Reveal();
        var style = Palette.Input;
        for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y, new Rune(' '), style);
        if (HasPrompt) buffer.Write(Bounds.X + 1, Bounds.Y, "❯", style.WithForeground(HasFocus ? Palette.BorderActive : Palette.Border));
        var end = Bounds.Right - 1;
        foreach (var (action, width) in ActionCells.Reverse())
        {
            end -= width;
            if (end > Bounds.X + Start) buffer.Write(end, Bounds.Y, action.Text(), action.IsOn?.Invoke() == true ? style : Palette.InputAction);
            end--;
        }
        var start = Bounds.X + Start;
        var room = Room;
        if (Value.Length == 0) { buffer.Write(start, Bounds.Y, CellText.Fit(Placeholder, room), Palette.InputPlaceholder); return; }
        var selected = _selection.Span;
        var walker = new CellText.Walker(Value, 4);
        while (walker.MoveNext())
        {
            var x = start + walker.Cell - _leftCell;
            if (x < start || x + walker.Width > start + room) continue;
            var inside = HasFocus && walker.Column >= selected.Start.Column && walker.Column < selected.End.Column;
            buffer.WriteText(x, Bounds.Y, CellText.Visible(walker.Element), inside ? Palette.Select(style) : style);
        }
    }
}

/// <summary>A button in a field. One that is on has the color of the text.</summary>
sealed record FieldAction(Func<string> Text, Action Click, Func<bool>? IsOn = null);
