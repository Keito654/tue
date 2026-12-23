using CsTtt.App;
using CsTtt.Lsp;
using CsTtt.Text;
using XenoAtom.Terminal.UI;

namespace CsTtt.Editing;

static class SeverityColors
{
    public static Color ColorOf(this Severity severity) => severity switch { Severity.Error => Palette.Danger, Severity.Warning => Palette.Warning, Severity.Information => Palette.Accent, _ => Palette.Muted };
}

sealed partial class EditorView
{
    /// <summary>The columns to underline, with the most important ones last. A span without text gets one cell, because it could not be seen otherwise.</summary>
    (int Start, int End, Color Color)[] ProblemsOn(int line) =>
    [
        .. from problem in Document.Problems
           let span = problem.Span
           where span.Start.Line == line || span.Start.Line < line && span.End > new Position(line, 0)
           orderby problem.Severity descending
           let start = span.Start.Line == line ? span.Start.Column : 0
           select (start, span.End.Line == line ? Math.Max(span.End.Column, start + 1) : int.MaxValue, problem.Severity.ColorOf()),
    ];

    Color? NumberColorOf(int line) => Document.Problems.Where(p => p.IsSerious && p.Span.Start.Line == line).MinBy(p => p.Severity)?.Severity.ColorOf();

    IEnumerable<(int Row, Color Color)> ProblemScrollMarks(RowMap rows)
        => from problem in Document.Problems where problem.IsSerious orderby problem.Severity descending select (rows.RowOf(problem.Span.Start.Line), problem.Severity.ColorOf());

    /// <summary>Goes to the next problem from the caret, or with -1 to the one before it, and from the last on to the first.</summary>
    public Diagnostic? GoToProblem(int step)
    {
        var all = Document.Problems.Where(p => p.IsSerious).ToArray();
        var next = step > 0 ? all.FirstOrDefault(p => p.Span.Start > Caret) ?? all.FirstOrDefault() : all.LastOrDefault(p => p.Span.Start < Caret) ?? all.LastOrDefault();
        if (next is not null) GoTo(next.Span.Start);
        return next;
    }
}
