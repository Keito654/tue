using System.Text;
using Tue.Text;

namespace Tue.Markdown;

public enum ColumnAlign { None, Left, Center, Right }

public readonly record struct TableBlock(
    int StartLine,
    int EndLine,
    string Prefix,
    ColumnAlign[] Alignments,
    IReadOnlyList<string[]> Rows);

public static class MarkdownTable
{
    readonly record struct CellSpan(int RawStart, int RawEnd, int TrimStart, int TrimEnd, string Text);

    public static IReadOnlyList<TableBlock> FindAll(IReadOnlyList<string> lines)
    {
        var nonProse = MarkdownEdits.NonProseLines(lines);
        var tables = new List<TableBlock>();
        var i = 0;
        while (i + 1 < lines.Count)
        {
            if (nonProse[i] || nonProse[i + 1]) { i++; continue; }
            if (TryParseTable(lines, nonProse, i, out var table))
            {
                tables.Add(table);
                i = table.EndLine + 1;
            }
            else i++;
        }
        return tables;
    }

    public static TableBlock? FindAt(IReadOnlyList<string> lines, int line)
    {
        if (line < 0 || line >= lines.Count) return null;
        foreach (var table in FindAll(lines))
        {
            if (line >= table.StartLine && line <= table.EndLine) return table;
            if (table.StartLine > line) break;
        }
        return null;
    }

    public static string[] Format(TableBlock table, Func<string, int> widthOf)
        => FormatWithStarts(table, widthOf, out _);

    public static (Selections Selections, bool Changed) FormatDocument(TextBuffer buffer, Selections selections, Func<string, int> widthOf)
        => FormatTables(buffer, selections, FindAll(buffer.Lines), widthOf);

    public static (Selections Selections, bool Changed) FormatRange(TextBuffer buffer, Selections selections, Func<string, int> widthOf)
    {
        var tables = SelectOverlapping(FindAll(buffer.Lines), selections);
        return FormatTables(buffer, selections, tables, widthOf);
    }

    public static (Selections Selections, bool Changed, bool Found) FormatAtSelection(TextBuffer buffer, Selections selections, Func<string, int> widthOf)
    {
        var tables = SelectOverlapping(FindAll(buffer.Lines), selections);
        if (tables.Count == 0) return (selections, false, false);
        var (next, changed) = FormatTables(buffer, selections, tables, widthOf);
        return (next, changed, true);
    }

    static List<TableBlock> SelectOverlapping(IReadOnlyList<TableBlock> all, Selections selections)
    {
        var result = new List<TableBlock>();
        foreach (var table in all)
        {
            foreach (var s in selections)
            {
                var (first, last) = s.Lines;
                if (table.EndLine >= first && table.StartLine <= last) { result.Add(table); break; }
            }
        }
        return result;
    }

    static (Selections Selections, bool Changed) FormatTables(TextBuffer buffer, Selections selections, IReadOnlyList<TableBlock> tables, Func<string, int> widthOf)
    {
        var pending = new List<(TableBlock Table, string[] Lines, int[][] CellStarts, List<CellSpan>[] OldCells)>();
        foreach (var table in tables)
        {
            var formatted = FormatWithStarts(table, widthOf, out var cellStarts);
            if (formatted.Length == 0) continue;

            var differs = false;
            for (var k = 0; k < formatted.Length; k++)
                if (buffer[table.StartLine + k] != formatted[k]) { differs = true; break; }
            if (!differs) continue;

            var oldCells = new List<CellSpan>[formatted.Length];
            for (var k = 0; k < formatted.Length; k++)
            {
                var oldLine = buffer[table.StartLine + k];
                var qLen = MarkdownEdits.QuotePrefixLength(oldLine);
                oldCells[k] = SplitCells(oldLine, qLen);
            }
            pending.Add((table, formatted, cellStarts, oldCells));
        }

        if (pending.Count == 0) return (selections, false);

        var lineMap = new Dictionary<int, (string Prefix, List<CellSpan> OldCells, int[] NewStarts, string NewLine)>();
        foreach (var (table, lines, cellStarts, oldCells) in pending)
            for (var k = 0; k < lines.Length; k++)
                lineMap[table.StartLine + k] = (table.Prefix, oldCells[k], cellStarts[k], lines[k]);

        var next = buffer.Edit(selections, () =>
        {
            for (var i = pending.Count - 1; i >= 0; i--)
            {
                var (table, lines, _, _) = pending[i];
                for (var k = 0; k < lines.Length; k++)
                {
                    var line = table.StartLine + k;
                    if (buffer[line] != lines[k])
                        buffer.Replace(new(new(line, 0), new(line, buffer[line].Length)), lines[k]);
                }
            }
            return selections.Map(s => new(MapPosition(s.Anchor, lineMap), MapPosition(s.Caret, lineMap)));
        });
        return (next, true);
    }

    static Position MapPosition(Position p, Dictionary<int, (string Prefix, List<CellSpan> OldCells, int[] NewStarts, string NewLine)> lineMap)
    {
        if (!lineMap.TryGetValue(p.Line, out var info)) return p;
        var (prefix, oldCells, newStarts, newLine) = info;
        if (p.Column <= prefix.Length) return p with { Column = Math.Min(p.Column, newLine.Length) };
        if (oldCells.Count == 0) return p with { Column = Math.Min(p.Column, newLine.Length) };

        for (var c = 0; c < oldCells.Count && c < newStarts.Length; c++)
        {
            var cell = oldCells[c];
            if (p.Column < cell.RawStart)
                return p with { Column = Math.Min(prefix.Length, newLine.Length) };
            if (p.Column <= cell.RawEnd)
            {
                var textLen = cell.TrimEnd - cell.TrimStart;
                var offset = p.Column <= cell.TrimStart ? 0 : Math.Min(p.Column - cell.TrimStart, textLen);
                return p with { Column = Math.Clamp(newStarts[c] + offset, 0, newLine.Length) };
            }
        }
        return p with { Column = newLine.Length };
    }

    static bool TryParseTable(IReadOnlyList<string> lines, bool[] nonProse, int start, out TableBlock table)
    {
        table = default;
        var headerLine = lines[start];
        var headerQuoteLen = MarkdownEdits.QuotePrefixLength(headerLine);
        var quoteDepth = MarkdownEdits.CountQuotes(headerLine.AsSpan(0, headerQuoteLen));
        if (!IsTableRowCandidate(headerLine, headerQuoteLen)) return false;
        var headerCells = SplitCells(headerLine, headerQuoteLen);
        if (headerCells.Count == 0) return false;

        var delimLine = lines[start + 1];
        var delimQuoteLen = MarkdownEdits.QuotePrefixLength(delimLine);
        if (MarkdownEdits.CountQuotes(delimLine.AsSpan(0, delimQuoteLen)) != quoteDepth) return false;
        var delimCells = SplitCells(delimLine, delimQuoteLen);
        if (delimCells.Count == 0) return false;

        var alignments = new List<ColumnAlign>(delimCells.Count);
        foreach (var cell in delimCells)
        {
            if (!TryParseAlign(cell.Text, out var align)) return false;
            alignments.Add(align);
        }

        var indentEnd = headerQuoteLen;
        while (indentEnd < headerLine.Length && headerLine[indentEnd] is ' ' or '\t') indentEnd++;
        var prefix = headerLine[..indentEnd];

        var rawRows = new List<List<CellSpan>> { headerCells };
        var colCount = Math.Max(headerCells.Count, alignments.Count);
        var end = start + 1;

        for (var line = start + 2; line < lines.Count; line++)
        {
            if (nonProse[line]) break;
            var text = lines[line];
            var qLen = MarkdownEdits.QuotePrefixLength(text);
            if (MarkdownEdits.CountQuotes(text.AsSpan(0, qLen)) != quoteDepth) break;
            if (!IsTableRowCandidate(text, qLen)) break;
            var cells = SplitCells(text, qLen);
            if (cells.Count == 0) break;
            if (cells.Count > colCount) colCount = cells.Count;
            rawRows.Add(cells);
            end = line;
        }

        var paddedAligns = new ColumnAlign[colCount];
        for (var c = 0; c < alignments.Count; c++) paddedAligns[c] = alignments[c];

        var rows = new string[rawRows.Count][];
        for (var r = 0; r < rawRows.Count; r++)
        {
            var row = new string[colCount];
            var src = rawRows[r];
            for (var c = 0; c < colCount; c++) row[c] = c < src.Count ? src[c].Text : "";
            rows[r] = row;
        }

        table = new(start, end, prefix, paddedAligns, rows);
        return true;
    }

    static bool IsTableRowCandidate(string line, int quoteLen)
    {
        var content = line.AsSpan(quoteLen);
        if (content.IsWhiteSpace()) return false;
        if (MarkdownEdits.TryParseHeading(line, quoteLen, out _, out _, out _)) return false;
        if (ListLine.TryParse(line, out _)) return false;
        if (MarkdownEdits.IsThematicBreakLine(content)) return false;
        return true;
    }

    static List<CellSpan> SplitCells(string line, int startOffset)
    {
        var span = line.AsSpan();
        var pipes = new List<int>();
        var i = startOffset;
        while (i < span.Length)
        {
            var c = span[i];
            if (c == '`')
            {
                var ticks = 0;
                while (i + ticks < span.Length && span[i + ticks] == '`') ticks++;
                if (!IsEscaped(span, i, startOffset))
                {
                    var close = FindClosingBackticks(span, i + ticks, ticks);
                    if (close >= 0) { i = close; continue; }
                }
                i += ticks;
                continue;
            }
            if (c == '|' && !IsEscaped(span, i, startOffset)) pipes.Add(i);
            i++;
        }
        if (pipes.Count == 0) return [];

        var firstNonSpace = startOffset;
        while (firstNonSpace < span.Length && span[firstNonSpace] is ' ' or '\t') firstNonSpace++;
        var lastNonSpace = span.Length;
        while (lastNonSpace > firstNonSpace && span[lastNonSpace - 1] is ' ' or '\t') lastNonSpace--;

        if (pipes.Count == 1 && pipes[0] == firstNonSpace && pipes[0] == lastNonSpace - 1) return [];

        var hasLeading = pipes[0] == firstNonSpace;
        var hasTrailing = pipes[^1] == lastNonSpace - 1;

        var cells = new List<CellSpan>(pipes.Count + 1);
        var segStart = hasLeading ? pipes[0] + 1 : firstNonSpace;
        var firstPipe = hasLeading ? 1 : 0;
        var lastPipe = hasTrailing ? pipes.Count - 1 : pipes.Count;

        for (var p = firstPipe; p < lastPipe; p++)
        {
            AddCell(cells, line, segStart, pipes[p]);
            segStart = pipes[p] + 1;
        }
        AddCell(cells, line, segStart, hasTrailing ? pipes[^1] : lastNonSpace);

        return cells;

        static void AddCell(List<CellSpan> list, string src, int rawStart, int rawEnd)
        {
            var trimStart = rawStart;
            while (trimStart < rawEnd && src[trimStart] is ' ' or '\t') trimStart++;
            var trimEnd = rawEnd;
            while (trimEnd > trimStart && src[trimEnd - 1] is ' ' or '\t') trimEnd--;
            list.Add(new(rawStart, rawEnd, trimStart, trimEnd, trimStart < trimEnd ? src[trimStart..trimEnd] : ""));
        }
    }

    static bool IsEscaped(ReadOnlySpan<char> span, int index, int startOffset)
    {
        var slashes = 0;
        for (var i = index - 1; i >= startOffset && span[i] == '\\'; i--) slashes++;
        return slashes % 2 == 1;
    }

    static int FindClosingBackticks(ReadOnlySpan<char> span, int from, int tickCount)
    {
        var i = from;
        while (i < span.Length)
        {
            if (span[i] != '`') { i++; continue; }
            var start = i;
            while (i < span.Length && span[i] == '`') i++;
            if (i - start == tickCount) return i;
        }
        return -1;
    }

    static bool TryParseAlign(ReadOnlySpan<char> cell, out ColumnAlign align)
    {
        align = ColumnAlign.None;
        if (cell.Length == 0) return false;
        var left = cell[0] == ':';
        var right = cell.Length > 1 && cell[^1] == ':';
        var start = left ? 1 : 0;
        var end = right ? cell.Length - 1 : cell.Length;
        if (end <= start) return false;
        for (var i = start; i < end; i++) if (cell[i] != '-') return false;
        align = (left, right) switch
        {
            (true, true) => ColumnAlign.Center,
            (true, false) => ColumnAlign.Left,
            (false, true) => ColumnAlign.Right,
            _ => ColumnAlign.None,
        };
        return true;
    }

    static int[] ComputeWidths(TableBlock table, int colCount, Func<string, int> widthOf)
    {
        var widths = new int[colCount];
        Array.Fill(widths, 3);
        foreach (var row in table.Rows)
        {
            for (var c = 0; c < row.Length; c++)
            {
                var w = widthOf(row[c]);
                if (w > widths[c]) widths[c] = w;
            }
        }
        return widths;
    }

    static string FormatRow(string prefix, string[] row, ColumnAlign[] alignments, int[] widths, Func<string, int> widthOf, out int[] cellStarts)
    {
        cellStarts = new int[widths.Length];
        var sb = new StringBuilder(prefix.Length + widths.Length * 8);
        sb.Append(prefix).Append('|');
        for (var c = 0; c < widths.Length; c++)
        {
            var cell = c < row.Length ? row[c] : "";
            var align = c < alignments.Length ? alignments[c] : ColumnAlign.None;
            var free = Math.Max(0, widths[c] - widthOf(cell));
            var left = align switch { ColumnAlign.Right => free, ColumnAlign.Center => free / 2, _ => 0 };
            var right = free - left;
            sb.Append(' ');
            if (left > 0) sb.Append(' ', left);
            cellStarts[c] = sb.Length;
            sb.Append(cell);
            if (right > 0) sb.Append(' ', right);
            sb.Append(" |");
        }
        return sb.ToString();
    }

    static string[] FormatWithStarts(TableBlock table, Func<string, int> widthOf, out int[][] cellStarts)
    {
        var colCount = table.Alignments.Length;
        foreach (var row in table.Rows)
            if (row.Length > colCount) colCount = row.Length;
        if (colCount == 0 || table.Rows.Count == 0)
        {
            cellStarts = [];
            return [];
        }

        var widths = ComputeWidths(table, colCount, widthOf);
        var formatted = new string[table.Rows.Count + 1];
        cellStarts = new int[table.Rows.Count + 1][];
        formatted[0] = FormatRow(table.Prefix, table.Rows[0], table.Alignments, widths, widthOf, out cellStarts[0]);
        formatted[1] = FormatDelimiter(table.Prefix, table.Alignments, widths, out cellStarts[1]);
        for (var r = 1; r < table.Rows.Count; r++)
            formatted[r + 1] = FormatRow(table.Prefix, table.Rows[r], table.Alignments, widths, widthOf, out cellStarts[r + 1]);
        return formatted;
    }

    static string FormatDelimiter(string prefix, ColumnAlign[] alignments, int[] widths, out int[] cellStarts)
    {
        cellStarts = new int[widths.Length];
        var sb = new StringBuilder(prefix.Length + widths.Length * 8);
        sb.Append(prefix).Append('|');
        for (var c = 0; c < widths.Length; c++)
        {
            var align = c < alignments.Length ? alignments[c] : ColumnAlign.None;
            var w = widths[c];
            sb.Append(' ');
            cellStarts[c] = sb.Length;
            switch (align)
            {
                case ColumnAlign.Left: sb.Append(':').Append('-', w - 1); break;
                case ColumnAlign.Right: sb.Append('-', w - 1).Append(':'); break;
                case ColumnAlign.Center: sb.Append(':').Append('-', w - 2).Append(':'); break;
                default: sb.Append('-', w); break;
            }
            sb.Append(" |");
        }
        return sb.ToString();
    }
}
