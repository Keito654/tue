using CsTtt.Text;

namespace CsTtt.Lsp;

public static class TextEdits
{
    /// <summary>The edits from the top to the bottom of the text.</summary>
    /// <exception cref="IOException">They do not fit the text, so applying them would destroy it.</exception>
    public static IReadOnlyList<TextEdit> Fit(IReadOnlyList<string> lines, IEnumerable<TextEdit> edits)
    {
        var ordered = edits.Select(edit => edit with { Span = new(Inside(edit.Span.Start), Inside(edit.Span.End)) }).OrderBy(edit => edit.Span.Start).ThenBy(edit => edit.Span.End).ToArray();
        for (var i = 1; i < ordered.Length; i++) if (ordered[i].Span.Start < ordered[i - 1].Span.End) throw new IOException("変更する場所が重なっています");
        return ordered;

        Position Inside(Position p)
        {
            // The line after the last one stands for the end of the text.
            if (p.Line == lines.Count && p.Column == 0) p = new(lines.Count - 1, int.MaxValue);
            if (p.Line >= lines.Count) throw new IOException("変更する場所が本文の外にあります");
            var line = lines[p.Line];
            // The protocol lets a column past the end of a line stand for its end.
            p = p with { Column = Math.Min(p.Column, line.Length) };
            if (p.Column > 0 && p.Column < line.Length && char.IsSurrogatePair(line[p.Column - 1], line[p.Column])) throw new IOException("変更する場所が文字の途中にあります");
            return p;
        }
    }

    /// <summary>Applies edits from <see cref="Fit"/> as one undo step.</summary>
    public static void Apply(TextBuffer buffer, Position caret, IReadOnlyList<TextEdit> fitting) => buffer.Edit(caret, () =>
    {
        for (var i = fitting.Count - 1; i >= 0; i--) buffer.Replace(fitting[i].Span, fitting[i].Text);
    });
}
