using System.Text;
using Tue.App;
using Tue.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Editing;

sealed partial class EditorView
{
    /// <summary>A text of mostly blank lines must not be read as a whole for every one of them.</summary>
    const int FarthestIndent = 512;

    readonly record struct Guide(int Cell, int First, int Last);

    readonly List<StyledSpan> _withBrackets = [];
    BracketDepths? _bracketDepths;

    (int Width, bool IsBlank) IndentOf(int line)
    {
        var (text, tab) = (Buffer[line], TabSize);
        var width = 0;
        foreach (var c in text)
        {
            if (c is not (' ' or '\t')) return (width, false);
            width += c == '\t' ? tab - width % tab : 1;
        }
        return (width, true);
    }

    /// <summary>A blank line belongs to the deeper one of the texts around it.</summary>
    int GuidesOf(int line)
    {
        if (IndentOf(line) is var (width, isBlank) && !isBlank) return width;
        return Math.Max(Nearest(-1), Nearest(1));

        int Nearest(int step)
        {
            for (var at = line + step; at >= 0 && at < Buffer.LineCount && Math.Abs(at - line) <= FarthestIndent; at += step)
                if (IndentOf(at) is var (found, blank) && !blank) return found;
            return 0;
        }
    }

    /// <summary>The guide of the block around the caret.</summary>
    Guide? GuideAt(int line)
    {
        if (GuidesOf(line) is not (> 0 and var width)) return null;
        var cell = (width - 1) / TabSize * TabSize;
        return cell == 0 && !Settings().HighlightFirstIndentGuide ? null : new(cell, End(-1), End(1));

        int End(int step)
        {
            var at = line;
            while (at + step >= 0 && at + step < Buffer.LineCount && Math.Abs(at + step - line) <= FarthestIndent && IndentOf(at + step) is var (next, blank) && (blank || next > cell)) at += step;
            return at;
        }
    }

    void RenderGuides(CellBuffer buffer, int y, int line, in RenderMetrics metrics)
    {
        var x0 = Bounds.X + metrics.Gutter.Width;
        var width = GuidesOf(line);
        for (var cell = 0; cell < width; cell += metrics.TabSize)
        {
            var x = x0 + cell - _leftCell;
            if (x < x0 || x >= x0 + metrics.TextWidth || IsMatchAt(new(line, CellText.ColumnAt(Buffer[line], cell, metrics.TabSize)))) continue;
            var isActive = metrics.ActiveGuide is { } active && active.Cell == cell && line >= active.First && line <= active.Last;
            buffer.SetCell(x, y, LineGlyphs.Single.Vertical, buffer.GetCell(x, y).Style.WithForeground(isActive ? Palette.IndentGuideActive : Palette.IndentGuide));
        }
    }

    bool IsMatchAt(Position p) => Matches.Count > 0 && FirstMatchFrom(p.Line) is var at && Matches.Skip(at).TakeWhile(m => m.Start <= p).Any(m => p < m.End);

    ReadOnlySpan<StyledSpan> WithBrackets(int line, ReadOnlySpan<StyledSpan> spans)
    {
        var brackets = (_bracketDepths ??= new(Buffer)).On(line);
        if (brackets.IsEmpty || Palette.Brackets.Count == 0) return spans;
        _withBrackets.Clear();
        var next = 0;
        foreach (var span in spans)
        {
            var start = span.Start;
            for (; next < brackets.Length && brackets[next].Column < span.End; next++)
            {
                if (brackets[next].Column > start) _withBrackets.Add(span with { Start = start, End = brackets[next].Column });
                _withBrackets.Add(Colored(brackets[next]));
                start = Math.Max(start, brackets[next].Column + 1);
            }
            if (start < span.End) _withBrackets.Add(span with { Start = start });
        }
        for (; next < brackets.Length; next++) _withBrackets.Add(Colored(brackets[next]));
        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_withBrackets);

        static StyledSpan Colored((int, int Column, int Depth) bracket)
            => new(bracket.Column, bracket.Column + 1, Style.None.WithForeground(Palette.Brackets[bracket.Depth % Palette.Brackets.Count]));
    }
}
