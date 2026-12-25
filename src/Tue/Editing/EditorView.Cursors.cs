using Tue.App;
using Tue.Text;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Editing;

/// <summary>Ways to get several carets, and to copy and paste with them. They follow VS Code.</summary>
sealed partial class EditorView
{
    const int MostCarets = 10_000;
    const int MostSteps = 50;

    /// <summary>The run of <see cref="SelectNext"/>.</summary>
    sealed record Repeat(Occurrences Search, Selection Last);

    /// <summary>The run of moves up and down: the cells that carets go back to after lines that are too short for them.</summary>
    /// <param name="AreOfLines">Whether they are counted from the start of the line and not of the row, which only differs where lines wrap.</param>
    sealed record Cells(Dictionary<Position, int> At, bool AreOfLines);

    Dictionary<Position, int>? WantedCells(bool ofLines) => _run is Cells cells && (cells.AreOfLines == ofLines || _wrapWidth == 0) ? cells.At : null;

    /// <summary>The run of a block selection: the row and the cell where it started, and where it is now.</summary>
    sealed record Box(int FromRow, int FromCell, int ToRow, int ToCell);

    readonly List<(Selections Selections, int TopRow, int LeftCell)> _before = [];

    /// <summary>Goes back to what was selected before, as long as the text is the same.</summary>
    public void UndoSelection()
    {
        if (_before.Count == 0) return;
        var (selections, topRow, leftCell) = _before[^1];
        var left = _before.Count - 1;
        _before.RemoveAt(left);
        Select(selections, reveal: false);
        _before.RemoveRange(left, _before.Count - left);
        ScrollTo(topRow, leftCell);
        ShowCaretLines();
    }

    void Remember(Selections selections)
    {
        if (_before.Count > 0 && _before[^1].Selections == selections) return;
        if (_before.Count == MostSteps) _before.RemoveAt(0);
        _before.Add((selections, _topRow, _leftCell));
    }

    /// <summary>Adds the next place that has the text of the selection. At a caret, selects the word there first.</summary>
    /// <param name="movesLast">Moves the selection that came last instead.</param>
    public void SelectNext(bool matchCase, bool movesLast = false)
    {
        if (_run is not Repeat && !movesLast && _selections.Count > 1 && !HaveSameText())
        {
            Select(_selections.Map(s => s.IsEmpty ? WordAt(s.Caret) ?? s : s), reveal: false);
            return;
        }
        if (RepeatOf(matchCase) is not var (search, last)) return;
        var next = last;
        if (!Selection.IsEmpty)
        {
            if (search.Next(Buffer, last.Span.End) is not { } first) return;
            var found = first;
            while (IsSelected(found) && search.Next(Buffer, found.End) is { } other && other != first) found = other;
            next = Selected(found);
        }
        var moved = Selection.IsEmpty ? _selections.MainIndex : _selections.IndexFrom(last.Span.End);
        Select(movesLast ? _selections.Replace(moved, next) : _selections.With(next), reveal: false, run: new Repeat(search, next));
        RevealCentered(next);

        bool IsSelected(TextSpan span) => _selections.IndexFrom(span.End) is var at && at < _selections.Count && _selections[at].Span == span;

        bool HaveSameText()
        {
            var text = Buffer.GetText(_selections[0].Span);
            return text.Length > 0 && _selections.All(s => string.Equals(Buffer.GetText(s.Span), text, matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Selects every place that has the text of the selection, or the word at the caret.</summary>
    public void SelectAll(bool matchCase)
    {
        if (RepeatOf(matchCase) is not { } repeat) return;
        SelectAll(repeat.Search.All(Buffer), repeat);
    }

    public void SelectMatches() => SelectAll(Matches, null);

    void SelectAll(IEnumerable<TextSpan> places, object? run)
    {
        Selection[] all = [.. places.Take(MostCarets).Select(Selected)];
        if (all.Length == 0) return;
        var here = Selection.Span;
        Select(Selections.Of(all, Math.Max(0, Array.FindIndex(all, s => s.Span.End >= here.Start && s.Span.Start <= here.End))), reveal: false, run: run);
        ShowCaretLines();
    }

    static Selection Selected(TextSpan span) => new(span.Start, span.End);

    Repeat? RepeatOf(bool matchCase)
    {
        if (_run is Repeat repeat) return repeat;
        if (!Selection.IsEmpty) return new(new(Buffer.GetText(Selection.Span), matchCase, isWord: false), _selections[^1]);
        return WordAt(Caret) is { } word ? new(new(Buffer.GetText(word.Span), matchCase: true, isWord: true), word) : null;
    }

    Selection? WordAt(Position p) => Words.At(Buffer[p.Line], p.Column) is var (start, end) ? new(p with { Column = start }, p with { Column = end }) : null;

    /// <summary>Adds a caret in the line above (-1) or below (+1) each one, at the same cell.</summary>
    public void AddCarets(int direction)
    {
        var (wanted, cells) = (WantedCells(ofLines: true), new Dictionary<Position, int>());
        var added = Selections.Of([.. _selections, .. _selections.Select(s => new Selection(Beside(s.Anchor), Beside(s.Caret)))], _selections.MainIndex);
        if (added.Count > MostCarets) return;
        Select(added, reveal: false, run: new Cells(cells, AreOfLines: true));
        Reveal(_selections[direction < 0 ? 0 : _selections.Count - 1]);

        Position Beside(Position p)
        {
            var cell = wanted?.TryGetValue(p, out var before) == true ? before : CellText.CellAt(Buffer[p.Line], p.Column, TabSize);
            var row = Rows.RowOf(p) + direction;
            while (row >= 0 && row < Rows.Count && (Rows[row] < 0 || Rows[row] == p.Line)) row += direction;
            var to = row >= 0 && row < Rows.Count ? new(Rows[row], CellText.ColumnAt(Buffer[Rows[row]], cell, TabSize, nearest: true)) : p;
            cells[p] = cells[to] = cell;
            return to;
        }
    }

    /// <summary>Puts a caret at the end of every selected line.</summary>
    public void SplitSelections()
    {
        var carets = new List<Selection>();
        foreach (var (start, end) in _selections.Where(s => !s.IsEmpty).Select(s => s.Span))
        {
            for (var line = start.Line; line < end.Line; line++) carets.Add(Selection.At(new(line, Buffer[line].Length)));
            if (end.Column > 0) carets.Add(Selection.At(end));
        }
        if (carets.Count is > 0 and <= MostCarets) Select(Selections.Of(carets, 0), reveal: false);
    }

    /// <summary>Makes the block selection larger or smaller, or starts one at the main selection.</summary>
    public void ExtendBox(int rows, int cells)
    {
        var box = _run as Box ?? new(Rows.RowOf(Selection.Anchor), CellOf(Selection.Anchor), Rows.RowOf(Caret), CellOf(Caret));
        var widest = 0;
        for (var row = Math.Min(box.FromRow, box.ToRow); row <= Math.Max(box.FromRow, box.ToRow); row++)
            if (Rows[row] >= 0) widest = Math.Max(widest, CellOf(EndOfRow(row)));
        var cell = cells > 0 ? Math.Max(box.ToCell, Math.Min(box.ToCell + cells, widest)) : Math.Max(0, box.ToCell + cells);
        SelectBox(box with { ToRow = Math.Clamp(box.ToRow + rows, 0, Rows.Count - 1), ToCell = cell });
    }

    public void ExtendBoxByPage(int direction) => ExtendBox(direction * RowsOfPage, 0);

    void SelectBox(Box box)
    {
        var (inside, ends) = (new List<Selection>(), new List<Selection>());
        var step = box.ToRow < box.FromRow ? -1 : 1;
        for (var row = box.FromRow; row != box.ToRow + step; row += step)
        {
            if (Rows[row] < 0) continue;
            var end = EndOfRow(row);
            ends.Add(Selection.At(end));
            var isTooShort = box.FromCell != box.ToCell && CellOf(end) < Math.Min(box.FromCell, box.ToCell);
            if (!isTooShort) inside.Add(new(PositionIn(row, step, box.FromCell, nearest: true), PositionIn(row, step, box.ToCell, nearest: true)));
        }
        var selections = inside.Count > 0 ? inside : ends;
        if (selections.Count is 0 or > MostCarets) return;
        Select(Selections.Of(selections, 0), reveal: false, run: box);
        Reveal(selections[^1]);
    }

    Position EndOfRow(int row) => PositionIn(row, 1, int.MaxValue);

    public CopiedText Copied
    {
        get
        {
            var hasOnlyCarets = _selections.All(s => s.IsEmpty);
            var pieces = new List<string>();
            var last = -1;
            foreach (var selection in _selections)
            {
                var line = selection.Span.Start.Line;
                if (!selection.IsEmpty) pieces.Add(Buffer.GetText(selection.Span));
                else if (line != last) pieces.Add(Buffer[line]);
                last = line;
            }
            return hasOnlyCarets ? new(string.Concat(pieces.Select(line => line + "\n")), IsLine: pieces.Count == 1)
                : new(string.Join('\n', pieces), pieces.Count > 1 ? pieces : null);
        }
    }

    public void Paste(string text) => Edit((buffer, selections) =>
    {
        var copied = Clipboard.Recall(TextBuffer.WithLineFeeds(text));
        var pieces = copied.Pieces?.Count == selections.Count ? copied.Pieces : selections.Count > 1 && !copied.IsLine ? LineEach() : null;
        return buffer.EditEach(selections, (s, i) =>
        {
            if (!copied.IsLine || !s.IsEmpty) return Selection.At(buffer.Replace(s.Span, pieces is null ? copied.Text : pieces[i]));
            buffer.Replace(TextSpan.At(s.Caret with { Column = 0 }), copied.Text);
            return Selection.At(s.Caret with { Line = s.Caret.Line + 1 });
        });

        IReadOnlyList<string>? LineEach()
        {
            var lines = (copied.Text.EndsWith('\n') ? copied.Text[..^1] : copied.Text).Split('\n');
            return lines.Length == selections.Count ? lines : null;
        }
    });

    /// <summary>Draws the selections besides the main one, and the carets that the terminal does not show, over a row that is drawn already.</summary>
    void RenderOthers(CellBuffer buffer, int y, int row, bool focused, int x0, int width)
    {
        var (line, start, end) = (Rows[row], Rows.StartOf(row), Rows.EndOf(row));
        var text = Buffer[line];
        var terminalCaret = ShownCaret;
        var next = _selections.IndexFrom(new(line, start));
        var walker = new CellText.Walker(text.AsSpan(start..(end ?? text.Length)), TabSize);
        for (var isText = true; isText;)
        {
            isText = walker.MoveNext();
            // The line break has a cell too.
            if (!isText && end is not null) return;
            var at = new Position(line, start + (isText ? walker.Column : walker.EndColumn));
            var from = (isText ? walker.Cell : walker.EndCell) - _leftCell;
            while (next < _selections.Count && _selections[next].Span.End < at) next++;
            if (from >= width || next == _selections.Count || _selections[next].Span.Start.Line > line) return;
            var (isSelected, hasCaret) = (false, false);
            for (var i = next; i < _selections.Count && _selections[i] is var selection && selection.Span.Start <= at; i++)
            {
                isSelected |= i != _selections.MainIndex && at < selection.Span.End;
                hasCaret |= focused && selection.Caret == at && at != terminalCaret;
            }
            if (!isSelected && !hasCaret) continue;
            for (var x = Math.Max(from, 0); x < Math.Min(from + (isText ? walker.Width : 1), width); x++)
            {
                var style = buffer.GetCell(x0 + x, y).Style;
                if (isSelected) style = Palette.Select(style);
                buffer.OverlayCellStyle(x0 + x, y, hasCaret ? style | TextStyle.Invert : style);
            }
        }
    }
}
