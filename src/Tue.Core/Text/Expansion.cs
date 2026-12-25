namespace Tue.Text;

/// <summary>What the selection grows to, step by step. VS Code finds the same without a language server.</summary>
public static class Expansion
{
    /// <summary>The spans around a selection, each inside of the next one: a part of a name, the word, brackets with and without what is in them, lines, and the whole text.</summary>
    public static List<TextSpan> Of(TextBuffer buffer, Selection selection)
    {
        var (at, line) = (selection.Caret, buffer[selection.Caret.Line]);
        var spans = new List<TextSpan> { new(default, buffer.End) };
        foreach (var word in ((int Start, int End)?[])[Words.Part(line, at.Column), Words.At(line, at.Column), Words.Name(line, at.Column), string.IsNullOrWhiteSpace(line) ? (0, line.Length) : null])
            if (word is var (start, end)) spans.Add(new(at with { Column = start }, at with { Column = end }));
        foreach (var pair in Brackets.Around(buffer, at))
        {
            spans.Add(new(pair.Start with { Column = pair.Start.Column + 1 }, pair.End with { Column = pair.End.Column - 1 }));
            spans.Add(pair);
            if (pair.Start.Line != pair.End.Line) spans.AddRange(WithHead(buffer, pair));
        }
        spans.Sort((a, b) => a.Start != b.Start ? b.Start.CompareTo(a.Start) : a.End.CompareTo(b.End));

        var steps = new List<TextSpan>();
        var last = selection.Span;
        foreach (var span in spans)
        {
            if (!IsLarger(span, last)) continue;
            if (span.Start.Line != last.Start.Line || span.End.Line != last.End.Line)
            {
                var (first, final) = (buffer[last.Start.Line], buffer[last.End.Line]);
                var text = new TextSpan(last.Start with { Column = Indentation.Leading(first).Length }, last.End with { Column = final.TrimEnd().Length });
                if (IsLarger(text, last) && IsLarger(span, text)) steps.Add(last = text);
                var lines = new TextSpan(last.Start with { Column = 0 }, last.End with { Column = final.Length });
                if (IsLarger(lines, last) && IsLarger(span, lines)) steps.Add(last = lines);
            }
            steps.Add(last = span);
        }
        return steps;
    }

    static bool IsLarger(TextSpan span, TextSpan other) => span != other && span.Start <= other.Start && span.End >= other.End;

    /// <summary>The pair together with what stands before it on its first line, or on the line above when it starts a line itself.</summary>
    static IEnumerable<TextSpan> WithHead(TextBuffer buffer, TextSpan pair)
    {
        var first = pair.Start.Line;
        if (Indentation.Leading(buffer[first]).Length == pair.Start.Column)
        {
            if (--first < 0 || Indentation.Leading(buffer[first]).Length != pair.Start.Column || buffer[first].Length == pair.Start.Column) yield break;
        }
        yield return pair with { Start = new(first, Indentation.Leading(buffer[first]).Length) };
        yield return pair with { Start = new(first, 0) };
    }
}
