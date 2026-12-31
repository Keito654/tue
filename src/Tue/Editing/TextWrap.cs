namespace Tue.Editing;

readonly record struct Wrap(int Cells, int TabSize, bool InsideWords, int Beside = 0);

static class TextWrap
{
    const string NeverFirst = "、。，．・：；？！」』）］｝】〕〉》”’…‥ーｰ々ゝゞヽヾ〜～ぁぃぅぇぉっゃゅょゎァィゥェォッャュョヮヵヶｧｨｩｪｫｬｭｮｯﾞﾟ｡､｣･!),.:;?]}";
    const string NeverLast = "「『（［｛【〔〈《“‘｢([{";

    public static IEnumerable<string> Lines(string text, int cells)
    {
        text = text.ReplaceLineEndings("\n").Replace("\t", "    ");
        return Rows(text, cells).Select(row => text[row.Start..row.End]);
    }

    /// <summary>The spaces at a break belong to no row.</summary>
    public static IEnumerable<(int Start, int End)> Rows(string text, int cells)
    {
        for (var start = 0; ;)
        {
            var end = RowEnd(text, start, cells, 4);
            yield return (start, start + text.AsSpan(start, end - start).TrimEnd().Length);
            while (end < text.Length && text[end] != '\n' && char.IsWhiteSpace(text[end])) end++;
            if (end == text.Length) yield break;
            start = text[end] == '\n' ? end + 1 : end;
        }
    }

    /// <summary>The cells before the rows that continue a line, so that they line up with its indentation. As in VS Code, a line without text has none, and neither has one whose indentation leaves no room for a full-width character.</summary>
    public static int Indent(string line, Wrap wrap)
    {
        var cells = 0;
        foreach (var c in line)
        {
            if (cells + 2 > wrap.Cells) return 0;
            if (c is not (' ' or '\t')) return cells;
            cells += c == '\t' ? wrap.TabSize - cells % wrap.TabSize : 1;
        }
        return 0;
    }

    public static int[] Breaks(string line, Wrap wrap)
    {
        var (cells, tabSize, _, _) = wrap;
        if (cells <= 0 || line.Length <= cells && !line.AsSpan().ContainsAnyExceptInRange(' ', '~')) return [];
        if (CellText.Width(line, tabSize) <= cells) return [];
        var indent = Indent(line, wrap);
        var end = RowEnd(line, 0, wrap, indent);
        if (end >= line.Length) return [];
        var next = RowEnd(line, end, wrap, indent);
        if (next >= line.Length) return [end];
        var breaks = new List<int> { end, next };
        for (end = RowEnd(line, next, wrap, indent); end < line.Length; end = RowEnd(line, end, wrap, indent)) breaks.Add(end);
        return [.. breaks];
    }

    public static void AppendBreaks(string line, Wrap wrap, int lineIndex, List<int> rows, List<int> starts)
    {
        var (cells, tabSize, _, _) = wrap;
        rows.Add(lineIndex);
        starts.Add(0);
        if (line.Length <= cells && !line.AsSpan().ContainsAnyExceptInRange(' ', '~')) return;
        if (CellText.Width(line, tabSize) <= cells) return;
        var indent = Indent(line, wrap);
        for (var end = RowEnd(line, 0, wrap, indent); end < line.Length; end = RowEnd(line, end, wrap, indent))
        {
            rows.Add(lineIndex);
            starts.Add(end);
        }
    }

    /// <summary>The first row never ends right after the indentation, because a long word gets no more room on the next one.</summary>
    static int RowEnd(string line, int start, Wrap wrap, int indent)
        => start > 0 ? RowEnd(line, start, wrap.Cells - indent, wrap.TabSize, wrap.InsideWords)
            : RowEnd(line, 0, wrap.Cells, wrap.TabSize, wrap.InsideWords, indent > 0 ? line.AsSpan().IndexOfAnyExcept(' ', '\t') : 0);

    static int RowEnd(string text, int start, int cells, int tabSize, bool insideWords = false, int textStart = 0)
    {
        var walker = new CellText.Walker(text.AsSpan(start), tabSize);
        var lastBreak = start;
        while (walker.MoveNext())
        {
            var at = start + walker.Column;
            if (text[at] == '\n') return at;
            if (at == start) continue;
            if (!insideWords && at > textStart && CanBreak(text[at - 1], text[at])) lastBreak = at;
            if (walker.Cell + walker.Width <= cells) continue;
            if (insideWords) return at;
            // One space may hang over the edge, so that the next row starts with a word.
            var next = start + walker.EndColumn;
            return text[at] == ' ' && next < text.Length ? next : lastBreak > start ? lastBreak : at;
        }
        return text.Length;
    }

    static bool CanBreak(char before, char after)
        => before is ' ' or '\t' || after is ' ' or '\t' || (IsJapanese(before) || IsJapanese(after)) && !NeverFirst.Contains(after) && !NeverLast.Contains(before);

    /// <summary>Whether a character belongs to a script without spaces between words. Halves of a pair count, because kanji such as 𠮟 are pairs.</summary>
    public static bool IsJapanese(char c) => c is >= '\u3000' and <= '\u9FFF' or >= '\uFF00' and <= '\uFF9F' || char.IsSurrogate(c);
}
