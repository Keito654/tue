using System.Text;
using CsTtt.App;
using CsTtt.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace CsTtt.Editing;

sealed partial class EditorView
{
    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        var (rows, focused) = (Rows, HasFocus);
        var bracket = focused && _selection.IsEmpty ? LineEdits.MatchBracket(Buffer, Caret) : null;
        var firstMatch = FirstMatchFrom(_topRow < rows.Count ? rows.NearestLine(_topRow, 1) : 0);
        for (var y = 0; y < Bounds.Height; y++)
        {
            var row = _topRow + y;
            int? value = row < rows.Count ? rows[row] : null;
            if (value >= 0) RenderLine(buffer, Bounds.Y + y, value.Value, focused, bracket, ref firstMatch);
            else if (value is { } v && RowMap.RemovedLine(v) is { } removed && Decorations.Removed is var (document, look)) RenderRemoved(buffer, Bounds.Y + y, document, look, removed);
            else RenderSpacer(buffer, Bounds.Y + y, value, focused && row == rows.RowOf(Caret.Line));
        }
        RenderScrollBar(buffer);
    }

    void RenderSpacer(CellBuffer buffer, int y, int? row, bool hasCaret)
    {
        var gap = row is { } value ? RowMap.GapId(value) : null;
        var style = row is null ? Palette.Base : hasCaret ? Palette.Base.WithBackground(Palette.Border) : Style.None.WithForeground(Palette.Muted).WithBackground(Palette.Filler);
        Fill(buffer, Bounds.X, y, Bounds.Width - 1, style);
        if (gap is { } id) buffer.Write(Bounds.X + GutterWidth, y, CellText.Fit(Decorations.GapText(id), TextWidth), style);
    }

    /// <summary>Draws a line that is only in the old text. It takes no caret, selection or search match.</summary>
    void RenderRemoved(CellBuffer buffer, int y, Document document, EditorDecorations look, int line)
    {
        var plain = Style.None.WithForeground(Palette.Text).WithBackground(look.LineBackground(line) ?? Palette.Background);
        RenderGutter(buffer, y, document, look, line, plain);
        var (x0, text, emphasis) = (Bounds.X + GutterWidth, document.Buffer[line], look.Emphasis(line));
        var spans = document.Highlighter.SpansOf(line);
        Fill(buffer, x0, y, TextWidth, plain);
        var walker = new CellText.Walker(text, TabSize);
        while (walker.MoveNext())
        {
            var column = walker.Column;
            var style = plain;
            foreach (var span in spans) if (span.Start <= column && column < span.End) style = plain | span.Style;
            foreach (var (start, end, color) in emphasis) if (column >= start && column < end) style = style.WithBackground(color);
            if (!DrawElement(buffer, x0, y, walker, text, style)) break;
        }
    }

    /// <summary>Draws one character at its place in the scrolled view. Returns false when it is past the right edge.</summary>
    bool DrawElement(CellBuffer buffer, int x0, int y, in CellText.Walker walker, string text, Style style)
    {
        var x = x0 + walker.Cell - _leftCell;
        if (x >= x0 + TextWidth) return false;
        // A tab, or a wide character cut by an edge, is drawn as blanks.
        if (text[walker.Column] == '\t' || x < x0 || x + walker.Width > x0 + TextWidth)
            for (var i = Math.Max(x, x0); i < Math.Min(x + walker.Width, x0 + TextWidth); i++) buffer.SetCell(i, y, new Rune(' '), style);
        else buffer.WriteText(x, y, CellText.Visible(walker.Element), style);
        return true;
    }

    static void Fill(CellBuffer buffer, int x, int y, int width, Style style)
    {
        for (var i = 0; i < width; i++) buffer.SetCell(x + i, y, new Rune(' '), style);
    }

    void RenderLine(CellBuffer buffer, int y, int line, bool focused, (Position Here, Position Other)? bracket, ref int match)
    {
        var text = Buffer[line];
        var tinted = Decorations.LineBackground(line);
        var background = tinted ?? (focused && line == Caret.Line && _selection.IsEmpty ? Palette.CurrentLine : Palette.Background);
        var plain = Style.None.WithForeground(Palette.Text).WithBackground(background);
        RenderGutter(buffer, y, Document, Decorations, line, plain);

        var x0 = Bounds.X + GutterWidth;
        Fill(buffer, x0, y, TextWidth, plain);
        var spans = Document.Highlighter.SpansOf(line);
        var emphasis = Decorations.Emphasis(line);
        var selected = Range(_selection.Span, line, text.Length);
        while (match < Matches.Count && Matches[match].End.Line < line) match++;
        var nextMatch = match;
        var span = 0;
        var walker = new CellText.Walker(text, TabSize);
        while (walker.MoveNext())
        {
            if (walker.Cell + walker.Width <= _leftCell) continue;
            var column = walker.Column;
            while (span < spans.Length && spans[span].End <= column) span++;
            var style = span < spans.Length && spans[span].Start <= column ? plain | spans[span].Style : plain;
            foreach (var (start, end, color) in emphasis) if (column >= start && column < end) style = style.WithBackground(color);
            while (nextMatch < Matches.Count && Matches[nextMatch].Start.Line == line && Matches[nextMatch].End.Column <= column) nextMatch++;
            if (nextMatch < Matches.Count && Range(Matches[nextMatch], line, text.Length) is var (from, to) && column >= from && column < to)
                style = style.WithBackground(nextMatch == ActiveMatch ? Palette.ActiveMatch : Palette.Match);
            if (bracket is var (here, other) && (here == new Position(line, column) || other == new Position(line, column))) style = style.WithBackground(Palette.Bracket);
            if (selected is var (first, last) && column >= first && column < last) style = style.WithBackground(Palette.Selection);
            if (!DrawElement(buffer, x0, y, walker, text, style)) break;
        }

        var endCell = x0 + CellText.Width(text, TabSize) - _leftCell;
        if (selected is var (_, reach) && reach > text.Length && endCell >= x0 && endCell < x0 + TextWidth) buffer.SetCell(endCell, y, new Rune(' '), plain.WithBackground(Palette.Selection));
        if (Folds.EndOf(line) is { } hiddenEnd && endCell + 1 < x0 + TextWidth)
            buffer.Write(Math.Max(x0, endCell + 1), y, CellText.Fit($"⋯ {hiddenEnd - line} 行", x0 + TextWidth - endCell - 1), plain.WithForeground(Palette.Muted).WithBackground(Palette.Border));
    }

    /// <summary>The part of a span on one line. The end is past the text when the line break is included.</summary>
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

    void RenderGutter(CellBuffer buffer, int y, Document document, EditorDecorations look, int line, Style plain)
    {
        var x = Bounds.X;
        var muted = plain.WithForeground(document == Document && line == Caret.Line ? Palette.Text : Palette.Muted);
        if (Settings().LineNumbers)
        {
            buffer.Write(x, y, (line + 1).ToString().PadLeft(DigitCount) + " ", muted);
            x += DigitCount + 1;
        }
        if (look.Mark(document, line) is var (glyph, color)) buffer.Write(x, y, glyph, plain.WithForeground(color));
        else buffer.SetCell(x, y, new Rune(' '), plain);
        var fold = RowSource is not null || !FoldSet.CanFold(Buffer.Lines, line) ? ' ' : Folds.IsCollapsed(line) ? '›' : '⌄';
        buffer.SetCell(x + 1, y, new Rune(fold), plain.WithForeground(Palette.Muted));
    }

    void RenderScrollBar(CellBuffer buffer)
    {
        var (height, total) = (Bounds.Height, Rows.Count);
        if (height <= 0 || Bounds.Width <= 0) return;
        var x = Bounds.Right - 1;
        var scrolls = total > height;
        var size = scrolls ? Math.Max(1, height * height / total) : 0;
        var top = scrolls ? (int)((long)_topRow * (height - size) / Math.Max(1, total - height)) : 0;
        for (var i = 0; i < height; i++)
            buffer.SetCell(x, Bounds.Y + i, new Rune(' '), Palette.Base.WithBackground(scrolls && i >= top && i < top + size ? Palette.Muted : Palette.Background));
        if (!scrolls) return;
        for (var line = 0; line < Document.Marks.Count && line < Buffer.LineCount; line++)
        {
            if (Document.Marks[line] == LineMark.None || Decorations.Mark(Document, line) is not var (_, color)) continue;
            var at = (int)((long)Rows.RowOf(line) * height / total);
            var thumb = at >= top && at < top + size;
            buffer.SetCell(x, Bounds.Y + at, new Rune('▐'), Palette.Base.WithForeground(color).WithBackground(thumb ? Palette.Muted : Palette.Background));
        }
    }

    protected override void OnAttachedToApp(TerminalApp app) => Redraw();
}
