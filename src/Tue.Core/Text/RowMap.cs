namespace Tue.Text;

public sealed class RowMap
{
    /// <summary>A blank row that keeps two sides of a diff level.</summary>
    public const int Filler = -1;

    readonly int[]? _lineOfRow;
    readonly int[]? _rowOfLine;
    readonly int[]? _startOfRow;

    RowMap(int lines) => Count = lines;

    RowMap(int[] lineOfRow, int lines, int[]? startOfRow = null)
    {
        (_lineOfRow, _startOfRow) = (lineOfRow, startOfRow);
        Count = lineOfRow.Length;
        _rowOfLine = new int[lines];
        var line = 0;
        for (var row = 0; row < lineOfRow.Length; row++)
        {
            if (lineOfRow[row] < 0 || StartOf(row) > 0) continue;
            Hide(lineOfRow[row], row - 1);
            _rowOfLine[line++] = row;
        }
        Hide(lines, lineOfRow.Length - 1);

        void Hide(int end, int above)
        {
            if (line >= end) return;
            while (above > 0 && lineOfRow[above] < 0 && GapId(lineOfRow[above]) is null) above--;
            for (; line < end; line++) _rowOfLine[line] = Math.Max(0, above);
        }
    }

    public int Count { get; }

    /// <summary>A row standing for hidden unchanged lines, such as "⋯ 12 lines ⋯". Tells gaps apart by <paramref name="id"/>.</summary>
    public static int Gap(int id) => -2 - id;
    public static int? GapId(int rowValue) => rowValue is <= -2 and > RemovedBase ? -2 - rowValue : null;

    /// <summary>A row showing a line of the old text above the lines that replaced it.</summary>
    public static int Removed(int oldLine) => RemovedBase - oldLine;
    public static int? RemovedLine(int rowValue) => rowValue <= RemovedBase ? RemovedBase - rowValue : null;
    const int RemovedBase = int.MinValue / 2;

    /// <summary>The line shown on a row, <see cref="Filler"/>, <see cref="Gap"/> or <see cref="Removed"/>.</summary>
    public int this[int row] => _lineOfRow is null ? row : _lineOfRow[row];
    /// <summary>A line after the last one here, which the view hides, counts as the last.</summary>
    public int RowOf(int line) => _rowOfLine is null ? Math.Min(line, Count - 1) : _rowOfLine[Math.Min(line, _rowOfLine.Length - 1)];

    /// <summary>The row that shows a column. A column where a row starts belongs to that row, not to the end of the one above.</summary>
    public int RowOf(Position p)
    {
        var row = RowOf(p.Line);
        while (EndOf(row) <= p.Column) row++;
        return row;
    }

    /// <summary>The first column on a row, which is above 0 where a wrapped line continues.</summary>
    public int StartOf(int row) => _startOfRow is null ? 0 : _startOfRow[row];

    /// <summary>The column after a row whose line continues on the next one, or null for the last row of a line.</summary>
    public int? EndOf(int row) => row + 1 < Count && StartOf(row + 1) is > 0 and var end ? end : null;

    /// <summary>The last of the rows that show what starts on a row.</summary>
    public int LastRowOf(int row)
    {
        while (EndOf(row) is not null) row++;
        return row;
    }

    public bool HasSameBreaks(int line, ReadOnlySpan<int> breaks)
    {
        if (line < 0 || (_rowOfLine is not null && line >= _rowOfLine.Length)) return false;
        var row = RowOf(line);
        if (row >= Count || this[row] != line || StartOf(row) != 0) return false;
        var r = row + 1;
        var i = 0;
        while (r < Count && StartOf(r) > 0)
        {
            if (i >= breaks.Length || StartOf(r) != breaks[i]) return false;
            r++;
            i++;
        }
        return i == breaks.Length;
    }

    public bool TryCopyBreaks(int oldLine, int newLine, List<int> rows, List<int> starts)
    {
        if (_startOfRow is null || oldLine < 0 || (_rowOfLine is not null && oldLine >= _rowOfLine.Length)) return false;
        var row = RowOf(oldLine);
        if (row >= Count || this[row] != oldLine || _startOfRow[row] != 0) return false;
        rows.Add(newLine);
        starts.Add(0);
        for (var r = row + 1; r < Count && _startOfRow[r] > 0; r++)
        {
            rows.Add(newLine);
            starts.Add(_startOfRow[r]);
        }
        return true;
    }

    /// <summary>The line nearest to a row, for carets that must not rest on spacer rows. A gap counts as its first hidden line.</summary>
    public int NearestLine(int row, int direction)
    {
        row = Math.Clamp(row, 0, Count - 1);
        for (var at = row; at >= 0 && at < Count; at += direction < 0 ? -1 : 1) if (LineAt(at) is { } line) return line;
        for (var at = row; at >= 0 && at < Count; at += direction < 0 ? 1 : -1) if (LineAt(at) is { } line) return line;
        return 0;
    }

    int? LineAt(int row)
    {
        if (this[row] >= 0) return this[row];
        if (GapId(this[row]) is null) return null;
        var above = row - 1;
        while (above >= 0 && this[above] < 0) above--;
        var hidden = above < 0 ? 0 : this[above] + 1;
        return hidden < _rowOfLine!.Length && _rowOfLine[hidden] == row ? hidden : null;
    }

    public static RowMap Plain(int lines) => new(lines);

    /// <param name="lineOfRow">The value of each row. Lines must ascend.</param>
    /// <param name="startOfRow">The columns where the rows start, which are above 0 where a line continues. Null when none does.</param>
    public static RowMap From(int[] lineOfRow, int lines, int[]? startOfRow = null) => new(lineOfRow, lines, startOfRow);

    /// <param name="breaks">The columns where a line continues on another row, in ascending order. Null keeps every line on one row.</param>
    public static RowMap Folded(FoldSet folds, int lines, Func<int, int[]>? breaks = null)
    {
        if (folds.IsEmpty && breaks is null) return Plain(lines);
        var rows = new List<int>(lines);
        var starts = breaks is null ? null : new List<int>(lines);
        for (var line = 0; line < lines; line++)
        {
            rows.Add(line);
            if (starts is not null)
            {
                starts.Add(0);
                foreach (var start in breaks!(line)) { rows.Add(line); starts.Add(start); }
            }
            if (folds.EndOf(line) is { } end) line = Math.Min(end, lines - 1);
        }
        return new([.. rows], lines, starts is null ? null : [.. starts]);
    }

    public static RowMap Folded(FoldSet folds, int lines, Action<int, List<int>, List<int>> appendLine)
    {
        var rows = new List<int>(lines);
        var starts = new List<int>(lines);
        for (var line = 0; line < lines; line++)
        {
            appendLine(line, rows, starts);
            if (folds.EndOf(line) is { } end) line = Math.Min(end, lines - 1);
        }
        return new([.. rows], lines, [.. starts]);
    }
}
