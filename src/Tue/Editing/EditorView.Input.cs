using Tue.App;
using Tue.Markdown;
using Tue.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Input;

namespace Tue.Editing;

sealed partial class EditorView
{
    enum Drag { None, Text, Words, Lines, Box, Removal, ScrollBar, BottomBar }
    Drag _drag;
    TextSpan _dragOrigin;
    Selections? _kept;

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

    protected override void OnKeyDown(KeyEventArgs e) => Gate.OnKey(e);

    void OnKey(KeyEventArgs e)
    {
        if (Popup?.Key?.Invoke(e) == true) { e.Handled = true; return; }
        var shift = e.Modifiers.HasFlag(TerminalModifiers.Shift);
        var word = e.Modifiers.HasFlag(TerminalModifiers.Ctrl) || e.Modifiers.HasFlag(TerminalModifiers.Alt);
        e.Handled = true;
        switch (e.Key)
        {
            case TerminalKey.Left: Move(s => word ? WordLeft(s.Caret) : shift || s.IsEmpty ? PreviousOnScreen(s.Caret) : s.Span.Start, shift); break;
            case TerminalKey.Right: Move(s => word ? WordRight(s.Caret) : shift || s.IsEmpty ? NextOnScreen(s.Caret) : s.Span.End, shift); break;
            case TerminalKey.Up: MoveByRows(-1, shift); break;
            case TerminalKey.Down: MoveByRows(1, shift); break;
            case TerminalKey.PageUp: Page(-1, shift); break;
            case TerminalKey.PageDown: Page(1, shift); break;
            case TerminalKey.Home: Move(s => word ? default : LineStart(s.Caret), shift); break;
            case TerminalKey.End when word: Select(_selections.Map(s => shift ? s with { Caret = Buffer.End } : Selection.At(Buffer.End))); break;
            case TerminalKey.End: Move(s => LineEnd(s.Caret), shift); break;
            case TerminalKey.Enter when GapOver(Caret.Line) is { } gap: Decorations.OpenGap(gap); break;
            case TerminalKey.Enter when Document.IsReadOnly: Decorations.Activate(Caret.Line); break;
            case TerminalKey.Enter:
                Edit((buffer, s) => (UsesMarkdownEditing() ? MarkdownEdits.TryEnter(buffer, s, Document.Indentation, Settings().AutoIndent, shift) : null)
                    ?? LineEdits.NewLine(buffer, s, Document.Indentation, Settings().AutoIndent));
                break;
            case TerminalKey.Backspace when word: DeleteWordLeft(); break;
            case TerminalKey.Backspace:
                Edit((buffer, s) => (UsesMarkdownEditing() ? MarkdownEdits.TryBackspace(buffer, s, TabSize) : null)
                    ?? LineEdits.Delete(buffer, s, DoomedBefore));
                break;
            case TerminalKey.Delete when word: DeleteWordRight(); break;
            case TerminalKey.Delete: DeleteTo(NextInText); break;
            case TerminalKey.Tab when shift:
                Edit((buffer, s) => (UsesMarkdownEditing() ? MarkdownEdits.TryIndent(buffer, s, Document.Indentation, outdent: true) : null)
                    ?? LineEdits.Outdent(buffer, s, Document.Indentation));
                break;
            case TerminalKey.Tab:
                Edit((buffer, s) => (UsesMarkdownEditing() ? MarkdownEdits.TryIndent(buffer, s, Document.Indentation, outdent: false) : null)
                    ?? (s.Any(sel => sel.Span.Start.Line != sel.Span.End.Line)
                        ? LineEdits.Indent(buffer, s, Document.Indentation)
                        : buffer.EditEach(s, sel => Selection.At(buffer.Replace(sel.Span, TabText(sel.Span.Start))), typing: true)));
                break;
            case TerminalKey.Escape when CallHint is not null: CallHint = null; CallHintClosed?.Invoke(); break;
            case TerminalKey.Escape when _mark is not null: _mark = null; break;
            case TerminalKey.Escape when _selections.Count > 1: Select(Selection, onGap: true); break;
            case TerminalKey.Escape when !Selection.IsEmpty: Move(s => s.Caret, false); break;
            default: e.Handled = false; break;
        }
    }

    string TabText(Position p)
    {
        var indent = Document.Indentation;
        return indent.UseTabs ? "\t" : new string(' ', indent.Size - CellText.CellAt(Buffer[p.Line], p.Column, TabSize) % indent.Size);
    }

    Position Backward(Position p)
    {
        var indent = Document.Indentation;
        var before = Buffer[p.Line].AsSpan(0, p.Column);
        return !indent.UseTabs && p.Column > 1 && !before.ContainsAnyExcept(' ') ? p with { Column = (p.Column - 1) / indent.Size * indent.Size } : PreviousInText(p);
    }

    void Page(int direction, bool extend)
    {
        _topRow = Math.Clamp(_topRow + direction * RowsOfPage, 0, MaxTop);
        MoveByRows(direction * RowsOfPage, extend);
    }

    int RowsOfPage => Math.Max(1, TextHeight - 1);

    Position PositionAt(int localX, int localY) => PositionIn(TopRow + localY, -1, CellUnder(localX), nearest: true);
    int CellUnder(int localX) => Math.Max(0, LeftCell + localX - GutterWidth);

    enum Part { None, Text, Gutter, Fold, Gap, ScrollBar, BottomBar }

    (Part Part, int At) Hit(int x, int y)
    {
        if (!Bounds.Contains(x, y) || Popup is not null && _popupBox.Contains(x, y)) return default;
        (x, y) = (x - Bounds.X, y - Bounds.Y);
        if (y >= TextHeight) return (x >= GutterWidth && x < GutterWidth + TextWidth ? Part.BottomBar : Part.None, 0);
        if (x == Bounds.Width - 1) return (Part.ScrollBar, 0);
        var row = TopRow + y;
        if (row < Rows.Count && RowMap.GapId(Rows[row]) is { } gap) return (Part.Gap, gap);
        if (x >= GutterWidth) return (Part.Text, 0);
        return x == Gutter.Fold && RowSource is null && row < Rows.Count && Rows[row] is >= 0 and var line && Rows.StartOf(row) == 0 && (Folds.IsCollapsed(line) || FoldSet.CanFold(Buffer.Lines, line)) ? (Part.Fold, line) : (Part.Gutter, 0);
    }

    public string? ShapeAt(int x, int y) => Hit(x, y).Part switch { Part.Text => "text", Part.Fold or Part.Gap => "pointer", _ => null };
    public string? DragShape => _drag switch { Drag.None => null, Drag.ScrollBar or Drag.BottomBar => "default", _ => "text" };

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        // The editor sees what is meant for its popup before the popup does.
        if (e.OriginalSource != this) return;
        // The UI library sends everything here until the left button is released, and a terminal can lose that report.
        if (!Bounds.Contains(e.UiX, e.UiY)) { (e.Handled, _drag) = (true, Drag.None); return; }
        var (part, target) = Hit(e.UiX, e.UiY);
        if (part is Part.None or Part.BottomBar)
        {
            e.Handled = true;
            if (part == Part.None || e.Button != TerminalMouseButton.Left || e.IsSecondReport()) return;
            _drag = Drag.BottomBar;
            DragBottomBar(e.LocalX);
            return;
        }
        if (e.Button == TerminalMouseButton.Right)
        {
            e.Handled = true;
            var place = PositionAt(e.LocalX, e.LocalY);
            if (_selections.IndexFrom(place) is var near && (near == _selections.Count || place < _selections[near].Span.Start)) Select(Selection.At(place), reveal: false);
            if (!e.IsSecondReport()) MenuWanted?.Invoke(this, e.UiX, e.UiY);
        }
        if (e.Button is not (TerminalMouseButton.Left or TerminalMouseButton.Middle)) return;
        e.Handled = true;
        var (shift, alt, middle) = (e.Modifiers.HasFlag(TerminalModifiers.Shift), e.Modifiers.HasFlag(TerminalModifiers.Alt), e.Button == TerminalMouseButton.Middle);
        if (e.IsSecondReport())
        {
            if (_drag is Drag.Text or Drag.Removal) StartDrag(Drag.Words, WordSpan(PositionAt(e.LocalX, e.LocalY)));
            return;
        }
        var row = _topRow + e.LocalY;
        if (middle || shift && alt)
        {
            _drag = Drag.Box;
            if (middle) StartBox(row, CellUnder(e.LocalX)); else DragBox(CurrentBox, row, CellUnder(e.LocalX));
            return;
        }
        if (part == Part.ScrollBar)
        {
            const int above = 3;
            if (ScrollBar.MarkAt(e.LocalY) is { } mark) { ScrollTo(mark - above, LeftCell); return; }
            _drag = Drag.ScrollBar;
            DragScrollBar(e.LocalY);
            return;
        }
        if (part == Part.Gap) { Decorations.OpenGap(target); return; }
        if (part == Part.Fold) { ToggleFold(target); return; }
        var at = PositionAt(e.LocalX, e.LocalY);
        _kept = alt ? _selections : null;
        if (part == Part.Gutter) StartDrag(Drag.Lines, LineSpan(at.Line));
        else if (alt && _selections.Count > 1 && _selections.IndexFrom(at) is var here && here < _selections.Count && _selections[here].Span.Start <= at)
        {
            _kept = _selections.Without(here);
            _drag = Drag.Removal;
            Select(_kept.Value, reveal: false);
        }
        else
        {
            StartDrag(Drag.Text, TextSpan.At(shift ? Selection.Anchor : at));
            SelectDragged(new(_dragOrigin.Start, at), reveal: !alt);
        }
    }

    public void OpenMenu()
    {
        if (TryGetCursorCell(out var x, out var y)) MenuWanted?.Invoke(this, x, y + 1); else MenuWanted?.Invoke(this, Bounds.X + GutterWidth, Bounds.Y);
    }

    void StartDrag(Drag kind, TextSpan origin)
    {
        (_drag, _dragOrigin) = (kind, origin);
        if (kind != Drag.Text) SelectDragged(new(origin.Start, origin.End));
    }

    void SelectDragged(Selection dragged, bool reveal = false) => Select(_kept is { } kept ? kept.With(dragged) : dragged, reveal, onGap: true);

    TextSpan LineSpan(int line) => new(new(line, 0), line + 1 < Buffer.LineCount ? new(line + 1, 0) : new(line, Buffer[line].Length));
    TextSpan WordSpan(Position p) => Words.Around(Buffer[p.Line], p.Column) is var (start, end) ? new(p with { Column = start }, p with { Column = end }) : default;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (e.OriginalSource == this) HoverAt(e.LocalX, e.LocalY);
        if (_drag is Drag.None or Drag.Removal) return;
        e.Handled = true;
        if (_drag == Drag.ScrollBar) { DragScrollBar(e.LocalY); return; }
        if (_drag == Drag.BottomBar) { DragBottomBar(e.LocalX); return; }
        if (e.LocalY < 0) ScrollTo(_topRow - 1, LeftCell);
        else if (e.LocalY >= TextHeight) ScrollTo(_topRow + 1, LeftCell);
        var y = Math.Clamp(e.LocalY, 0, Math.Max(0, TextHeight - 1));
        if (_drag == Drag.Box)
        {
            if (_run is Box box) DragBox(box, _topRow + y, CellUnder(e.LocalX));
            return;
        }
        var at = PositionAt(e.LocalX, y);
        var reached = _drag switch { Drag.Words => WordSpan(at), Drag.Lines => LineSpan(at.Line), _ => TextSpan.At(at) };
        SelectDragged(at < _dragOrigin.Start ? new(_dragOrigin.End, reached.Start) : new(_dragOrigin.Start, reached.End < _dragOrigin.End ? _dragOrigin.End : reached.End));
    }

    protected override void OnPointerReleased(PointerEventArgs e) => _drag = Drag.None;

    protected override void OnPointerWheel(PointerEventArgs e)
    {
        if (e.OriginalSource != this) return;
        var step = e.WheelDelta > 0 ? -1 : 1;
        // Windows Terminal and xterm.js keep the wheel to themselves while Shift is down, so Alt does the same.
        if ((e.Modifiers & (TerminalModifiers.Shift | TerminalModifiers.Alt)) != 0) ScrollTo(_topRow, LeftCell + 3 * step);
        else ScrollTo(_topRow + Settings().MouseScrollLines * step, LeftCell);
        e.Handled = true;
    }

    void DragScrollBar(int y) => ScrollTo(FirstWhenCentered(y, TextHeight, Rows.Count), LeftCell);
    void DragBottomBar(int x) => ScrollTo(_topRow, FirstWhenCentered(x - GutterWidth, TextWidth, TextWidth + MaxLeft));

    static int FirstWhenCentered(int place, int length, int total) => (int)Math.Round((double)Math.Clamp(place, 0, length) / Math.Max(1, length) * total - length / 2.0);
}
