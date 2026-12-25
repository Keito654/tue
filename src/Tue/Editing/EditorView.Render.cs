using System.Text;
using Tue.App;
using Tue.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Editing;

sealed partial class EditorView
{
    readonly record struct RenderMetrics(int GutterWidth, int TextWidth, int DigitCount, bool ShowLineNumbers, int TabSize);

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        var showLineNumbers = Settings().LineNumbers;
        var digitCount = DigitCount;
        var gutterWidth = (showLineNumbers ? digitCount + 1 : 0) + 2;
        var textWidth = Math.Max(0, Bounds.Width - gutterWidth - 1);
        var metrics = new RenderMetrics(gutterWidth, textWidth, digitCount, showLineNumbers, TabSize);
        var (rows, focused) = (Rows, HasFocus);
        var bracket = focused && Selection.IsEmpty ? LineEdits.MatchBracket(Buffer, Caret) : null;
        var firstMatch = FirstMatchFrom(_topRow < rows.Count ? rows.NearestLine(_topRow, 1) : 0);
        for (var y = 0; y < Bounds.Height; y++)
        {
            var row = _topRow + y;
            int? value = row < rows.Count ? rows[row] : null;
            if (value >= 0)
            {
                RenderLine(buffer, rows, Bounds.Y + y, row, focused, bracket, ref firstMatch, metrics);
                if (_selections.Count > 1) RenderOthers(buffer, Bounds.Y + y, row, focused, Bounds.X + metrics.GutterWidth, metrics.TextWidth);
            }
            else if (value is { } v && RowMap.RemovedLine(v) is { } removed && Decorations.Removed is var (document, look)) RenderRemoved(buffer, Bounds.Y + y, document, look, removed, metrics);
            else RenderSpacer(buffer, Bounds.Y + y, value, focused && row == rows.RowOf(Caret.Line), metrics);
        }
        RenderScrollBar(buffer, rows);
    }

    void RenderSpacer(CellBuffer buffer, int y, int? row, bool hasCaret, in RenderMetrics metrics)
    {
        var gap = row is { } value ? RowMap.GapId(value) : null;
        var style = row is null ? Palette.Base : hasCaret ? Palette.CollapsedRowHover : Style.None.WithForeground(Palette.Muted).WithBackground(Palette.Filler);
        Fill(buffer, Bounds.X, y, Bounds.Width - 1, style);
        if (gap is { } id) buffer.Write(Bounds.X + metrics.GutterWidth, y, CellText.Fit(Decorations.GapText(id), metrics.TextWidth), style);
    }

    void RenderRemoved(CellBuffer buffer, int y, Document document, EditorDecorations look, int line, in RenderMetrics metrics)
    {
        var plain = Style.None.WithForeground(Palette.Text).WithBackground(look.LineBackground(line) ?? Palette.Background);
        RenderGutter(buffer, y, document, look, line, plain, metrics);
        var (x0, text, emphasis) = (Bounds.X + metrics.GutterWidth, document.Buffer[line], look.Emphasis(line));
        var spans = look.Styles(document, line);
        Fill(buffer, x0, y, metrics.TextWidth, plain);
        var walker = new CellText.Walker(text, metrics.TabSize);
        while (walker.MoveNext())
        {
            var column = walker.Column;
            var style = plain;
            foreach (var span in spans) if (span.Start <= column && column < span.End) style = plain | span.Style;
            foreach (var (start, end, color) in emphasis) if (column >= start && column < end) style = style.WithBackground(color);
            if (!DrawElement(buffer, x0, y, metrics.TextWidth, walker, style)) break;
        }
    }

    bool DrawElement(CellBuffer buffer, int x0, int y, int textWidth, in CellText.Walker walker, Style style)
    {
        var x = x0 + walker.Cell - _leftCell;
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

    void RenderLine(CellBuffer buffer, RowMap rows, int y, int row, bool focused, (Position Here, Position Other)? bracket, ref int match, in RenderMetrics metrics)
    {
        var (line, rowStart, rowEnd) = (rows[row], rows.StartOf(row), rows.EndOf(row));
        var text = Buffer[line];
        var shown = text.AsSpan(rowStart..(rowEnd ?? text.Length));
        var tinted = Decorations.LineBackground(line);
        var background = tinted ?? (focused && line == Caret.Line && Selection.IsEmpty ? Palette.CurrentLine : Palette.Background);
        var plain = Style.None.WithForeground(Palette.Text).WithBackground(background);
        if (rowStart == 0) RenderGutter(buffer, y, Document, Decorations, line, plain, metrics);
        else Fill(buffer, Bounds.X, y, metrics.GutterWidth, plain);

        var x0 = Bounds.X + metrics.GutterWidth;
        var spans = Decorations.Styles(Document, line);
        var emphasis = Decorations.Emphasis(line);
        var problems = FillProblemsOn(line);
        var selected = Range(Selection.Span, line, text.Length);
        while (match < Matches.Count && Matches[match].End.Line < line) match++;
        var nextMatch = match;
        var hasMatch = nextMatch < Matches.Count && Matches[nextMatch].Start.Line <= line;
        var span = 0;
        var walker = new CellText.Walker(shown, metrics.TabSize);
        var reachedEnd = true;
        if (problems.IsEmpty && emphasis.Count == 0 && !hasMatch && bracket is null && selected is null)
        {
            while (walker.MoveNext())
            {
                if (walker.Cell + walker.Width <= _leftCell) continue;
                var column = rowStart + walker.Column;
                while (span < spans.Length && spans[span].End <= column) span++;
                var style = span < spans.Length && spans[span].Start <= column ? plain | spans[span].Style : plain;
                if (!DrawElement(buffer, x0, y, metrics.TextWidth, walker, style)) { reachedEnd = false; break; }
            }
        }
        else
        {
            while (walker.MoveNext())
            {
                if (walker.Cell + walker.Width <= _leftCell) continue;
                var column = rowStart + walker.Column;
                while (span < spans.Length && spans[span].End <= column) span++;
                var style = span < spans.Length && spans[span].Start <= column ? plain | spans[span].Style : plain;
                foreach (var (start, end, _, color) in problems) if (rowStart + walker.EndColumn > start && column < end) style = style.WithForeground(color) | TextStyle.Underline;
                foreach (var (start, end, color) in emphasis) if (column >= start && column < end) style = style.WithBackground(color);
                while (nextMatch < Matches.Count && Matches[nextMatch].Start.Line == line && Matches[nextMatch].End.Column <= column) nextMatch++;
                var isMatch = nextMatch < Matches.Count && Range(Matches[nextMatch], line, text.Length) is var (from, to) && column >= from && column < to;
                if (isMatch) style |= Palette.MatchText;
                if (bracket is var (here, other) && (here == new Position(line, column) || other == new Position(line, column))) style = style.WithBackground(Palette.Bracket);
                if (selected is var (first, last) && column >= first && column < last) style = Palette.Select(style);
                // It is selected as well, and its text would not stand out from the color of a selection in every theme.
                if (isMatch && nextMatch == ActiveMatch) style |= Palette.ActiveMatchText;
                if (!DrawElement(buffer, x0, y, metrics.TextWidth, walker, style)) { reachedEnd = false; break; }
            }
        }

        if (!reachedEnd) return;
        var endCell = x0 + walker.EndCell - _leftCell;
        var fillStart = Math.Clamp(endCell, x0, x0 + metrics.TextWidth);
        if (fillStart < x0 + metrics.TextWidth) Fill(buffer, fillStart, y, x0 + metrics.TextWidth - fillStart, plain);
        if (rowEnd is not null) return;
        var lineEnd = plain;
        foreach (var (start, _, _, color) in problems) if (start >= text.Length) lineEnd = lineEnd.WithForeground(color) | TextStyle.Underline;
        if (selected is var (_, reach) && reach > text.Length) lineEnd = Palette.Select(lineEnd);
        if (endCell >= x0 && endCell < x0 + metrics.TextWidth) buffer.SetCell(endCell, y, new Rune(' '), lineEnd);
        if (Folds.EndOf(line) is { } hiddenEnd && endCell + 1 < x0 + metrics.TextWidth)
            buffer.Write(Math.Max(x0, endCell + 1), y, CellText.Fit($"⋯ {hiddenEnd - line} 行", x0 + metrics.TextWidth - endCell - 1), plain.WithForeground(Palette.Muted).WithBackground(Palette.CurrentLine));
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

    void RenderGutter(CellBuffer buffer, int y, Document document, EditorDecorations look, int line, Style plain, in RenderMetrics metrics)
    {
        var x = Bounds.X;
        var muted = plain.WithForeground((document == Document ? NumberColorOf(line) : null) ?? (document == Document && line == Caret.Line ? Palette.Text : Palette.LineNumber));
        if (metrics.ShowLineNumbers)
        {
            Span<char> digits = stackalloc char[16];
            (line + 1).TryFormat(digits, out var written);
            var pad = Math.Max(0, metrics.DigitCount - written);
            for (var i = 0; i < pad; i++) buffer.SetCell(x + i, y, new Rune(' '), muted);
            for (var i = 0; i < written; i++) buffer.SetCell(x + pad + i, y, new Rune(digits[i]), muted);
            buffer.SetCell(x + pad + written, y, new Rune(' '), muted);
            x += metrics.DigitCount + 1;
        }
        if (look.Mark(document, line) is var (glyph, color)) buffer.Write(x, y, glyph, plain.WithForeground(color));
        else buffer.SetCell(x, y, new Rune(' '), plain);
        var fold = RowSource is not null || !FoldSet.CanFold(Buffer.Lines, line) ? ' ' : Folds.IsCollapsed(line) ? '›' : '⌄';
        buffer.SetCell(x + 1, y, new Rune(fold), plain.WithForeground(Palette.Muted));
    }

    void DrawScrollMark(CellBuffer buffer, int x, int height, int total, int top, int size, int row, Color color)
    {
        var at = (int)((long)row * height / total);
        var thumb = at >= top && at < top + size;
        buffer.SetCell(x, Bounds.Y + at, new Rune('▐'), Palette.Base.WithForeground(color).WithBackground(thumb ? Palette.ScrollThumb : Palette.Background));
    }

    void RenderScrollBar(CellBuffer buffer, RowMap rows)
    {
        var (height, total) = (Bounds.Height, rows.Count);
        if (height <= 0 || Bounds.Width <= 0) return;
        var x = Bounds.Right - 1;
        var scrolls = total > height;
        var size = scrolls ? Math.Max(1, height * height / total) : 0;
        var top = scrolls ? (int)((long)_topRow * (height - size) / Math.Max(1, total - height)) : 0;
        for (var i = 0; i < height; i++)
            buffer.SetCell(x, Bounds.Y + i, new Rune(' '), Palette.Base.WithBackground(scrolls && i >= top && i < top + size ? Palette.ScrollThumb : Palette.Background));
        if (!scrolls) return;
        var lastAt = -1;
        Color lastColor = default;
        foreach (var (row, color) in Decorations.ScrollMarks(Document, rows))
        {
            var at = (int)((long)row * height / total);
            if (at == lastAt && color == lastColor) continue;
            (lastAt, lastColor) = (at, color);
            var thumb = at >= top && at < top + size;
            buffer.SetCell(x, Bounds.Y + at, new Rune('▐'), Palette.Base.WithForeground(color).WithBackground(thumb ? Palette.ScrollThumb : Palette.Background));
        }
        DrawProblemScrollMarks(buffer, rows, x, height, total, top, size);
    }

    protected override void OnAttachedToApp(TerminalApp app)
    {
        Redraw();
        Placed?.Invoke();
    }
}
