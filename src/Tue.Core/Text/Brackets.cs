using System.Buffers;

namespace Tue.Text;

/// <summary>Pairs of brackets, whatever they mean to the language of the text.</summary>
public static class Brackets
{
    const string Opening = "([{", Closing = ")]}";
    /// <summary>Looking further would make a key slow in a huge file where a bracket is missing.</summary>
    const int MostLines = 20_000;
    static readonly SearchValues<char> Any = SearchValues.Create(Opening + Closing);

    /// <summary>The pairs around a place from the innermost one outwards, each with its brackets.</summary>
    public static IEnumerable<TextSpan> Around(TextBuffer buffer, Position at)
    {
        var closings = new Queue<Position>[] { new(), new(), new() };
        var open = new int[Opening.Length];
        foreach (var (place, kind, opens) in After(buffer, at))
        {
            if (opens) open[kind]++;
            else if (open[kind] > 0) open[kind]--;
            else closings[kind].Enqueue(place with { Column = place.Column + 1 });
        }
        Array.Clear(open);
        foreach (var (place, kind, opens) in Before(buffer, at))
        {
            if (!opens) open[kind]++;
            else if (open[kind] > 0) open[kind]--;
            else if (closings[kind].TryDequeue(out var end)) yield return new(place, end);
        }
    }

    /// <summary>The other bracket when there is one at <paramref name="at"/>, else the end of the pair around it, else the next bracket.</summary>
    public static Position? Jump(TextBuffer buffer, Position at)
    {
        if (LineEdits.MatchBracket(buffer, at, MostLines) is var (_, other)) return other;
        foreach (var pair in Around(buffer, at)) return pair.End with { Column = pair.End.Column - 1 };
        foreach (var next in After(buffer, at)) return next.At;
        return null;
    }

    static IEnumerable<(Position At, int Kind, bool Opens)> After(TextBuffer buffer, Position from)
    {
        for (var y = from.Line; y < Math.Min(buffer.LineCount, from.Line + MostLines); y++)
        {
            var line = buffer[y];
            for (var x = y == from.Line ? from.Column : 0; x < line.Length && line.AsSpan(x).IndexOfAny(Any) is >= 0 and var skipped; x++)
            {
                x += skipped;
                yield return BracketAt(line, y, x);
            }
        }
    }

    static IEnumerable<(Position At, int Kind, bool Opens)> Before(TextBuffer buffer, Position from)
    {
        for (var y = from.Line; y >= Math.Max(0, from.Line - MostLines); y--)
        {
            var line = buffer[y];
            for (var x = y == from.Line ? from.Column : line.Length; x > 0 && line.AsSpan(0, x).LastIndexOfAny(Any) is >= 0 and var at; x = at) yield return BracketAt(line, y, at);
        }
    }

    static (Position At, int Kind, bool Opens) BracketAt(string line, int y, int x)
        => Opening.IndexOf(line[x]) is >= 0 and var kind ? (new(y, x), kind, true) : (new(y, x), Closing.IndexOf(line[x]), false);
}
