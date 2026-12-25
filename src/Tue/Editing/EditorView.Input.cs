using Tue.App;
using Tue.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Input;

namespace Tue.Editing;

sealed partial class EditorView
{
    enum Drag { None, Text, Words, Lines, ScrollBar }
    Drag _drag;
    TextSpan _dragOrigin;

    protected override void OnTextInput(TextInputEventArgs e) => Gate.OnText(e);

    void Type(string text)
    {
        if (Document.IsReadOnly && text == " ") Decorations.Activate(Caret.Line);
        else { Insert(text); Typed?.Invoke(this, text); }
    }

    protected override void OnPaste(PasteEventArgs e)
    {
        Paste(e.Text);
        e.Handled = true;
    }

    public void Paste(string text) => Edit((buffer, s) =>
    {
        var end = s.Caret;
        buffer.Edit(s.Caret, () => end = buffer.Replace(s.Span, text));
        return Selection.At(end);
    });

    protected override void OnKeyDown(KeyEventArgs e) => Gate.OnKey(e);

    void OnKey(KeyEventArgs e)
    {
        if (Popup?.Key?.Invoke(e) == true) { e.Handled = true; return; }
        var shift = e.Modifiers.HasFlag(TerminalModifiers.Shift);
        var word = e.Modifiers.HasFlag(TerminalModifiers.Ctrl) || e.Modifiers.HasFlag(TerminalModifiers.Alt);
        e.Handled = true;
        switch (e.Key)
        {
            case TerminalKey.Left when !shift && !word && !_selection.IsEmpty: MoveTo(_selection.Span.Start, false); break;
            case TerminalKey.Right when !shift && !word && !_selection.IsEmpty: MoveTo(_selection.Span.End, false); break;
            case TerminalKey.Left: MoveTo(word ? WordLeft(Caret) : PreviousOnScreen(Caret), shift); break;
            case TerminalKey.Right: MoveTo(word ? WordRight(Caret) : NextOnScreen(Caret), shift); break;
            case TerminalKey.Up when word: ScrollTo(_topRow - 1, _leftCell); break;
            case TerminalKey.Down when word: ScrollTo(_topRow + 1, _leftCell); break;
            case TerminalKey.Up: MoveTo(ByRows(Caret, -1), shift, keepDesiredCell: true); break;
            case TerminalKey.Down: MoveTo(ByRows(Caret, 1), shift, keepDesiredCell: true); break;
            case TerminalKey.PageUp: Page(-1, shift); break;
            case TerminalKey.PageDown: Page(1, shift); break;
            case TerminalKey.Home: MoveTo(word ? default : LineStart(Caret), shift); break;
            case TerminalKey.End when word: Select(shift ? _selection with { Caret = Buffer.End } : Selection.At(Buffer.End)); break;
            case TerminalKey.End: MoveTo(Caret with { Column = Buffer[Caret.Line].Length }, shift); break;
            case TerminalKey.Enter when GapOver(Caret.Line) is { } gap: Decorations.OpenGap(gap); break;
            case TerminalKey.Enter when Document.IsReadOnly: Decorations.Activate(Caret.Line); break;
            case TerminalKey.Enter: Edit((buffer, s) => LineEdits.NewLine(buffer, s, Document.Indentation, Settings().AutoIndent)); break;
            case TerminalKey.Backspace when word: DeleteWordLeft(); break;
            case TerminalKey.Backspace: DeleteTo(Backward); break;
            case TerminalKey.Delete when word: DeleteWordRight(); break;
            case TerminalKey.Delete: DeleteTo(NextInText); break;
            case TerminalKey.Tab when shift: Edit((buffer, s) => LineEdits.Outdent(buffer, s, Document.Indentation)); break;
            case TerminalKey.Tab when _selection.Span is var span && span.Start.Line != span.End.Line: Edit((buffer, s) => LineEdits.Indent(buffer, s, Document.Indentation)); break;
            case TerminalKey.Tab: Insert(TabText()); break;
            case TerminalKey.Escape when !_selection.IsEmpty: MoveTo(Caret, false); break;
            default: e.Handled = false; break;
        }
    }

    string TabText()
    {
        var indent = Document.Indentation;
        return indent.UseTabs ? "\t" : new string(' ', indent.Size - CellText.CellAt(Buffer[_selection.Span.Start.Line], _selection.Span.Start.Column, TabSize) % indent.Size);
    }

    Position Backward(Position p)
    {
        var indent = Document.Indentation;
        var before = Buffer[p.Line].AsSpan(0, p.Column);
        return !indent.UseTabs && p.Column > 1 && !before.ContainsAnyExcept(' ') ? p with { Column = (p.Column - 1) / indent.Size * indent.Size } : PreviousInText(p);
    }

    void Page(int direction, bool extend)
    {
        var rows = Math.Max(1, TextHeight - 1);
        var caret = ByRows(Caret, direction * rows);
        _topRow = Math.Clamp(_topRow + direction * rows, 0, MaxTop);
        MoveTo(caret, extend, keepDesiredCell: true);
    }

    Position PositionAt(int localX, int localY) => PositionIn(TopRow + localY, -1, Math.Max(0, _leftCell + localX - GutterWidth), nearest: true);

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        // The editor sees what is meant for its popup before the popup does.
        if (e.OriginalSource != this) return;
        if (Popup is not null && _popupBox.Contains(e.UiX, e.UiY)) { e.Handled = true; return; }
        if (e.Button == TerminalMouseButton.Right)
        {
            e.Handled = true;
            if (PositionAt(e.LocalX, e.LocalY) is var place && (_selection.IsEmpty || place < _selection.Span.Start || place > _selection.Span.End)) Select(Selection.At(place), reveal: false);
            if (!e.IsSecondReport()) MenuWanted?.Invoke(this, e.UiX, e.UiY);
        }
        if (e.Button != TerminalMouseButton.Left) return;
        e.Handled = true;
        if (e.IsSecondReport())
        {
            if (_drag == Drag.Text) StartDrag(Drag.Words, WordSpan(PositionAt(e.LocalX, e.LocalY)));
            return;
        }
        var row = _topRow + e.LocalY;
        if (e.LocalX == Bounds.Width - 1)
        {
            const int above = 3;
            if (ScrollBar.MarkAt(e.LocalY) is { } mark) { ScrollTo(mark - above, _leftCell); return; }
            _drag = Drag.ScrollBar;
            DragScrollBar(e.LocalY);
            return;
        }
        if (row < Rows.Count && RowMap.GapId(Rows[row]) is { } gap) { Decorations.OpenGap(gap); return; }
        if (e.LocalX < GutterWidth && row < Rows.Count && Rows[row] is >= 0 and var line && Rows.StartOf(row) == 0)
        {
            var gutter = Gutter;
            if (e.LocalX == gutter.Fold && RowSource is null && (Folds.IsCollapsed(line) || FoldSet.CanFold(Buffer.Lines, line))) { ToggleFold(line); return; }
            if (e.LocalX == gutter.Mark && Decorations.ClickMark(line)) return;
        }
        var at = PositionAt(e.LocalX, e.LocalY);
        if (e.LocalX < GutterWidth) StartDrag(Drag.Lines, LineSpan(at.Line));
        else
        {
            StartDrag(Drag.Text, TextSpan.At(e.Modifiers.HasFlag(TerminalModifiers.Shift) ? _selection.Anchor : at));
            Select(new(_dragOrigin.Start, at), onGap: true);
        }
    }

    public void OpenMenu()
    {
        if (TryGetCursorCell(out var x, out var y)) MenuWanted?.Invoke(this, x, y + 1); else MenuWanted?.Invoke(this, Bounds.X + GutterWidth, Bounds.Y);
    }

    void StartDrag(Drag kind, TextSpan origin)
    {
        (_drag, _dragOrigin) = (kind, origin);
        if (kind != Drag.Text) Select(new(origin.Start, origin.End), reveal: false);
    }

    TextSpan LineSpan(int line) => new(new(line, 0), line + 1 < Buffer.LineCount ? new(line + 1, 0) : new(line, Buffer[line].Length));
    TextSpan WordSpan(Position p) => Words.Around(Buffer[p.Line], p.Column) is var (start, end) ? new(p with { Column = start }, p with { Column = end }) : default;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (e.OriginalSource == this) HoverAt(e.LocalX, e.LocalY);
        if (_drag == Drag.None) return;
        e.Handled = true;
        if (_drag == Drag.ScrollBar) { DragScrollBar(e.LocalY); return; }
        if (e.LocalY < 0) ScrollTo(_topRow - 1, _leftCell);
        else if (e.LocalY >= TextHeight) ScrollTo(_topRow + 1, _leftCell);
        var at = PositionAt(e.LocalX, Math.Clamp(e.LocalY, 0, Math.Max(0, TextHeight - 1)));
        var reached = _drag switch { Drag.Words => WordSpan(at), Drag.Lines => LineSpan(at.Line), _ => TextSpan.At(at) };
        Select(at < _dragOrigin.Start ? new(_dragOrigin.End, reached.Start) : new(_dragOrigin.Start, reached.End < _dragOrigin.End ? _dragOrigin.End : reached.End), reveal: false);
    }

    protected override void OnPointerReleased(PointerEventArgs e) => _drag = Drag.None;

    protected override void OnPointerWheel(PointerEventArgs e)
    {
        if (e.OriginalSource != this) return;
        var step = e.WheelDelta > 0 ? -1 : 1;
        // Windows Terminal and xterm.js keep the wheel to themselves while Shift is down, so Alt does the same.
        if ((e.Modifiers & (TerminalModifiers.Shift | TerminalModifiers.Alt)) != 0) ScrollTo(_topRow, _leftCell + 3 * step);
        else ScrollTo(_topRow + Settings().MouseScrollLines * step, _leftCell);
        e.Handled = true;
    }

    void DragScrollBar(int y) => ScrollTo((int)Math.Round((double)Math.Clamp(y, 0, TextHeight) / Math.Max(1, TextHeight) * Rows.Count - TextHeight / 2.0), _leftCell);
}
