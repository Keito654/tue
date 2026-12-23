namespace CsTtt.Text;

/// <summary>Which buffer line each row of a view shows. Rows and lines differ when lines are folded or a diff adds spacer rows.</summary>
public sealed class RowMap
{
    /// <summary>A blank row that keeps two sides of a diff level.</summary>
    public const int Filler = -1;

    readonly int[]? _lineOfRow;
    readonly int[]? _rowOfLine;

    RowMap(int lines) => Count = lines;

    RowMap(int[] lineOfRow, int lines)
    {
        _lineOfRow = lineOfRow;
        Count = lineOfRow.Length;
        _rowOfLine = new int[lines];
        var line = 0;
        for (var row = 0; row < lineOfRow.Length; row++)
        {
            if (lineOfRow[row] < 0) continue;
            // Hidden lines report the row of the visible line above them.
            for (; line < lineOfRow[row]; line++) _rowOfLine[line] = Math.Max(0, LastLineRow(row - 1));
            _rowOfLine[line++] = row;
        }
        for (var last = Math.Max(0, LastLineRow(lineOfRow.Length - 1)); line < lines; line++) _rowOfLine[line] = last;
    }

    int LastLineRow(int row)
    {
        while (row >= 0 && _lineOfRow![row] < 0) row--;
        return row;
    }

    public int Count { get; }

    /// <summary>A row standing for hidden unchanged lines, such as "⋯ 12 lines ⋯". Tells gaps apart by <paramref name="id"/>.</summary>
    public static int Gap(int id) => -2 - id;
    public static int? GapId(int rowValue) => rowValue <= -2 ? -2 - rowValue : null;

    /// <summary>The line shown on a row, <see cref="Filler"/>, or a <see cref="Gap"/>.</summary>
    public int this[int row] => _lineOfRow is null ? row : _lineOfRow[row];
    public int RowOf(int line) => _rowOfLine is null ? line : _rowOfLine[line];

    /// <summary>The line nearest to a row, for carets that must not rest on spacer rows.</summary>
    public int NearestLine(int row, int direction)
    {
        row = Math.Clamp(row, 0, Count - 1);
        for (var at = row; at >= 0 && at < Count; at += direction < 0 ? -1 : 1) if (this[at] >= 0) return this[at];
        for (var at = row; at >= 0 && at < Count; at += direction < 0 ? 1 : -1) if (this[at] >= 0) return this[at];
        return 0;
    }

    public static RowMap Plain(int lines) => new(lines);

    /// <param name="lineOfRow">A line index, <see cref="Filler"/> or <see cref="Gap"/> for each row. Lines must ascend.</param>
    public static RowMap From(int[] lineOfRow, int lines) => new(lineOfRow, lines);

    public static RowMap Folded(FoldSet folds, int lines)
    {
        if (folds.IsEmpty) return Plain(lines);
        var rows = new List<int>(lines);
        for (var line = 0; line < lines; line++)
        {
            rows.Add(line);
            if (folds.EndOf(line) is { } end) line = Math.Min(end, lines - 1);
        }
        return new([.. rows], lines);
    }
}
