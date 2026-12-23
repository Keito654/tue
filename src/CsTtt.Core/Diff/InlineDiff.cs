using System.Globalization;
using CsTtt.Text;

namespace CsTtt.Diff;

/// <summary>Finds the parts of a line that changed, in units a reader sees as words.</summary>
public static class InlineDiff
{
    const int MaxLength = 2000;

    /// <summary>Changed columns of both lines. Empty when the lines have too little in common to be worth comparing.</summary>
    public static (List<(int Start, int End)> Old, List<(int Start, int End)> New) Compute(string old, string @new)
    {
        if (old.Length is 0 or > MaxLength || @new.Length is 0 or > MaxLength) return ([], []);
        var (oldStarts, newStarts) = (Split(old), Split(@new));
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        int[] Number(string line, List<int> starts) => [.. Enumerable.Range(0, starts.Count - 1).Select(i =>
        {
            var word = line[starts[i]..starts[i + 1]];
            if (!ids.TryGetValue(word, out var id)) ids.Add(word, id = ids.Count);
            return id;
        })];

        var (oldParts, newParts) = (new List<(int, int)>(), new List<(int, int)>());
        var changed = 0;
        foreach (var hunk in LineDiff.Compute(Number(old, oldStarts), Number(@new, newStarts)))
        {
            var (a, aEnd, b, bEnd) = Trim(old, oldStarts[hunk.OldStart], oldStarts[hunk.OldEnd], @new, newStarts[hunk.NewStart], newStarts[hunk.NewEnd]);
            if (aEnd > a) oldParts.Add((a, aEnd));
            if (bEnd > b) newParts.Add((b, bEnd));
            changed += aEnd - a + bEnd - b;
        }
        return changed * 5 > (old.Length + @new.Length) * 4 ? ([], []) : (oldParts, newParts);
    }

    /// <summary>Where each word starts, and the end of the line. Blanks and symbols stand alone.</summary>
    static List<int> Split(string line)
    {
        var starts = new List<int> { 0 };
        for (var at = 0; at < line.Length; starts.Add(at))
            at = char.IsWhiteSpace(line[at]) || char.IsPunctuation(line[at]) || char.IsSymbol(line[at]) ? at + StringInfo.GetNextTextElementLength(line, at) : Words.Next(line, at);
        return starts;
    }

    /// <summary>Japanese has no blanks between words, so a run of kana or kanji is narrowed to the characters that differ.</summary>
    static (int, int, int, int) Trim(string old, int a, int aEnd, string @new, int b, int bEnd)
    {
        while (a < aEnd && b < bEnd && StringInfo.GetNextTextElementLength(old, a) is var length && IsJapanese(old[a])
            && length == StringInfo.GetNextTextElementLength(@new, b) && a + length <= aEnd && b + length <= bEnd && string.CompareOrdinal(old, a, @new, b, length) == 0)
            (a, b) = (a + length, b + length);
        // A combining mark never starts a match from the right, because its base character is compared with it.
        while (a < aEnd && b < bEnd && old[aEnd - 1] == @new[bEnd - 1] && IsJapanese(old[aEnd - 1]) && !IsMark(old[aEnd - 1])) (aEnd, bEnd) = (aEnd - 1, bEnd - 1);
        return (a, aEnd, b, bEnd);
    }

    static bool IsJapanese(char c) => c is >= '\u3041' and <= '\u9FFF' or >= '\uFF66' and <= '\uFF9F';
    static bool IsMark(char c) => c is '\u3099' or '\u309A' or '\uFF9E' or '\uFF9F';
}
