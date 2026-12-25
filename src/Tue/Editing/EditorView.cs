using Tue.App;
using Tue.Settings;
using Tue.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;

namespace Tue.Editing;

class EditorDecorations
{
    public virtual ReadOnlySpan<StyledSpan> Styles(Document document, int line) => document.Highlighter.SpansOf(line);
    public virtual Color? LineBackground(int line) => null;
    public virtual IReadOnlyList<(int Start, int End, Tone Color)> Emphasis(int line) => [];
    public virtual (string Glyph, Color Color)? Mark(Document document, int line)
        => line >= document.Marks.Count ? null : document.Marks[line] switch
        {
            LineMark.Added => ("▎", Palette.AddedMark),
            LineMark.Modified => ("▎", Palette.ModifiedMark),
            LineMark.RemovedAbove => ("▔", Palette.RemovedMark),
            _ => null,
        };
    public virtual IEnumerable<(int Row, Color Color)> ScrollMarks(Document document, RowMap rows)
        => document.MarkedLines.Count == 0 ? [] : ScrollMarkedLines(document, rows);

    IEnumerable<(int Row, Color Color)> ScrollMarkedLines(Document document, RowMap rows)
    {
        var lineCount = document.Buffer.LineCount;
        foreach (var (line, _) in document.MarkedLines)
        {
            if (line >= lineCount) break;
            if (Mark(document, line) is { } mark) yield return (rows.RowOf(line), mark.Color);
        }
    }
    public virtual string GapText(int id) => "";
    public virtual void OpenGap(int id) { }
    public virtual bool ClickMark(int line) => false;
    public virtual (Document Document, EditorDecorations Look)? Removed => null;
    public virtual void Activate(int line) { }
    public virtual EditorView? UndoTarget => null;
}

sealed partial class EditorView : Visual, ICursorProvider, IHasScope, ITakesText, IHasMenu
{
    readonly State<int> _version = new(0);
    RowMap? _rows;
    (Position At, int Row)? _anchor;
    (RowMap Rows, int FirstChanged, int OldEnd, int NewEnd)? _reusableWrap;
    int _wrapWidth;
    int _wrapTabSize;
    Selection _selection;
    int _desiredCell = -1;
    int _topRow;
    int _leftCell;
    bool _revealAfterLayout = true;
    bool _editing;

    public EditorView(Document document, Func<EditorSettings> settings)
    {
        (Document, Settings) = (document, settings);
        Gate = new TextGate(this, Type, OnKey);
        Focusable = true;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        document.Buffer.Changed += OnBufferChanged;
        document.Changed += Redraw;
    }

    public Document Document { get; }
    public TextGate Gate { get; }
    public Scope Scope => Scope.Editor;
    public Func<EditorSettings> Settings { get; }
    public EditorDecorations Decorations { get; set; } = new();
    public FoldSet Folds { get; } = new();
    TextBuffer Buffer => Document.Buffer;
    int TabSize => Math.Max(1, Document.Indentation.Size);

    public Func<RowMap>? RowSource { get; set; }

    public event Action<EditorView>? Moved;
    /// <summary>Raised when the view comes on the screen or may have another size.</summary>
    public event Action? Placed;
    public event Action<EditorView, string>? Typed;
    /// <summary>With the screen cell to open the menu at.</summary>
    public event Action<EditorView, int, int>? MenuWanted;

    public Selection Selection => _selection;
    public Position Caret => _selection.Caret;
    public int TopRow { get { _ = Rows; return _topRow; } }
    public int LeftCell => _leftCell;
    public RowMap Rows
    {
        get
        {
            var width = WrapWidth;
            var tabSize = TabSize;
            if (width != _wrapWidth || width > 0 && tabSize != _wrapTabSize)
            {
                OutdateRows();
                (_wrapWidth, _wrapTabSize, _reusableWrap, _desiredCell) = (width, tabSize, null, -1);
                if (width > 0) _leftCell = 0;
            }
            if (_rows is not null) return _rows;
            if (RowSource is not null)
            {
                _reusableWrap = null;
                _rows = RowSource();
            }
            else if (_wrapWidth > 0)
            {
                var reuse = _reusableWrap;
                _reusableWrap = null;
                _rows = RowMap.Folded(Folds, Buffer.LineCount, (line, rows, starts) =>
                {
                    if (reuse is var (oldRows, first, oldEnd, newEnd))
                    {
                        if (line < first && oldRows.TryCopyBreaks(line, line, rows, starts)) return;
                        if (line > newEnd && oldRows.TryCopyBreaks(line - (newEnd - oldEnd), line, rows, starts)) return;
                    }
                    TextWrap.AppendBreaks(Buffer[line], _wrapWidth, _wrapTabSize, line, rows, starts);
                });
            }
            else
            {
                _reusableWrap = null;
                _rows = RowMap.Folded(Folds, Buffer.LineCount);
            }
            if (_anchor is var (at, row)) _topRow = Math.Clamp(_topRow + _rows.RowOf(at) - row, 0, Math.Max(0, _rows.Count - 1));
            _anchor = null;
            return _rows;
        }
    }

    void OutdateRows(int? keep = null, bool isEdit = false)
    {
        if (_rows is not { } rows) return;
        var caret = rows.RowOf(Caret);
        var at = keep is { } line ? new(line, 0)
            : caret >= _topRow && caret < _topRow + TextHeight ? Caret
            : new Position(rows.NearestLine(_topRow, 1), rows.StartOf(Math.Min(_topRow, rows.Count - 1)));
        // The caret moves to the end of a pasted text, and the view must not follow it there.
        if (isEdit) at = at with { Column = 0 };
        (_rows, _anchor) = (null, (at, rows.RowOf(at)));
    }

    public int CaretCell => CellOf(Caret);

    int CellOf(Position p)
    {
        var row = Rows.RowOf(p);
        // A place on a folded line, such as the caret after selecting everything, has a row that shows another line.
        var start = Rows[row] == p.Line ? Rows.StartOf(row) : 0;
        return CellText.CellAt(Buffer[p.Line].AsSpan(start), p.Column - start, TabSize);
    }

    /// <summary>The place at a cell of a row. Never the end of a row whose line goes on, because that place is drawn on the next row.</summary>
    Position PositionIn(int row, int direction, int cell, bool nearest = false)
    {
        row = Math.Clamp(row, 0, Rows.Count - 1);
        var (line, start, end) = (Rows.NearestLine(row, direction), Rows.StartOf(row), Rows.EndOf(row));
        var column = start + CellText.ColumnAt(Buffer[line].AsSpan(start..(end ?? Buffer[line].Length)), cell, TabSize, nearest);
        return new(line, column == end ? CellText.Previous(Buffer[line], column) : column);
    }

    public string? SelectedWord => !_selection.IsEmpty && _selection.Span is var span && span.Start.Line == span.End.Line ? Buffer.GetText(span) : null;

    public IReadOnlyList<TextSpan> Matches { get; private set; } = [];
    public int ActiveMatch { get; private set; } = -1;

    public void SetMatches(IReadOnlyList<TextSpan> matches, int active)
    {
        (Matches, ActiveMatch) = (matches, active);
        Redraw();
    }

    public void Detach()
    {
        Buffer.Changed -= OnBufferChanged;
        Document.Changed -= Redraw;
    }

    public void Redraw() => _version.Value++;

    public void RefreshRows(int? keep = null)
    {
        _reusableWrap = null;
        OutdateRows(keep);
        Redraw();
    }

    int? GapOver(int line) => RowMap.GapId(Rows[Rows.RowOf(line)]);

    void ShowLine(int line)
    {
        if (Folds.Reveal(line)) (_rows, _reusableWrap) = (null, null);
        if (GapOver(line) is { } gap) Decorations.OpenGap(gap);
    }

    public void Select(Selection selection, bool reveal = true, bool keepDesiredCell = false, bool onGap = false)
    {
        selection = new(Whole(selection.Anchor), Whole(selection.Caret));
        if (selection != _selection && !_editing) Buffer.SealTyping();
        _selection = selection;
        if (!keepDesiredCell) _desiredCell = -1;
        if (reveal)
        {
            if (!onGap) ShowLine(Caret.Line);
            Reveal();
        }
        Redraw();
        Moved?.Invoke(this);
    }

    public void GoTo(Position position, Position? selectTo = null)
    {
        Select(new(Buffer.Clamp(position), Buffer.Clamp(selectTo ?? position)), reveal: false);
        ShowLine(Caret.Line);
        var row = Rows.RowOf(Caret);
        if (TextHeight > 0 && (row < _topRow || row >= _topRow + TextHeight)) _topRow = Math.Clamp(row - TextHeight / 2, 0, MaxTop);
        _revealAfterLayout |= TextHeight == 0;
        Reveal();
        Moved?.Invoke(this);
    }

    /// <summary>Goes to a place counted in characters as the user sees them. 𠮟 and emoji take more than one <see cref="Position.Column"/>.</summary>
    public void GoToCharacter(int line, int character)
    {
        line = Math.Clamp(line, 0, Buffer.LineCount - 1);
        var column = 0;
        for (; character > 0 && column < Buffer[line].Length; character--) column = CellText.Next(Buffer[line], column);
        GoTo(new(line, column));
    }

    Position Whole(Position p) => Buffer.Clamp(p) is var inside ? inside with { Column = CellText.Snap(Buffer[inside.Line], inside.Column, forward: true) } : p;

    public void ScrollTo(int topRow, int leftCell)
    {
        topRow = Math.Clamp(topRow, 0, MaxTop);
        leftCell = _wrapWidth > 0 ? 0 : Math.Max(0, leftCell);
        if (topRow == _topRow && leftCell == _leftCell) return;
        (_topRow, _leftCell) = (topRow, leftCell);
        Redraw();
        Moved?.Invoke(this);
    }

    int MaxTop => Math.Max(0, Rows.Count - Math.Max(1, TextHeight));

    void Reveal()
    {
        if (TextHeight <= 0 || TextWidth <= 0) { _revealAfterLayout = true; return; }
        var row = Rows.RowOf(Caret);
        if (row < _topRow) _topRow = row;
        else if (row >= _topRow + TextHeight) _topRow = row - TextHeight + 1;
        _topRow = Math.Clamp(_topRow, 0, MaxTop);
        var cell = CaretCell;
        if (_wrapWidth > 0) _leftCell = 0;
        else if (cell < _leftCell) _leftCell = Math.Max(0, cell - Math.Min(8, TextWidth / 4));
        else if (cell > _leftCell + TextWidth - 2) _leftCell = cell - TextWidth + 2 + Math.Min(8, TextWidth / 4);
        Redraw();
    }

    void OnBufferChanged(TextChange change)
    {
        var foldsChanged = Folds.Apply(change);
        var keepRows = !foldsChanged && RowSource is null && _rows is not null && _wrapWidth > 0
            && _wrapWidth == WrapWidth && _wrapTabSize == TabSize
            && change.LineDelta == 0 && change.Old.Start.Line == change.Old.End.Line
            && _rows.HasSameBreaks(change.Old.Start.Line, TextWrap.Breaks(Buffer[change.Old.Start.Line], _wrapWidth, _wrapTabSize));
        if (!keepRows)
        {
            _reusableWrap = RowSource is null && _rows is not null && _wrapWidth > 0
                && _wrapWidth == WrapWidth && _wrapTabSize == TabSize
                ? (_rows, change.Old.Start.Line, change.Old.End.Line, change.NewEnd.Line)
                : null;
            OutdateRows(isEdit: true);
            if (_anchor is var (at, row)) _anchor = (change.Map(at), row);
        }
        _selection = new(Whole(change.Map(_selection.Anchor)), Whole(change.Map(_selection.Caret)));
        Matches = [];
        _popupAt = change.Map(_popupAt);
    }

    public void Edit(Func<TextBuffer, Selection, Selection> edit)
    {
        if (Document.IsReadOnly) return;
        ShowLine(Caret.Line);
        _editing = true;
        try { Select(edit(Buffer, _selection)); }
        finally { _editing = false; }
    }

    public void Insert(string text) => Edit((buffer, s) => LineEdits.Type(buffer, s, text, Document.Indentation, Settings().AutoDedent));

    void DeleteTo(Func<Position, Position> target) => Edit((buffer, s) =>
    {
        var span = s.IsEmpty ? TextSpan.Between(s.Caret, target(s.Caret)) : s.Span;
        return Selection.At(buffer.Replace(span, "", typing: s.IsEmpty));
    });

    public void DeleteWordLeft() => DeleteTo(p => p.Column > 0 ? WordLeft(p) : PreviousInText(p));
    public void DeleteWordRight() => DeleteTo(p => p.Column < Buffer[p.Line].Length ? WordRight(p) : NextInText(p));
    public void Undo()
    {
        if (Document.IsReadOnly) Decorations.UndoTarget?.Undo();
        else if (Buffer.Undo() is { } caret) Select(Selection.At(caret));
    }
    public void Redo()
    {
        if (Document.IsReadOnly) Decorations.UndoTarget?.Redo();
        else if (Buffer.Redo() is { } caret) Select(Selection.At(caret));
    }
    public void SelectAll() => Select(new(default, Buffer.End), reveal: false);

    public string TextToCopy => _selection.IsEmpty ? Buffer[Caret.Line] + "\n" : Buffer.GetText(_selection.Span);

    public void DeleteCopied()
    {
        if (_selection.IsEmpty) Edit(LineEdits.Delete);
        else Edit((buffer, s) => { buffer.Edit(s.Caret, () => buffer.Replace(s.Span, "")); return Selection.At(s.Span.Start); });
    }

    public void Comment(CommentChange change)
    {
        var syntax = CommentSyntax.Of(Document.Path);
        if (syntax.Line is { } token) Edit((buffer, s) => LineEdits.Comment(buffer, s, token, change));
        else if (syntax.Block is { } tokens) Edit((buffer, s) => BlockCommentEdits.CommentLines(buffer, s, tokens, change));
    }

    public void ToggleBlockComment()
    {
        if (CommentSyntax.Of(Document.Path).Block is { } tokens) Edit((buffer, s) => BlockCommentEdits.Toggle(buffer, s, tokens));
    }

    public void ToggleFold(int line)
    {
        if (RowSource is null && Folds.Toggle(Buffer.Lines, line) is not null) AfterFold();
    }

    public void FoldAll() { if (RowSource is null) { Folds.CollapseAll(Buffer.Lines); AfterFold(); } }
    public void UnfoldAll() { Folds.ExpandAll(); AfterFold(); }

    void AfterFold()
    {
        (_rows, _reusableWrap) = (null, null);
        while (Folds.Hiding(Caret.Line) is { } region) _selection = Selection.At(Whole(new(region.Start, Caret.Column)));
        Reveal();
        Moved?.Invoke(this);
    }

    Position PreviousInText(Position p) => p.Column > 0 ? p with { Column = CellText.Previous(Buffer[p.Line], p.Column) } : p.Line > 0 ? new(p.Line - 1, Buffer[p.Line - 1].Length) : p;
    Position NextInText(Position p) => p.Column < Buffer[p.Line].Length ? p with { Column = CellText.Next(Buffer[p.Line], p.Column) } : p.Line + 1 < Buffer.LineCount ? new(p.Line + 1, 0) : p;

    Position PreviousOnScreen(Position p) => p.Column > 0 ? PreviousInText(p) : VisibleLine(p, -1) is var line && line < p.Line ? new(line, Buffer[line].Length) : p;
    Position NextOnScreen(Position p) => p.Column < Buffer[p.Line].Length && GapOver(p.Line) is null ? NextInText(p) : VisibleLine(p, 1) is var line && line > p.Line ? new(line, 0) : p;
    Position WordLeft(Position p) => p.Column > 0 ? p with { Column = CellText.Snap(Buffer[p.Line], Words.Previous(Buffer[p.Line], p.Column), forward: false) } : PreviousOnScreen(p);
    Position WordRight(Position p) => p.Column < Buffer[p.Line].Length ? p with { Column = CellText.Snap(Buffer[p.Line], Words.Next(Buffer[p.Line], p.Column), forward: true) } : NextOnScreen(p);

    int VisibleLine(Position p, int rows)
    {
        var target = Rows.RowOf(p) + rows;
        return target < 0 || target >= Rows.Count ? p.Line : Rows.NearestLine(target, rows);
    }

    Position ByRows(Position p, int rows)
    {
        var row = Rows.RowOf(p);
        if (_desiredCell < 0) _desiredCell = CellOf(p);
        return PositionIn(row + rows, rows, _desiredCell);
    }

    Position LineStart(Position p)
    {
        var text = Text.Indentation.Leading(Buffer[p.Line]).Length;
        return p with { Column = p.Column == text ? 0 : text };
    }

    void MoveTo(Position caret, bool extend, bool keepDesiredCell = false)
    {
        if (GapOver(caret.Line) is not null) caret = new(Rows.NearestLine(Rows.RowOf(caret.Line), 1), 0);
        Select(extend ? _selection with { Caret = caret } : Selection.At(caret), keepDesiredCell: keepDesiredCell, onGap: true);
    }

    int DigitCount => DigitCountOf(Math.Max(Buffer.LineCount, Decorations.Removed?.Document.Buffer.LineCount ?? 0));

    static int DigitCountOf(int n)
    {
        var digits = 3;
        for (var value = n / 1000; value > 0; value /= 10) digits++;
        return digits;
    }
    int GutterWidth => (Settings().LineNumbers ? DigitCount + 1 : 0) + 2;
    public int TextWidth => Math.Max(0, Bounds.Width - GutterWidth - 1);
    int TextHeight => Bounds.Height;
    /// <summary>How many cells a row may fill, or 0 when lines do not wrap. The last cell stays free for the caret after a full row.</summary>
    int WrapWidth => RowSource is null && Settings().WordWrap && TextWidth is > 0 and var width ? Math.Max(1, width - 1) : 0;

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        Popup?.Measure(constraints);
        return SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);
    }

    protected override void ArrangeCore(in Rectangle finalRect)
    {
        ArrangePopup(finalRect);
        Placed?.Invoke();
        if (!_revealAfterLayout || finalRect.Height <= 0) return;
        _revealAfterLayout = false;
        BindingManager.Current.RunAfterTracking(() => GoTo(_selection.Anchor, _selection.Caret));
    }

    /// <summary>The terminal draws the IME's composing text at this cell, so it must be exact.</summary>
    public bool TryGetCursorCell(out int x, out int y)
    {
        x = Bounds.X + GutterWidth + CaretCell - _leftCell;
        y = Bounds.Y + Rows.RowOf(Caret) - _topRow;
        return HasFocus && x >= Bounds.X + GutterWidth && x < Bounds.Right && y >= Bounds.Y && y < Bounds.Bottom;
    }
}
