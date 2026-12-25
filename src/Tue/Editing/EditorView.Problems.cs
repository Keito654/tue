using System.Runtime.InteropServices;
using Tue.App;
using Tue.Lsp;
using Tue.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.Editing;

static class SeverityColors
{
    public static Tone ColorOf(this Severity severity) => severity switch { Severity.Error => Palette.ProblemError, Severity.Warning => Palette.ProblemWarning, Severity.Information => Palette.Accent, _ => Palette.Muted };
}

sealed partial class EditorView
{
    readonly List<(int Start, int End, Severity Severity, Color Color)> _lineProblems = [];

    /// <summary>The columns to underline, with the most important ones last. A span without text gets one cell, because it could not be seen otherwise.</summary>
    ReadOnlySpan<(int Start, int End, Severity Severity, Color Color)> FillProblemsOn(int line)
    {
        var problems = Document.Problems;
        if (problems.Count == 0) return [];
        _lineProblems.Clear();
        var lineStart = new Position(line, 0);
        for (var i = 0; i < problems.Count; i++)
        {
            var problem = problems[i];
            var span = problem.Span;
            if (span.Start.Line > line) break;
            if (span.Start.Line != line && span.End <= lineStart) continue;
            var start = span.Start.Line == line ? span.Start.Column : 0;
            var end = span.End.Line == line ? Math.Max(span.End.Column, start + 1) : int.MaxValue;
            _lineProblems.Add((start, end, problem.Severity, problem.Severity.ColorOf()));
        }
        for (var i = 1; i < _lineProblems.Count; i++)
        {
            var item = _lineProblems[i];
            var j = i - 1;
            while (j >= 0 && _lineProblems[j].Severity < item.Severity)
            {
                _lineProblems[j + 1] = _lineProblems[j];
                j--;
            }
            _lineProblems[j + 1] = item;
        }
        return CollectionsMarshal.AsSpan(_lineProblems);
    }

    Color? NumberColorOf(int line)
    {
        var problems = Document.Problems;
        if (problems.Count == 0) return null;
        var (low, high) = (0, problems.Count);
        while (low < high)
        {
            var mid = low + ((high - low) >> 1);
            if (problems[mid].Span.Start.Line < line) low = mid + 1;
            else high = mid;
        }
        Severity? best = null;
        for (var i = low; i < problems.Count && problems[i].Span.Start.Line == line; i++)
        {
            var problem = problems[i];
            if (!problem.IsSerious) continue;
            if (best is null || problem.Severity < best.Value)
            {
                best = problem.Severity;
                if (best == Severity.Error) break;
            }
        }
        return best?.ColorOf();
    }

    void DrawProblemScrollMarks(CellBuffer buffer, RowMap rows, int x, int height, int total, int top, int size)
    {
        var problems = Document.Problems;
        if (problems.Count == 0) return;
        var warningColor = Severity.Warning.ColorOf();
        for (var i = 0; i < problems.Count; i++)
            if (problems[i].Severity == Severity.Warning)
                DrawScrollMark(buffer, x, height, total, top, size, rows.RowOf(problems[i].Span.Start), warningColor);
        var errorColor = Severity.Error.ColorOf();
        for (var i = 0; i < problems.Count; i++)
            if (problems[i].Severity == Severity.Error)
                DrawScrollMark(buffer, x, height, total, top, size, rows.RowOf(problems[i].Span.Start), errorColor);
    }

    /// <summary>Goes to the next problem from the caret, or with -1 to the one before it, and from the last on to the first.</summary>
    public Diagnostic? GoToProblem(int step)
    {
        var all = Document.Problems.Where(p => p.IsSerious).ToArray();
        var next = step > 0 ? all.FirstOrDefault(p => p.Span.Start > Caret) ?? all.FirstOrDefault() : all.LastOrDefault(p => p.Span.Start < Caret) ?? all.LastOrDefault();
        if (next is not null) GoTo(next.Span.Start);
        return next;
    }
}
