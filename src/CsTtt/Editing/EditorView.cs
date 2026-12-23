using CsTtt.App;
using CsTtt.Settings;
using CsTtt.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;

namespace CsTtt.Editing;

/// <summary>What a diff or merge screen adds to an editor. The default adds nothing but the document's own marks.</summary>
class EditorDecorations
{
    /// <summary>Background of a whole line, or null for the normal one.</summary>
    public virtual Color? LineBackground(int line) => null;
    /// <summary>Changed parts inside a line, with their background.</summary>
    public virtual IReadOnlyList<(int Start, int End, Color Color)> Emphasis(int line) => [];
    /// <summary>One cell between the line number and the text.</summary>
    public virtual (string Glyph, Color Color)? Mark(Document document, int line)
        => line >= document.Marks.Count ? null : document.Marks[line] switch
        {
            LineMark.Added => ("▎", Palette.Success),
            LineMark.Modified => ("▎", Palette.Accent),
            LineMark.RemovedAbove => ("▔", Palette.Danger),
            _ => null,
        };
    /// <summary>Rows to mark beside the scroll bar.</summary>
    public virtual IEnumerable<(int Row, Color Color)> ScrollMarks(Document document, RowMap rows)
        => from line in Enumerable.Range(0, Math.Min(document.Marks.Count, document.Buffer.LineCount)) let mark = Mark(document, line) where mark is not null select (rows.RowOf(line), mark.Value.Color);
    /// <summary>Text of a row made with <see cref="RowMap.Gap"/>.</summary>
    public virtual string GapText(int id) => "";
    /// <summary>A gap row was clicked, or Enter was pressed on it.</summary>
    public virtual void OpenGap(int id) { }
    /// <summary>The mark cell of a line was clicked. Returns true when the click was used.</summary>
    public virtual bool ClickMark(int line) => false;
    /// <summary>The old text for rows made with <see cref="RowMap.Removed"/>, and how it looks.</summary>
    public virtual (Document Document, EditorDecorations Look)? Removed => null;
    /// <summary>Enter or space was pressed on a line of a read-only view.</summary>
    public virtual void Activate(int line) { }
    /// <summary>The view whose edits undo and redo act on while this one is read-only.</summary>
    public virtual EditorView? UndoTarget => null;
}

/// <summary>Shows and edits one document. Owns caret, selection, folds and scroll position, never the text.</summary>
sealed partial class EditorView : Visual, ICursorProvider, ITakesText
{
    readonly State<int> _version = new(0);
    RowMap? _rows;
    (int Line, int Row)? _anchor;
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
    public Func<EditorSettings> Settings { get; }
    public EditorDecorations Decorations { get; set; } = new();
    public FoldSet Folds { get; } = new();
    TextBuffer Buffer => Document.Buffer;
    int TabSize => Math.Max(1, Document.Indentation.Size);

    /// <summary>Supplies rows for a diff. Null means the plain lines with folds.</summary>
    public Func<RowMap>? RowSource { get; set; }

    /// <summary>Raised when the caret, selection or scroll position moved.</summary>
    public event Action<EditorView>? Moved;

    public Selection Selection => _selection;
    public Position Caret => _selection.Caret;
    public int TopRow { get { _ = Rows; return _topRow; } }
    public int LeftCell => _leftCell;
    public RowMap Rows
    {
        get
        {
            if (_rows is not null) return _rows;
            _rows = RowSource?.Invoke() ?? RowMap.Folded(Folds, Buffer.LineCount);
            if (_anchor is var (line, row)) _topRow = Math.Clamp(_topRow + _rows.RowOf(line) - row, 0, Math.Max(0, _rows.Count - 1));
            _anchor = null;
            return _rows;
        }
    }

    /// <summary>Rows are built again when they are needed. One line holds its place on the screen: the given one, the one with the caret, or the first one.</summary>
    void OutdateRows(int? keep = null)
    {
        if (_rows is not { } rows) return;
        var caret = rows.RowOf(Caret.Line);
        var line = keep ?? (caret >= _topRow && caret < _topRow + TextHeight ? Caret.Line : rows.NearestLine(_topRow, 1));
        (_rows, _anchor) = (null, (line, rows.RowOf(line)));
    }

    public int CaretCell => CellText.CellAt(Buffer[Caret.Line], Caret.Column, TabSize);

    /// <summary>The selected text when it is on one line, used to prefill searches.</summary>
    public string? SelectedWord => !_selection.IsEmpty && _selection.Span is var span && span.Start.Line == span.End.Line ? Buffer.GetText(span) : null;

    /// <summary>Matches to highlight, in order, and the one the search is on.</summary>
    public IReadOnlyList<TextSpan> Matches { get; private set; } = [];
    public int ActiveMatch { get; private set; } = -1;

    public void SetMatches(IReadOnlyList<TextSpan> matches, int active)
    {
        (Matches, ActiveMatch) = (matches, active);
        Redraw();
    }

    /// <summary>Call when the view is closed. The document may live on in other views.</summary>
    public void Detach()
    {
        Buffer.Changed -= OnBufferChanged;
        Document.Changed -= Redraw;
    }

    public void Redraw() => _version.Value++;

    /// <summary>Rows must be asked for again, for example after a diff was recomputed.</summary>
    /// <param name="keep">The line that stays where it is on the screen, normally the one with the caret.</param>
    public void RefreshRows(int? keep = null)
    {
        OutdateRows(keep);
        Redraw();
    }

    /// <summary>The gap that hides a line, or null when the line is visible.</summary>
    int? GapOver(int line) => RowMap.GapId(Rows[Rows.RowOf(line)]);

    void ShowLine(int line)
    {
        if (Folds.Reveal(line)) _rows = null;
        if (GapOver(line) is { } gap) Decorations.OpenGap(gap);
    }

    /// <param name="onGap">Lets the caret stay on a row that stands for hidden lines.</param>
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

    /// <summary>Jumps to a place and puts it in the middle of the view unless it is already visible.</summary>
    public void GoTo(Position position, Position? selectTo = null)
    {
        Select(new(Buffer.Clamp(position), Buffer.Clamp(selectTo ?? position)), reveal: false);
        ShowLine(Caret.Line);
        var row = Rows.RowOf(Caret.Line);
        if (TextHeight > 0 && (row < _topRow || row >= _topRow + TextHeight)) _topRow = Math.Clamp(row - TextHeight / 2, 0, MaxTop);
        _revealAfterLayout |= TextHeight == 0;
        Reveal();
        Moved?.Invoke(this);
    }

    /// <summary>Keeps carets off the middle of a character, where an edit can leave them by joining two parts.</summary>
    Position Whole(Position p) => Buffer.Clamp(p) is var inside ? inside with { Column = CellText.Snap(Buffer[inside.Line], inside.Column, forward: true) } : p;

    public void ScrollTo(int topRow, int leftCell)
    {
        topRow = Math.Clamp(topRow, 0, MaxTop);
        leftCell = Math.Max(0, leftCell);
        if (topRow == _topRow && leftCell == _leftCell) return;
        (_topRow, _leftCell) = (topRow, leftCell);
        Redraw();
        Moved?.Invoke(this);
    }

    int MaxTop => Math.Max(0, Rows.Count - Math.Max(1, TextHeight));

    void Reveal()
    {
        if (TextHeight <= 0 || TextWidth <= 0) { _revealAfterLayout = true; return; }
        var row = Rows.RowOf(Caret.Line);
        if (row < _topRow) _topRow = row;
        else if (row >= _topRow + TextHeight) _topRow = row - TextHeight + 1;
        _topRow = Math.Clamp(_topRow, 0, MaxTop);
        var cell = CaretCell;
        // Two spare cells keep a wide character under the caret whole.
        if (cell < _leftCell) _leftCell = Math.Max(0, cell - Math.Min(8, TextWidth / 4));
        else if (cell > _leftCell + TextWidth - 2) _leftCell = cell - TextWidth + 2 + Math.Min(8, TextWidth / 4);
        Redraw();
    }

    void OnBufferChanged(TextChange change)
    {
        Folds.Apply(change);
        OutdateRows();
        if (_anchor is var (line, row)) _anchor = (change.Map(new(line, 0)).Line, row);
        _selection = new(Whole(change.Map(_selection.Anchor)), Whole(change.Map(_selection.Caret)));
        Matches = [];
    }

    // ---- Editing ----

    /// <summary>Runs an edit that returns the new selection. Does nothing on read-only text.</summary>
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

    public void DeleteWordLeft() => DeleteTo(p => p.Column > 0 ? WordLeft(p) : Before(p));
    public void DeleteWordRight() => DeleteTo(p => p.Column < Buffer[p.Line].Length ? WordRight(p) : After(p));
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

    /// <summary>The selected text, or the whole current line when nothing is selected.</summary>
    public string TextToCopy => _selection.IsEmpty ? Buffer[Caret.Line] + "\n" : Buffer.GetText(_selection.Span);

    public void DeleteCopied()
    {
        if (_selection.IsEmpty) Edit(LineEdits.Delete);
        else Edit((buffer, s) => { buffer.Edit(s.Caret, () => buffer.Replace(s.Span, "")); return Selection.At(s.Span.Start); });
    }

    public void ToggleComment()
    {
        if (Document.LineComment is { } token) Edit((buffer, s) => LineEdits.ToggleComment(buffer, s, token));
    }

    // ---- Folding ----

    public void ToggleFold(int line)
    {
        if (RowSource is null && Folds.Toggle(Buffer.Lines, line) is not null) AfterFold();
    }

    public void FoldAll() { if (RowSource is null) { Folds.CollapseAll(Buffer.Lines); AfterFold(); } }
    public void UnfoldAll() { Folds.ExpandAll(); AfterFold(); }

    void AfterFold()
    {
        _rows = null;
        // The caret must stay on a visible line, or typing would change text nobody sees.
        if (Folds.Hiding(Caret.Line) is { } region) _selection = Selection.At(Whole(new(region.Start, Caret.Column)));
        Reveal();
        Moved?.Invoke(this);
    }

    // ---- Movement ----

    // The neighbors in the text, for deleting. Lines that are hidden in between must not disappear with them.
    Position Before(Position p) => p.Column > 0 ? p with { Column = CellText.Previous(Buffer[p.Line], p.Column) } : p.Line > 0 ? new(p.Line - 1, Buffer[p.Line - 1].Length) : p;
    Position After(Position p) => p.Column < Buffer[p.Line].Length ? p with { Column = CellText.Next(Buffer[p.Line], p.Column) } : p.Line + 1 < Buffer.LineCount ? new(p.Line + 1, 0) : p;

    // The neighbors on the screen, for moving.
    Position CharLeft(Position p) => p.Column > 0 ? Before(p) : VisibleLine(p.Line, -1) is var line && line < p.Line ? new(line, Buffer[line].Length) : p;
    Position CharRight(Position p) => p.Column < Buffer[p.Line].Length && GapOver(p.Line) is null ? After(p) : VisibleLine(p.Line, 1) is var line && line > p.Line ? new(line, 0) : p;
    Position WordLeft(Position p) => p.Column > 0 ? p with { Column = CellText.Snap(Buffer[p.Line], Words.Previous(Buffer[p.Line], p.Column), forward: false) } : CharLeft(p);
    Position WordRight(Position p) => p.Column < Buffer[p.Line].Length ? p with { Column = Words.Next(Buffer[p.Line], p.Column) } : CharRight(p);

    int VisibleLine(int line, int rows)
    {
        var target = Rows.RowOf(line) + rows;
        return target < 0 || target >= Rows.Count ? line : Rows.NearestLine(target, rows);
    }

    Position ByRows(Position p, int rows)
    {
        if (_desiredCell < 0) _desiredCell = CellText.CellAt(Buffer[p.Line], p.Column, TabSize);
        var line = Rows.NearestLine(Rows.RowOf(p.Line) + rows, rows);
        return new(line, CellText.ColumnAt(Buffer[line], _desiredCell, TabSize));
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

    // ---- Layout and cursor ----

    int DigitCount => Math.Max(3, Math.Max(Buffer.LineCount, Decorations.Removed?.Document.Buffer.LineCount ?? 0).ToString().Length);
    int GutterWidth => (Settings().LineNumbers ? DigitCount + 1 : 0) + 2;
    int TextWidth => Math.Max(0, Bounds.Width - GutterWidth - 1);
    int TextHeight => Bounds.Height;

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);

    protected override void ArrangeCore(in Rectangle finalRect)
    {
        base.ArrangeCore(finalRect);
        if (!_revealAfterLayout || finalRect.Height <= 0) return;
        _revealAfterLayout = false;
        BindingManager.Current.RunAfterTracking(() => GoTo(_selection.Anchor, _selection.Caret));
    }

    /// <summary>The terminal draws the IME's composing text at this cell, so it must be exact.</summary>
    public bool TryGetCursorCell(out int x, out int y)
    {
        x = Bounds.X + GutterWidth + CaretCell - _leftCell;
        y = Bounds.Y + Rows.RowOf(Caret.Line) - _topRow;
        return HasFocus && x >= Bounds.X + GutterWidth && x < Bounds.Right && y >= Bounds.Y && y < Bounds.Bottom;
    }
}
