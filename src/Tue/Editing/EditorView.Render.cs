using System.Text;
using Tue.App;
using Tue.Lsp;
using Tue.Settings;
using Tue.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Editing;

sealed partial class EditorView
{
    readonly record struct RenderMetrics(Gutter Gutter, int LeftCell, int TextWidth, int TabSize, EditorSettings Settings, Guide? ActiveGuide, bool IsActive);

    readonly List<ScrollMark> _scrollMarks = [];

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        var (settings, gutter) = (Settings(), Gutter);
        Document.IsHighlighted = settings.SyntaxHighlight;
        if (Decorations.Removed?.Document is { } old) old.IsHighlighted = settings.SyntaxHighlight;
        KeepCaretOffBar();
        var (rows, focused, textHeight) = (Rows, HasFocus, TextHeight);
        var metrics = new RenderMetrics(gutter, LeftCell, Math.Max(0, Bounds.Width - gutter.Width - 1), TabSize, settings, settings.IndentGuides ? GuideAt(VisibleCaret.Line) : null, focused || IsActive());
        var bracket = focused && Selection.IsEmpty ? LineEdits.MatchBracket(Buffer, Caret) : null;
        Position? terminalCaret = focused ? ShownCaret : null;
        var firstMatch = FirstMatchFrom(_topRow < rows.Count ? rows.NearestLine(_topRow, 1) : 0);
        for (var y = 0; y < textHeight; y++)
        {
            var row = _topRow + y;
            int? value = row < rows.Count ? rows[row] : null;
            if (value >= 0)
            {
                RenderLine(buffer, rows, Bounds.Y + y, row, bracket, ref firstMatch, metrics);
                if (_selections.Count > 1) RenderOthers(buffer, Bounds.Y + y, row, terminalCaret, metrics);
            }
            else if (value is { } v && RowMap.RemovedLine(v) is { } removed && Decorations.Removed is var (document, look)) RenderRemoved(buffer, Bounds.Y + y, document, look, removed, rows.StartOf(row), rows.EndOf(row), metrics);
            else RenderSpacer(buffer, Bounds.Y + y, value, focused && row == rows.RowOf(Caret.Line), metrics);
        }
        _scrollMarks.Clear();
        if (ScrollBar.IsNeeded)
        {
            _scrollMarks.AddRange(Decorations.ScrollMarks(Document, rows));
            AddProblemMarks(rows);
        }
        ScrollBar.Draw(buffer, Bounds.Right - 1, Bounds.Y, Palette.ScrollbarGlyphs);
        if (textHeight < Bounds.Height)
        {
            Fill(buffer, Bounds.X, Bounds.Y + textHeight, Bounds.Width, Palette.Base);
            new ScrollBar(metrics.TextWidth, metrics.TextWidth + MaxLeft, metrics.LeftCell, []).DrawAcross(buffer, Bounds.X + gutter.Width, Bounds.Y + textHeight);
        }
        RenderCallHint(buffer);
        RenderPopupBox(buffer);
    }

    ScrollBar ScrollBar => new(Bounds.Width > 0 ? TextHeight : 0, Rows.Count, _topRow, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_scrollMarks));

    void RenderSpacer(CellBuffer buffer, int y, int? row, bool hasCaret, in RenderMetrics metrics)
    {
        var gap = row is { } value ? RowMap.GapId(value) : null;
        var style = gap is not { } id ? Palette.Base : hasCaret ? Palette.SelectedRow : Decorations.GapStyle(id);
        Fill(buffer, Bounds.X, y, Bounds.Width - 1, style);
        if (gap is null) return;
        if (metrics.Gutter.Sign >= 0) buffer.SetCell(Bounds.X + metrics.Gutter.Sign, y, new Rune(Decorations.GapSign), style);
        var x = Math.Max(metrics.Gutter.Width, metrics.Gutter.Sign + 2);
        buffer.Write(Bounds.X + x, y, CellText.Fit(Decorations.GapText(gap.Value), metrics.TextWidth + metrics.Gutter.Width - x), style);
    }

    void RenderRemoved(CellBuffer buffer, int y, Document document, EditorDecorations look, int line, int rowStart, int? rowEnd, in RenderMetrics metrics)
    {
        var plain = Style.None.WithForeground(Palette.Text).WithBackground(look.LineBackground(line) ?? Palette.Background);
        RenderGutter(buffer, y, document, look, line, continues: rowStart > 0, plain, metrics);
        var (x0, text, emphasis) = (Bounds.X + metrics.Gutter.Width, document.Buffer[line], look.Emphasis(line));
        var spans = look.Styles(document, line);
        Fill(buffer, x0, y, metrics.TextWidth, plain);
        var indent = IndentOfRow(text, rowStart);
        var walker = new CellText.Walker(text.AsSpan(rowStart..(rowEnd ?? text.Length)), metrics.TabSize);
        while (walker.MoveNext())
        {
            var column = rowStart + walker.Column;
            var style = plain;
            foreach (var span in spans) if (span.Start <= column && column < span.End) style = plain | span.Style;
            foreach (var (start, end, color) in emphasis) if (column >= start && column < end) style = style.WithBackground(color);
            if (!DrawElement(buffer, x0 + indent, y, metrics.LeftCell, metrics.TextWidth - indent, walker, style)) break;
        }
    }

    static bool DrawElement(CellBuffer buffer, int x0, int y, int leftCell, int textWidth, in CellText.Walker walker, Style style)
    {
        var x = x0 + walker.Cell - leftCell;
        if (x >= x0 + textWidth) return false;
        var element = walker.Element;
        if (element[0] == '\t' || x < x0 || x + walker.Width > x0 + textWidth)
            for (var i = Math.Max(x, x0); i < Math.Min(x + walker.Width, x0 + textWidth); i++) buffer.SetCell(i, y, new Rune(' '), style);
        else if (element.Length == 1 && element[0] is var c && c >= ' ' && c != '\x7f' && !(c is >= '\x80' and < '\xa0') && !char.IsSurrogate(c) && (c < '\x7f' || CellText.BmpRawWidth(c) > 0))
            buffer.SetCell(x, y, new Rune(c), style);
        else buffer.WriteText(x, y, CellText.Visible(element), style);
        return true;
    }

    static void Fill(CellBuffer buffer, int x, int y, int width, Style style)
    {
        for (var i = 0; i < width; i++) buffer.SetCell(x + i, y, new Rune(' '), style);
    }

    void RenderLine(CellBuffer buffer, RowMap rows, int y, int row, (Position Here, Position Other)? bracket, ref int match, in RenderMetrics metrics)
    {
        var (line, rowStart, rowEnd) = (rows[row], rows.StartOf(row), rows.EndOf(row));
        var text = Buffer[line];
        var shown = text.AsSpan(rowStart..(rowEnd ?? text.Length));
        var tinted = Decorations.LineBackground(line);
        var background = tinted ?? (metrics.IsActive && HasCaretOnly(line) ? Palette.CurrentLine : Palette.Background);
        var plain = Style.None.WithForeground(Palette.Text).WithBackground(background);
        RenderGutter(buffer, y, Document, Decorations, line, continues: rowStart > 0, plain, metrics);

        var indent = IndentOfRow(text, rowStart);
        var (x0, textWidth) = (Bounds.X + metrics.Gutter.Width + indent, metrics.TextWidth - indent);
        Fill(buffer, x0 - indent, y, indent, plain);
        var spans = Decorations.Styles(Document, line);
        if (metrics.Settings.BracketPairColorization) spans = WithBrackets(line, spans);
        var emphasis = Decorations.Emphasis(line);
        var problems = FillProblemsOn(line);
        while (match < Matches.Count && Matches[match].End.Line < line) match++;
        var nextMatch = match;
        var hasMatch = nextMatch < Matches.Count && Matches[nextMatch].Start.Line <= line;
        var span = 0;
        var walker = new CellText.Walker(shown, metrics.TabSize);
        var reachedEnd = true;
        if (problems.IsEmpty && emphasis.Count == 0 && !hasMatch)
        {
            while (walker.MoveNext())
            {
                if (walker.Cell + walker.Width <= metrics.LeftCell) continue;
                var column = rowStart + walker.Column;
                while (span < spans.Length && spans[span].End <= column) span++;
                var style = span < spans.Length && spans[span].Start <= column ? plain | spans[span].Style : plain;
                if (!DrawElement(buffer, x0, y, metrics.LeftCell, textWidth, walker, style)) { reachedEnd = false; break; }
            }
        }
        else
        {
            while (walker.MoveNext())
            {
                if (walker.Cell + walker.Width <= metrics.LeftCell) continue;
                var column = rowStart + walker.Column;
                while (span < spans.Length && spans[span].End <= column) span++;
                var style = span < spans.Length && spans[span].Start <= column ? plain | spans[span].Style : plain;
                foreach (var (start, end, _, color) in problems) if (rowStart + walker.EndColumn > start && column < end) style = style.WithForeground(color) | TextStyle.Underline;
                foreach (var (start, end, color) in emphasis) if (column >= start && column < end) style = style.WithBackground(color);
                while (nextMatch < Matches.Count && Matches[nextMatch].Start.Line == line && Matches[nextMatch].End.Column <= column) nextMatch++;
                var isMatch = nextMatch < Matches.Count && Range(Matches[nextMatch], line, text.Length) is var (from, to) && column >= from && column < to;
                if (isMatch) style |= Palette.MatchText;
                if (!DrawElement(buffer, x0, y, metrics.LeftCell, textWidth, walker, style)) { reachedEnd = false; break; }
            }
        }

        if (reachedEnd) RenderLineEnd(buffer, y, line, rowEnd is not null, x0 + walker.EndCell - metrics.LeftCell, plain, problems, metrics);
        if (bracket is var (here, other))
        {
            if (here.Line == line) Paint(buffer, y, row, here.Column, here.Column + 1, Style.None.WithBackground(Palette.Bracket), metrics);
            if (other.Line == line) Paint(buffer, y, row, other.Column, other.Column + 1, Style.None.WithBackground(Palette.Bracket), metrics);
        }
        RenderSelection(buffer, y, row, Selection.Span, metrics);
        if (hasMatch && ActiveMatch >= 0 && ActiveMatch < Matches.Count && Range(Matches[ActiveMatch], line, text.Length) is var (first, last)) Paint(buffer, y, row, first, Math.Min(last, text.Length), Palette.ActiveMatchText, metrics, replaces: true);
        if (metrics.Settings.IndentGuides && (rowStart == 0 || indent > 0)) RenderGuides(buffer, y, line, continues: rowStart > 0, metrics);
    }

    void RenderLineEnd(CellBuffer buffer, int y, int line, bool continues, int x, Style plain, ReadOnlySpan<(int Start, int End, Severity Severity, Color Color)> problems, in RenderMetrics metrics)
    {
        var left = Bounds.X + metrics.Gutter.Width;
        var right = left + metrics.TextWidth;
        var start = Math.Clamp(x, left, right);
        Fill(buffer, start, y, right - start, plain);
        if (continues) return;
        foreach (var (from, _, _, color) in problems) if (from >= Buffer[line].Length && x >= left && x < right) buffer.SetCell(x, y, new Rune(' '), plain.WithForeground(color) | TextStyle.Underline);
        if (Folds.EndOf(line) is { } hiddenEnd) x = WriteAfter(1, $"⋯ {hiddenEnd - line} 行", Palette.LineNumber);
        if (Note is var (noted, note) && noted == line) WriteAfter(3, note, Palette.Muted);

        int WriteAfter(int gap, string text, Color color)
        {
            var (from, end) = (x + gap, x + gap + CellText.Width(text, 4));
            if (from >= left && from < right) buffer.Write(from, y, CellText.Fit(text, right - from), plain.WithForeground(color));
            return end;
        }
    }

    void RenderSelection(CellBuffer buffer, int y, int row, TextSpan selection, in RenderMetrics metrics)
    {
        if (Range(selection, Rows[row], Buffer[Rows[row]].Length) is not var (first, last)) return;
        var goesOn = last > (Rows.EndOf(row) ?? Buffer[Rows[row]].Length);
        Paint(buffer, y, row, first, goesOn && metrics.Settings.FullLineSelection ? int.MaxValue : last, metrics.Settings.SelectionStyle == SelectionStyle.Invert ? Style.None | TextStyle.Invert : Palette.Select(Style.None), metrics);
    }

    void Paint(CellBuffer buffer, int y, int row, int first, int last, Style style, in RenderMetrics metrics, bool replaces = false)
    {
        var (text, start, end) = (Buffer[Rows[row]], Rows.StartOf(row), Rows.EndOf(row));
        if (first >= (end ?? int.MaxValue) || last <= start) return;
        var shown = text.AsSpan(start..(end ?? text.Length));
        var indent = IndentOfRow(text, start);
        var (x0, textWidth) = (Bounds.X + metrics.Gutter.Width + indent, metrics.TextWidth - indent);
        var from = Math.Max(0, CellOf(shown, Math.Max(0, first - start), metrics.TabSize) - metrics.LeftCell);
        var to = last == int.MaxValue ? textWidth : Math.Min(textWidth, CellOf(shown, Math.Min(last, end ?? last) - start, metrics.TabSize) - metrics.LeftCell);
        for (var x = x0 + from; x < x0 + to; x++)
        {
            var under = buffer.GetCell(x, y).Style;
            buffer.OverlayCellStyle(x, y, (replaces ? under & ~TextStyle.Invert : under) | style);
        }

        static int CellOf(ReadOnlySpan<char> text, int column, int tabSize) => CellText.CellAt(text, column, tabSize) + Math.Max(0, column - text.Length);
    }

    static (int Start, int End)? Range(TextSpan span, int line, int length)
    {
        if (span.IsEmpty || line < span.Start.Line || line > span.End.Line) return null;
        return (line == span.Start.Line ? span.Start.Column : 0, line == span.End.Line ? span.End.Column : length + 1);
    }

    int FirstMatchFrom(int line)
    {
        var (low, high) = (0, Matches.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (Matches[middle].End.Line < line) low = middle + 1; else high = middle;
        }
        return low;
    }

    protected override void OnAttachedToApp(TerminalApp app)
    {
        Redraw();
        Placed?.Invoke();
    }
}
