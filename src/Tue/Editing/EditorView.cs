using Tue.App;
using Tue.Settings;
using Tue.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Editing;

class EditorDecorations
{
    public virtual ReadOnlySpan<StyledSpan> Styles(Document document, int line) => document.IsHighlighted ? document.Highlighter.SpansOf(line) : [];
    public virtual Color? LineBackground(int line) => null;
    public virtual IReadOnlyList<(int Start, int End, Tone Color)> Emphasis(int line) => [];
    public virtual (string Glyph, Color Color)? Mark(Document document, int line) => null;
    public virtual GutterLook? Gutter(int line) => null;
    /// <summary>Blank cells between the gutter and the text, where there are no line numbers.</summary>
    public virtual int Margin => 0;
    public virtual IEnumerable<ScrollMark> ScrollMarks(Document document, RowMap rows) => [];
    public virtual string GapText(int id) => "";
    public virtual Style GapStyle(int id) => Style.None.WithForeground(Palette.Muted).WithBackground(Palette.Filler);
    /// <summary>What the gutter shows beside a gap.</summary>
    public virtual char GapSign => ' ';
    public virtual void HoverGap(int? id) { }
    public virtual void OpenGap(int id) { }
    public virtual bool ClickMark(int line) => false;
    public virtual (Document Document, EditorDecorations Look)? Removed => null;
    public virtual void Activate(int line) { }
    public virtual EditorView? UndoTarget => null;
}

/// <summary>Marks the lines that git has not seen.</summary>
sealed class ChangeLook(Func<EditorSettings> settings) : EditorDecorations
{
    public override (string Glyph, Color Color)? Mark(Document document, int line)
        => line >= document.Marks.Count || document.Marks[line] == LineMark.None || !settings().GitGutter ? null : (document.Marks[line] == LineMark.RemovedAbove ? "⌄" : "▎", ColorOf(document.Marks[line]));

    public static Color ColorOf(LineMark mark) => mark switch { LineMark.Added => Palette.AddedMark, LineMark.Modified => Palette.ModifiedMark, _ => Palette.RemovedMark };

    public override IEnumerable<ScrollMark> ScrollMarks(Document document, RowMap rows)
    {
        // A new file is one change from top to bottom, which says nothing.
        if (document.MarkedLines.Count == 0 || settings() is not { GitGutter: true, ScrollbarGitMarks: true } || document.MarkedLines.Count == document.Marks.Count && document.Marks.All(m => m == LineMark.Added)) yield break;
        var lineCount = document.Buffer.LineCount;
        foreach (var (line, mark) in document.MarkedLines)
        {
            if (line >= lineCount) break;
            yield return new(rows.RowOf(line), 1, ColorOf(mark), (int)mark);
        }
    }
}

sealed partial class EditorView : Visual, ICursorProvider, IHasScope, ITakesText, IHasMenu
{
    readonly State<int> _version = new(0);
    RowMap? _rows;
    (Position At, int Row)? _anchor;
    (RowMap Rows, int FirstChanged, int OldEnd, int NewEnd)? _reusableWrap;
    Wrap _wrap;
    bool _hidesEnd;
    Selections _selections;
    object? _run;
    int _topRow;
    int _leftCell;
    bool _revealAfterLayout = true;
    bool _editing;

    public EditorView(Document document, Func<EditorSettings> settings)
    {
        (Document, Settings) = (document, settings);
        Gate = new TextGate(this, Type, OnKey);
        Decorations = new ChangeLook(settings);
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
    public EditorDecorations Decorations { get; set; }
    public FoldSet Folds { get; } = new();
    TextBuffer Buffer => Document.Buffer;
    int TabSize => Math.Max(1, Document.Indentation.Size);

    public Func<RowMap>? RowSource { get; set; }
    /// <summary>Whether commands go to this view. It keeps the color of the current line then, also while another part of the window has the focus.</summary>
    public Func<bool> IsActive { get; set; } = () => false;

    public event Action<EditorView>? Moved;
    /// <summary>Raised when the view comes on the screen or may have another size.</summary>
    public event Action? Placed;
    public event Action<EditorView, string>? Typed;
    /// <summary>Raised after an edit that was made in this view.</summary>
    public event Action<EditorView>? Edited;
    /// <summary>With the screen cell to open the menu at.</summary>
    public event Action<EditorView, int, int>? MenuWanted;

    public Selections Selections => _selections;
    /// <summary>The main selection, for work that is done at one place only.</summary>
    public Selection Selection => _selections.Main;
    public Position Caret => Selection.Caret;
    public int TopRow { get { _ = Rows; return _topRow; } }
    public int LeftCell => _leftCell;
    public RowMap Rows
    {
        get
        {
            var (wrap, hidesEnd) = (Wrap, HidesEnd);
            if (wrap != _wrap || hidesEnd != _hidesEnd)
            {
                OutdateRows();
                if (wrap != _wrap) _run = null;
                (_wrap, _hidesEnd, _reusableWrap) = (wrap, hidesEnd, null);
                if (wrap.Cells > 0) _leftCell = 0;
            }
            if (_rows is not null) return _rows;
            var lines = Buffer.LineCount - (hidesEnd ? 1 : 0);
            if (RowSource is not null)
            {
                _reusableWrap = null;
                _rows = RowSource();
            }
            else if (_wrap.Cells > 0)
            {
                var reuse = _reusableWrap;
                _reusableWrap = null;
                _rows = RowMap.Folded(Folds, lines, (line, rows, starts) =>
                {
                    if (reuse is var (oldRows, first, oldEnd, newEnd))
                    {
                        if (line < first && oldRows.TryCopyBreaks(line, line, rows, starts)) return;
                        if (line > newEnd && oldRows.TryCopyBreaks(line - (newEnd - oldEnd), line, rows, starts)) return;
                    }
                    TextWrap.AppendBreaks(Buffer[line], _wrap, line, rows, starts);
                });
            }
            else
            {
                _reusableWrap = null;
                _rows = RowMap.Folded(Folds, lines);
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

    int RowOf(Position p) => Rows.RowOf(Visible(p));

    int CellOf(Position p)
    {
        p = Visible(p);
        var row = Rows.RowOf(p);
        // A place on a folded line, such as the caret after selecting everything, has a row that shows another line.
        var start = Rows[row] == p.Line ? Rows.StartOf(row) : 0;
        return CellText.CellAt(Buffer[p.Line].AsSpan(start), p.Column - start, TabSize);
    }

    /// <summary>The place at a cell of a row. Never the end of a row whose line goes on, because that place is drawn on the next row.</summary>
    Position PositionIn(int row, int direction, int cell, bool nearest = false)
    {
        row = Math.Clamp(row, 0, Rows.Count - 1);
        var line = Rows.NearestLine(row, direction);
        // A blank row stands for the closest row of that line.
        if (Rows[row] != line) row = Rows.RowOf(line) is var first && first < row ? Rows.LastRowOf(first) : first;
        var (start, end) = (Rows.StartOf(row), Rows.EndOf(row));
        var column = start + CellText.ColumnAt(Buffer[line].AsSpan(start..(end ?? Buffer[line].Length)), cell, TabSize, nearest);
        return new(line, column == end ? CellText.Previous(Buffer[line], column) : column);
    }

    public string? SelectedWord => !Selection.IsEmpty && Selection.Span is var span && span.Start.Line == span.End.Line ? Buffer.GetText(span) : null;

    public IReadOnlyList<TextSpan> Matches { get; private set; } = [];
    public int ActiveMatch { get; private set; } = -1;

    public void SetMatches(IReadOnlyList<TextSpan> matches, int active)
    {
        (Matches, ActiveMatch) = (matches, active);
        Redraw();
    }

    /// <summary>Muted text after the end of a line. It is not part of the text.</summary>
    public (int Line, string Text)? Note { get; set { if (field != value) { field = value; Redraw(); } } }

    public void ScrollBy(int direction) => ScrollTo(TopRow + direction * (Settings().ScrollLines is > 0 and var rows ? rows : Math.Max(1, TextHeight / 2)), _leftCell);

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

    void ShowCaretLines()
    {
        foreach (var selection in _selections) ShowLine(selection.Caret.Line);
    }

    void ShowLine(int line)
    {
        if (Folds.Reveal(line)) (_rows, _reusableWrap) = (null, null);
        if (GapOver(line) is { } gap) Decorations.OpenGap(gap);
    }

    /// <param name="run">What the next press of the same key goes on with. Any other new selection ends it.</param>
    public void Select(Selections selections, bool reveal = true, object? run = null, bool onGap = false)
    {
        selections = selections.Map(Whole);
        if (selections != _selections && !_editing)
        {
            Buffer.SealTyping();
            Remember(_selections);
        }
        (_selections, _run) = (selections, run);
        if (reveal)
        {
            if (!onGap) ShowCaretLines();
            Reveal();
        }
        Redraw();
        Moved?.Invoke(this);
    }

    public void GoTo(Position position, Position? selectTo = null)
    {
        Select(new Selection(Buffer.Clamp(position), Buffer.Clamp(selectTo ?? position)), reveal: false);
        RevealCentered(Selection);
    }

    /// <summary>Scrolls a place that is not on the screen to its middle.</summary>
    void RevealCentered(Selection selection)
    {
        ShowLine(selection.Caret.Line);
        var row = RowOf(selection.Caret);
        if (TextHeight > 0 && (row < _topRow || row >= _topRow + TextHeight)) _topRow = Math.Clamp(row - TextHeight / 2, 0, MaxTop);
        _revealAfterLayout |= TextHeight == 0;
        Reveal(selection);
        Moved?.Invoke(this);
    }

    /// <summary>Marks a place and scrolls to it, but leaves the caret and folded lines alone.</summary>
    /// <param name="cover">What lies over the text and must not hide the place.</param>
    public void Preview(TextSpan span, Rectangle cover)
    {
        SetMatches([span], 0);
        var row = Rows.RowOf(span.Start);
        if (row >= _topRow && row < _topRow + TextHeight && !IsCovered(span, cover)) return;
        ScrollTo(row - (cover.Bottom < Bounds.Bottom ? (Math.Max(cover.Bottom, Bounds.Y) + Bounds.Bottom) / 2 - Bounds.Y : TextHeight / 2), _leftCell);
    }

    /// <summary>Goes to a place counted in characters as the user sees them. 𠮟 and emoji take more than one <see cref="Position.Column"/>.</summary>
    public void GoToCharacter(int line, int character)
    {
        line = Math.Clamp(line, 0, Buffer.LineCount - 1);
        var column = 0;
        for (; character > 0 && column < Buffer[line].Length; character--) column = CellText.Next(Buffer[line], column);
        GoTo(new(line, column));
    }

    Selection Whole(Selection s) => s.IsEmpty && !_editing ? Selection.At(Visible(Whole(s.Caret))) : new(Whole(s.Anchor), Whole(s.Caret));
    Position Whole(Position p)
    {
        var inside = Buffer.Clamp(p);
        return inside with { Column = CellText.Snap(Buffer[inside.Line], inside.Column, forward: true) };
    }

    /// <summary>
    /// Whether the empty line after the last line break is hidden. A selection may still end there, so that it has the same text as with the line shown.
    /// An edit may also leave a caret there, and then the line shows.
    /// </summary>
    bool HidesEnd => RowSource is null && Buffer.LineCount > 1 && Buffer[Buffer.LineCount - 1].Length == 0 && !Settings().ShowTrailingNewline
        && !(_selections[^1] is { IsEmpty: true } last && last.Caret.Line == Buffer.LineCount - 1);
    /// <summary>The last line, apart from the hidden one at the end.</summary>
    public int LastLine => Buffer.LineCount - (HidesEnd ? 2 : 1);

    /// <summary>Where a place shows. The hidden line is only a line break to the user, at the end of the line above it.</summary>
    Position Visible(Position p) => p.Line == Buffer.LineCount - 1 && HidesEnd ? new(LastLine, Buffer[LastLine].Length) : p;
    public Position VisibleCaret => Visible(Caret);

    public void ScrollTo(int topRow, int leftCell)
    {
        topRow = Math.Clamp(topRow, 0, MaxTop);
        leftCell = _wrap.Cells > 0 ? 0 : Math.Max(0, leftCell);
        if (topRow == _topRow && leftCell == _leftCell) return;
        (_topRow, _leftCell) = (topRow, leftCell);
        Redraw();
        Moved?.Invoke(this);
    }

    /// <summary>Scrolls when something on the screen, such as the box to search in, covers the selection.</summary>
    public void KeepClearOf(Rectangle cover)
    {
        if (IsCovered(Selection.Span, cover)) ScrollTo(RowOf(Selection.Span.End) - Math.Max(cover.Bottom - Bounds.Y, TextHeight / 2), _leftCell);
    }

    bool IsCovered(TextSpan span, Rectangle cover)
    {
        var ((start, end), y) = (span, Bounds.Y + RowOf(span.End) - _topRow);
        return y >= cover.Y && y < cover.Bottom && Bounds.X + GutterWidth + CellOf(end) - _leftCell > cover.X && (start.Line != end.Line || Bounds.X + GutterWidth + CellOf(start) - _leftCell < cover.Right);
    }

    int MaxTop => Math.Max(0, Rows.Count - Math.Max(1, TextHeight));

    void Reveal() => Reveal(_selections);

    /// <summary>Scrolls to the carets. Several that do not fit on the screen together stay where they are, as long as one of them can be seen.</summary>
    void Reveal(Selections selections)
    {
        if (TextHeight <= 0 || TextWidth <= 0) { _revealAfterLayout = true; return; }
        var (top, bottom) = (RowOf(selections[0].Caret), RowOf(selections[^1].Caret));
        if (bottom - top >= TextHeight)
        {
            if (selections.Any(s => IsOnScreen(s.Caret))) return;
            (selections, top, bottom) = (selections.Main, RowOf(selections.Main.Caret), RowOf(selections.Main.Caret));
        }
        if (top < _topRow) _topRow = top;
        else if (bottom >= _topRow + TextHeight) _topRow = bottom - TextHeight + 1;
        _topRow = Math.Clamp(_topRow, 0, MaxTop);
        var (left, right) = (selections.Min(s => CellOf(s.Caret)), selections.Max(s => CellOf(s.Caret)));
        if (_wrap.Cells > 0) _leftCell = 0;
        else if (right - left > TextWidth - 2) { }
        else if (left < _leftCell) _leftCell = Math.Max(0, left - Math.Min(8, TextWidth / 4));
        else if (right > _leftCell + TextWidth - 2) _leftCell = right - TextWidth + 2 + Math.Min(8, TextWidth / 4);
        Redraw();
    }

    bool IsOnScreen(Position p) => RowOf(p) - _topRow is var y && y >= 0 && y < TextHeight && CellOf(p) - _leftCell is var x && x >= 0 && x <= TextWidth;

    void OnBufferChanged(TextChange change)
    {
        var foldsChanged = Folds.Apply(change);
        var keepRows = !foldsChanged && RowSource is null && _rows is not null && _wrap.Cells > 0 && _wrap == Wrap
            && change.LineDelta == 0 && change.Old.Start.Line == change.Old.End.Line
            && _rows.HasSameBreaks(change.Old.Start.Line, TextWrap.Breaks(Buffer[change.Old.Start.Line], _wrap));
        if (!keepRows)
        {
            _reusableWrap = RowSource is null && _rows is not null && _wrap.Cells > 0 && _wrap == Wrap
                ? (_rows, change.Old.Start.Line, change.Old.End.Line, change.NewEnd.Line)
                : null;
            OutdateRows(isEdit: true);
            if (_anchor is var (at, row)) _anchor = (change.Map(at), row);
        }
        // An edit in this view says itself what is selected after it.
        if (!_editing) _selections = _selections.Map(s => Whole(s.After(change)));
        if (_pairs.Count > 0) MovePairs(change);
        Matches = [];
        _before.Clear();
        _run = null;
        _mark = _mark is { } mark ? change.Map(mark) : null;
        _popupAt = change.Map(_popupAt);
        Note = null;
    }

    public void Edit(Func<TextBuffer, Selections, Selections> edit)
    {
        if (Document.IsReadOnly) return;
        ShowCaretLines();
        Change(() => edit(Buffer, _selections));
    }

    void Change(Func<Selections?> change)
    {
        _editing = true;
        var version = Buffer.Version;
        try { if (change() is { } selections) Select(selections); }
        finally { _editing = false; }
        if (Buffer.Version != version) Edited?.Invoke(this);
    }

    void DeleteTo(Func<Position, Position> target) => Edit((buffer, s) => LineEdits.Delete(buffer, s, target));

    public void DeleteToLineStart() => Edit((buffer, s) => LineEdits.DeleteToLineStart(buffer, s));
    public void DeleteWordLeft() => DeleteTo(p => p.Column > 0 ? WordLeft(p) : PreviousInText(p));
    public void DeleteWordRight() => DeleteTo(p => p.Column < Buffer[p.Line].Length ? WordRight(p) : NextInText(p));
    public void Undo()
    {
        if (Document.IsReadOnly) Decorations.UndoTarget?.Undo();
        else { Change(Buffer.Undo); _pairs.Clear(); }
    }
    public void Redo()
    {
        if (Document.IsReadOnly) Decorations.UndoTarget?.Redo();
        else { Change(Buffer.Redo); _pairs.Clear(); }
    }
    public void SelectAll() => Select(new Selection(default, Buffer.End), reveal: false);

    /// <summary>Selects the lines of every selection, and one more line each time after that.</summary>
    public void SelectLines() => Select(_selections.Map(s => new(s.Span.Start with { Column = 0 }, LineSpan(s.Span.End.Line).End)));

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

    /// <param name="change">Gets the folds, the text and the first line of every selection.</param>
    public void ChangeFolds(Action<FoldSet, IReadOnlyList<string>, IReadOnlyList<int>> change)
    {
        if (RowSource is not null) return;
        change(Folds, Buffer.Lines, [.. _selections.Select(s => s.Span.Start.Line).Distinct()]);
        AfterFold();
    }

    void AfterFold()
    {
        (_rows, _reusableWrap, _run) = (null, null, null);
        _selections = _selections.Map(s =>
        {
            while (Folds.Hiding(s.Caret.Line) is { } region) s = Selection.At(Whole(new Position(region.Start, s.Caret.Column)));
            return s;
        });
        Reveal();
        Moved?.Invoke(this);
    }

    Position PreviousInText(Position p) => p.Column > 0 ? p with { Column = CellText.Previous(Buffer[p.Line], p.Column) } : p.Line > 0 ? new(p.Line - 1, Buffer[p.Line - 1].Length) : p;
    Position NextInText(Position p) => p.Column < Buffer[p.Line].Length ? p with { Column = CellText.Next(Buffer[p.Line], p.Column) } : p.Line < LastLine ? new(p.Line + 1, 0) : p;

    Position PreviousOnScreen(Position p) => p.Column > 0 ? PreviousInText(p) : VisibleLine(p, -1) is var line && line < p.Line ? new(line, Buffer[line].Length) : p;
    Position NextOnScreen(Position p) => p.Column < Buffer[p.Line].Length && GapOver(p.Line) is null ? NextInText(p) : VisibleLine(p, 1) is var line && line > p.Line ? new(line, 0) : HidesEnd ? Buffer.End : p;
    Position WordLeft(Position p) => p.Column > 0 ? p with { Column = CellText.Snap(Buffer[p.Line], Words.Previous(Buffer[p.Line], p.Column), forward: false) } : PreviousOnScreen(p);
    Position WordRight(Position p) => p.Column < Buffer[p.Line].Length ? p with { Column = CellText.Snap(Buffer[p.Line], Words.Next(Buffer[p.Line], p.Column), forward: true) } : NextOnScreen(p);

    /// <summary>The row that moves up and down start from. The hidden line has the one after the last then, where it would show.</summary>
    int RowToMoveFrom(Position p) => Visible(p) == p ? Rows.RowOf(p) : Rows.Count;

    int VisibleLine(Position p, int rows)
    {
        var target = RowToMoveFrom(p) + rows;
        return target < 0 || target >= Rows.Count ? p.Line : Rows.NearestLine(target, rows);
    }

    void MoveByRows(int rows, bool extend)
    {
        var (wanted, cells) = (WantedCells(ofLines: false), new Dictionary<Position, int>());
        Move(s => ByRows(extend || s.IsEmpty ? s.Caret : rows < 0 ? s.Span.Start : s.Span.End), extend, run: new Cells(cells, AreOfLines: false));

        Position ByRows(Position p)
        {
            var from = RowToMoveFrom(p);
            var cell = wanted?.TryGetValue(p, out var before) == true ? before : from == Rows.Count ? 0 : CellOf(p);
            var row = from + rows;
            var to = OutOfGap(row < 0 ? new(Rows.NearestLine(0, 1), 0)
                : row >= Rows.Count && extend && HidesEnd ? Buffer.End
                : row >= Rows.Count ? Rows.NearestLine(Rows.Count - 1, -1) is var line ? new(line, Buffer[line].Length) : p
                : PositionIn(row, rows, cell));
            if (to != p) cells[to] = cell;
            return to;
        }
    }

    public void GoToLineEnd() => Move(s => LineEnd(s.Caret), extend: false);
    Position LineEnd(Position p) => p with { Column = Buffer[p.Line].Length };

    Position LineStart(Position p)
    {
        var text = Text.Indentation.Leading(Buffer[p.Line]).Length;
        return p with { Column = p.Column == text ? 0 : text };
    }

    void Move(Func<Selection, Position> target, bool extend, object? run = null) => Select(_selections.Map(s =>
    {
        var caret = OutOfGap(target(s));
        return extend ? s with { Caret = caret } : Selection.At(caret);
    }), run: run, onGap: true);

    Position OutOfGap(Position p) => GapOver(p.Line) is null ? p : new(Rows.NearestLine(Rows.RowOf(p.Line), 1), 0);

    public int TextWidth => Math.Max(0, Bounds.Width - GutterWidth - 1);
    int TextHeight => Bounds.Height;
    /// <summary>For a view whose rows come from a <see cref="RowSource"/>, which has to break the lines at the same places.</summary>
    public Func<Wrap>? WrapSource { get; init; }
    Wrap Wrap => WrapSource is { } source ? source() : RowSource is null && Settings().WordWrapIn(Document.LanguageId).IsOn ? FittingWrap : default;

    /// <summary>How lines wrap to stay in this view. Some cells stay free, at least the one for the caret after a full row.</summary>
    public Wrap FittingWrap
    {
        get
        {
            var (width, settings) = (TextWidth, Settings());
            if (width <= 0) return default;
            var cells = Math.Max(1, width - (width <= 4 ? 1 : settings.GutterStyle switch { GutterStyle.Minimal => 1, GutterStyle.Compact => 2, _ => 3 }));
            var (_, column, at) = settings.WordWrapIn(Document.LanguageId);
            return new(column > 0 ? Math.Min(cells, column) : cells, TabSize, at == WordWrapBreak.Character);
        }
    }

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
        BindingManager.Current.RunAfterTracking(() => { if (_selections.Count > 1) Reveal(); else GoTo(Selection.Anchor, Caret); });
    }

    /// <summary>The caret that the terminal shows: the main one, or another one that is on the screen when that one is not.</summary>
    Position ShownCaret => _selections.Count == 1 || IsOnScreen(Caret) ? Caret : _selections.Select(s => s.Caret).FirstOrDefault(IsOnScreen, Caret);

    /// <summary>The terminal draws the IME's composing text at this cell, so it must be exact.</summary>
    public bool TryGetCursorCell(out int x, out int y)
    {
        var caret = ShownCaret;
        x = Bounds.X + GutterWidth + CellOf(caret) - _leftCell;
        y = Bounds.Y + RowOf(caret) - _topRow;
        return HasFocus && x >= Bounds.X + GutterWidth && x < Bounds.Right && y >= Bounds.Y && y < Bounds.Bottom;
    }
}
