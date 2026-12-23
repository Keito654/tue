using System.Text;
using CsTtt.Editing;
using CsTtt.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace CsTtt.App;

/// <summary>A one-line text field.</summary>
/// <remarks>The framework's TextBox measures half-width kana such as ﾊﾞ differently from terminals, which puts the IME one cell off.</remarks>
sealed class InputBox : Visual, ICursorProvider
{
    readonly TextGate _gate;
    readonly TextBuffer _buffer;
    readonly State<int> _version = new(0);
    Selection _selection;
    int _leftCell;
    bool _dragging;

    public InputBox(string placeholder = "", string text = "")
    {
        Placeholder = placeholder;
        _gate = new TextGate(this, typed => Replace(_selection.Span, typed, typing: true), () => DeleteTo(Left));
        _buffer = new TextBuffer(OneLine(text));
        _selection = Selection.At(_buffer.End);
        Focusable = true;
        HorizontalAlignment = Align.Stretch;
    }

    public string Placeholder { get; }
    public string Value => _buffer[0];

    /// <summary>Sees each key before the field does. Return true to use it up.</summary>
    public Func<KeyEventArgs, bool>? Intercept { get; set; }
    /// <summary>Raised after the user changed the text.</summary>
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
        var end = _buffer.Replace(span, OneLine(text), typing);
        Select(Selection.At(end));
        if (Value != before) Edited?.Invoke();
    }

    void Restore(Position? caret)
    {
        if (caret is not { } at) return;
        Select(Selection.At(at));
        Edited?.Invoke();
    }

    protected override void OnTextInput(TextInputEventArgs e) => _gate.OnText(e);

    protected override void OnPaste(PasteEventArgs e)
    {
        Replace(_selection.Span, e.Text.TrimEnd('\r', '\n'));
        e.Handled = true;
    }

    int Left => _selection.Caret.Column is > 0 and var caret ? CellText.Previous(Value, caret) : 0;

    /// <summary>Deletes the selection, or up to a column when there is none.</summary>
    void DeleteTo(int column) => Replace(_selection.IsEmpty ? TextSpan.Between(_selection.Caret, new(0, column)) : _selection.Span, "", typing: _selection.IsEmpty);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_gate.OnKey(e)) return;
        e.Handled = true;
        if (Intercept?.Invoke(e) == true) return;
        var shift = e.Modifiers.HasFlag(TerminalModifiers.Shift);
        var word = e.Modifiers.HasFlag(TerminalModifiers.Ctrl) || e.Modifiers.HasFlag(TerminalModifiers.Alt);
        var caret = _selection.Caret.Column;
        var left = word ? CellText.Snap(Value, Words.Previous(Value, caret), forward: false) : Left;
        var right = word ? Words.Next(Value, caret) : CellText.Next(Value, caret);
        void MoveTo(int column) => Select(shift ? _selection with { Caret = new(0, column) } : Selection.At(new(0, column)));
        switch (e.Key, e.Char)
        {
            case (TerminalKey.Left, _): MoveTo(_selection.IsEmpty || shift ? left : _selection.Span.Start.Column); break;
            case (TerminalKey.Right, _): MoveTo(_selection.IsEmpty || shift ? right : _selection.Span.End.Column); break;
            case (TerminalKey.Home, _): MoveTo(0); break;
            case (TerminalKey.End, _): MoveTo(Value.Length); break;
            case (TerminalKey.Backspace, _): DeleteTo(left); break;
            case (TerminalKey.Delete, _): DeleteTo(right); break;
            case (_, TerminalChar.CtrlA): SelectAll(); break;
            case (_, TerminalChar.CtrlC): if (!_selection.IsEmpty) Clipboard.Copy(App, _buffer.GetText(_selection.Span)); break;
            case (_, TerminalChar.CtrlX) when !_selection.IsEmpty: Clipboard.Copy(App, _buffer.GetText(_selection.Span)); DeleteTo(0); break;
            case (_, TerminalChar.CtrlV): Replace(_selection.Span, Clipboard.Text(App).TrimEnd('\n')); break;
            case (_, TerminalChar.CtrlZ): Restore(_buffer.Undo()); break;
            case (_, TerminalChar.CtrlY): Restore(_buffer.Redo()); break;
            default: e.Handled = false; break;
        }
    }

    // ---- Mouse ----

    Position At(int localX) => new(0, CellText.ColumnAt(Value, Math.Max(0, localX - 1 + _leftCell), 4, nearest: true));

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button != TerminalMouseButton.Left) return;
        e.Handled = true;
        if (e.ClickCount >= 3) SelectAll();
        else if (e.ClickCount == 2 && Words.Around(Value, At(e.LocalX).Column) is var (start, end)) Select(new(new(0, start), new(0, end)));
        else { _dragging = true; Select(Selection.At(At(e.LocalX))); }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_dragging) Select(_selection with { Caret = At(e.LocalX) });
    }

    protected override void OnPointerReleased(PointerEventArgs e) => _dragging = false;

    // ---- Drawing ----

    int CaretCell => CellText.CellAt(Value, _selection.Caret.Column, 4);

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(new Size(3, 1), new Size(20, 1), new Size(int.MaxValue, 1), 1, 0, 1, 0);

    /// <summary>Scrolls to the caret. The framework asks for the cursor before it draws, so both need this.</summary>
    void Reveal()
    {
        var room = Math.Max(1, Bounds.Width - 2);
        // The caret may sit after the last character, and a wide character needs two cells.
        _leftCell = Math.Clamp(_leftCell, Math.Max(0, CaretCell - room + 1), Math.Max(0, CaretCell - Math.Min(4, room / 2)));
        if (CellText.Width(Value, 4) < room) _leftCell = 0;
    }

    public bool TryGetCursorCell(out int x, out int y)
    {
        Reveal();
        (x, y) = (Bounds.X + 1 + CaretCell - _leftCell, Bounds.Y);
        return HasFocus && x >= Bounds.X && x < Bounds.Right;
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        Reveal();
        var style = Palette.Base.WithBackground(Palette.Border);
        for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y, new Rune(' '), style);
        if (Value.Length == 0) { buffer.Write(Bounds.X + 1, Bounds.Y, CellText.Fit(Placeholder, Math.Max(1, Bounds.Width - 2)), style.WithForeground(Palette.Muted)); return; }
        var selected = _selection.Span;
        var walker = new CellText.Walker(Value, 4);
        while (walker.MoveNext())
        {
            var x = Bounds.X + 1 + walker.Cell - _leftCell;
            if (x <= Bounds.X || x + walker.Width > Bounds.Right) continue;
            var inside = HasFocus && walker.Column >= selected.Start.Column && walker.Column < selected.End.Column;
            buffer.WriteText(x, Bounds.Y, CellText.Visible(walker.Element), inside ? style.WithBackground(Palette.Selection) : style);
        }
    }
}
