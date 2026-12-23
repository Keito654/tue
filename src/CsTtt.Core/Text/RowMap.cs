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
            Hide(lineOfRow[row], row - 1);
            _rowOfLine[line++] = row;
        }
        Hide(lines, lineOfRow.Length - 1);

        // Hidden lines report the gap that stands for them, or else the visible line above them.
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
    public int RowOf(int line) => _rowOfLine is null ? line : _rowOfLine[line];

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
