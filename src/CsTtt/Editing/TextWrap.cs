namespace CsTtt.Editing;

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

    public static int[] Breaks(string line, int cells, int tabSize)
    {
        if (CellText.Width(line, tabSize) <= cells) return [];
        var breaks = new List<int>();
        for (var end = RowEnd(line, 0, cells, tabSize); end < line.Length; end = RowEnd(line, end, cells, tabSize)) breaks.Add(end);
        return [.. breaks];
    }

    static int RowEnd(string text, int start, int cells, int tabSize)
    {
        var walker = new CellText.Walker(text.AsSpan(start), tabSize);
        var lastBreak = start;
        while (walker.MoveNext())
        {
            var at = start + walker.Column;
            if (text[at] == '\n') return at;
            if (at == start) continue;
            if (CanBreak(text[at - 1], text[at])) lastBreak = at;
            if (walker.Cell + walker.Width <= cells) continue;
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
