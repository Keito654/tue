namespace Tue.Editing;

/// <summary>How lines continue on more rows. The default keeps them on one.</summary>
/// <param name="Beside">The cells of another view that has to stay level with this one.</param>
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

    public static int[] Breaks(string line, Wrap wrap)
    {
        var (cells, tabSize, inside, _) = wrap;
        if (cells <= 0 || line.Length <= cells && !line.AsSpan().ContainsAnyExceptInRange(' ', '~')) return [];
        if (CellText.Width(line, tabSize) <= cells) return [];
        var end = RowEnd(line, 0, cells, tabSize, inside);
        if (end >= line.Length) return [];
        var next = RowEnd(line, end, cells, tabSize, inside);
        if (next >= line.Length) return [end];
        var breaks = new List<int> { end, next };
        for (end = RowEnd(line, next, cells, tabSize, inside); end < line.Length; end = RowEnd(line, end, cells, tabSize, inside)) breaks.Add(end);
        return [.. breaks];
    }

    public static void AppendBreaks(string line, Wrap wrap, int lineIndex, List<int> rows, List<int> starts)
    {
        var (cells, tabSize, inside, _) = wrap;
        rows.Add(lineIndex);
        starts.Add(0);
        if (line.Length <= cells && !line.AsSpan().ContainsAnyExceptInRange(' ', '~')) return;
        if (CellText.Width(line, tabSize) <= cells) return;
        for (var end = RowEnd(line, 0, cells, tabSize, inside); end < line.Length; end = RowEnd(line, end, cells, tabSize, inside))
        {
            rows.Add(lineIndex);
            starts.Add(end);
        }
    }

    static int RowEnd(string text, int start, int cells, int tabSize, bool insideWords = false)
    {
        var walker = new CellText.Walker(text.AsSpan(start), tabSize);
        var lastBreak = start;
        while (walker.MoveNext())
        {
            var at = start + walker.Column;
            if (text[at] == '\n') return at;
            if (at == start) continue;
            if (!insideWords && CanBreak(text[at - 1], text[at])) lastBreak = at;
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
