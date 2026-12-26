using System.Globalization;
using System.Text;

namespace Tue.Text;

/// <summary>Word boundaries that also split Japanese text where the script changes, e.g. 「東京|へ|ドライブ」.</summary>
public static class Words
{
    enum Kind { Space, Word, Hiragana, Katakana, Han, Symbol, Mark }

    static Kind KindOf(Rune rune) => rune.Value switch
    {
        ' ' or '\t' or 0x3000 => Kind.Space,
        '_' => Kind.Word,
        >= 0x3041 and <= 0x309F => Kind.Hiragana,
        >= 0x30A0 and <= 0x30FF and not 0x30FB or >= 0xFF66 and <= 0xFF9F => Kind.Katakana,
        >= 0x4E00 and <= 0x9FFF or >= 0x3400 and <= 0x4DBF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x3FFFF or 0x3005 or 0x3006 => Kind.Han,
        _ when Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark => Kind.Mark,
        _ => Rune.IsLetterOrDigit(rune) ? Kind.Word : Kind.Symbol,
    };

    static (Kind Kind, int Length) After(string line, int column)
    {
        Rune.DecodeFromUtf16(line.AsSpan(column), out var rune, out var length);
        return (KindOf(rune), length);
    }

    static (Kind Kind, int Length) Before(string line, int column)
    {
        Rune.DecodeLastFromUtf16(line.AsSpan(0, column), out var rune, out var length);
        return (KindOf(rune), length);
    }

    /// <summary>End of the word after <paramref name="column"/>, skipping blanks first.</summary>
    public static int Next(string line, int column)
    {
        while (column < line.Length && After(line, column) is (Kind.Space, var blank)) column += blank;
        return column < line.Length ? RunEnd(line, column) : column;
    }

    /// <summary>Start of the word before <paramref name="column"/>, skipping blanks first.</summary>
    public static int Previous(string line, int column)
    {
        while (column > 0 && Before(line, column) is (Kind.Space, var blank)) column -= blank;
        return column > 0 ? RunStart(line, column) : column;
    }

    /// <summary>The run of one kind around <paramref name="column"/>, preferring the character after it.</summary>
    public static (int Start, int End) Around(string line, int column)
    {
        if (line.Length == 0) return (0, 0);
        if (column >= line.Length || After(line, column).Kind == Kind.Space && column > 0 && Before(line, column).Kind != Kind.Space)
            column -= Before(line, column).Length;
        return (RunStart(line, column + After(line, column).Length), RunEnd(line, column));
    }

    /// <summary>The word that <paramref name="column"/> is in or next to, preferring the one after it. Null at blanks and symbols.</summary>
    public static (int Start, int End)? At(string line, int column)
    {
        if (column < line.Length && After(line, column).Kind is not (Kind.Space or Kind.Symbol)) return Around(line, column);
        return column > 0 && Before(line, column) is (not (Kind.Space or Kind.Symbol), var length) ? Around(line, column - length) : null;
    }

    /// <summary>The part of a name such as fooBar or foo_bar that <paramref name="column"/> is in or next to.</summary>
    public static (int Start, int End)? Part(string line, int column)
    {
        if (At(line, column) is not var (first, last)) return null;
        var (start, end) = (column, column);
        while (start > first && line[start - 1] != '_' && !IsHump(start)) start--;
        while (end < last && line[end] != '_' && (end == column || !IsHump(end))) end++;
        return start < end ? (start, end) : null;

        bool IsHump(int at) => at > first && at < last && char.IsAsciiLetterLower(line[at - 1]) && char.IsAsciiLetterUpper(line[at]);
    }

    /// <summary>The name around <paramref name="column"/> as programming languages see it, where Japanese scripts can mix. Empty when there is none.</summary>
    public static (int Start, int End) Name(string line, int column)
    {
        var (start, end) = (column, column);
        while (start > 0 && Before(line, start) is (not (Kind.Space or Kind.Symbol), var before)) start -= before;
        while (end < line.Length && After(line, end) is (not (Kind.Space or Kind.Symbol), var after)) end += after;
        return (start, end);
    }

    static int RunEnd(string line, int column)
    {
        var kind = After(line, column).Kind;
        while (column < line.Length && After(line, column) is var (next, length) && (next == kind || next == Kind.Mark)) column += length;
        return column;
    }

    static int RunStart(string line, int column)
    {
        var kind = Kind.Mark;
        while (column > 0 && Before(line, column) is var (previous, length) && (previous == kind || previous == Kind.Mark || kind == Kind.Mark))
        {
            if (kind == Kind.Mark) kind = previous;
            column -= length;
        }
        return column;
    }
}
