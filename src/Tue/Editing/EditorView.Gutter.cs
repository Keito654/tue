using System.Text;
using Tue.App;
using Tue.Settings;
using Tue.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.Editing;

/// <summary>The columns of the gutter, laid out as in ttt. Without line numbers, and in the minimal style, one column shows the fold or else the mark.</summary>
readonly record struct Gutter
{
    public Gutter(EditorSettings settings, int digits, int margin)
    {
        if (!settings.LineNumbers)
        {
            (Width, Sign) = ((settings.GutterStyle == GutterStyle.Minimal ? 0 : 1) + margin, -1);
            return;
        }
        var (before, after) = settings.GutterStyle switch { GutterStyle.Minimal => (0, 1), GutterStyle.Compact => (1, 2), _ => (2, 3) };
        (Digits, NumberEnd, Width) = (digits, before + digits, before + digits + after);
        (Mark, Fold, Sign) = settings.GutterStyle switch
        {
            GutterStyle.Minimal => (Width - 1, Width - 1, -1),
            GutterStyle.Compact => (0, Width - 2, Width - 1),
            _ => (0, Width - 2, Width - 2),
        };
    }

    public int Width { get; }
    public int Digits { get; }
    public int NumberEnd { get; }
    public int Mark { get; }
    public int Fold { get; }
    /// <summary>Where a diff has its + and −, or -1.</summary>
    public int Sign { get; }
}

/// <summary>What a diff changes in the gutter of a line. The number keeps its color without one here.</summary>
readonly record struct GutterLook(Color? Number, Color Background, char Sign, Color SignColor);

sealed partial class EditorView
{
    bool _isOverGutter;
    int? _hoveredGap;

    Gutter Gutter => new(Settings(), DigitCountOf(Math.Max(Buffer.LineCount, Decorations.Removed?.Document.Buffer.LineCount ?? 0)), Decorations.Margin);
    int GutterWidth => Gutter.Width;

    static int DigitCountOf(int n)
    {
        var digits = 2;
        for (var value = n / 100; value > 0; value /= 10) digits++;
        return digits;
    }

    /// <summary>Open folds show their arrow only while the pointer is over the gutter.</summary>
    void HoverAt(int x, int y)
    {
        var row = _topRow + y;
        var gap = x >= 0 && x < Bounds.Width - 1 && row >= 0 && row < Rows.Count ? RowMap.GapId(Rows[row]) : null;
        if (gap != _hoveredGap) Decorations.HoverGap(_hoveredGap = gap);
        var isOverGutter = x >= 0 && x < GutterWidth;
        if (isOverGutter == _isOverGutter) return;
        _isOverGutter = isOverGutter;
        Redraw();
    }

    protected override void OnHoveredChanged(bool value) { if (!value) HoverAt(-1, 0); }

    void RenderGutter(CellBuffer buffer, int y, Document document, EditorDecorations look, int line, bool continues, Style plain, in RenderMetrics metrics)
    {
        var gutter = metrics.Gutter;
        if (gutter.Width == 0) return;
        var diff = look.Gutter(line);
        var isOwn = document == Document;
        var back = diff is { } change ? plain.WithBackground(change.Background) : plain;
        var number = back.WithForeground((isOwn ? NumberColorOf(line) : null) ?? diff?.Number ?? (isOwn && metrics.IsActive && line == VisibleCaret.Line ? Palette.Text : Palette.LineNumber));
        Span<char> digits = stackalloc char[16];
        var length = 0;
        if (gutter.Digits > 0 && !continues) (line + 1).TryFormat(digits, out length);
        var start = gutter.NumberEnd - length;
        for (var i = 0; i < gutter.Width; i++) buffer.SetCell(Bounds.X + i, y, new Rune(i >= start && i < gutter.NumberEnd ? digits[i - start] : ' '), number);
        if (continues) return;
        if (look.Mark(document, line) is var (glyph, color)) buffer.Write(Bounds.X + gutter.Mark, y, glyph, back.WithForeground(color));
        if (diff is { Sign: not '\0' and var sign, SignColor: var signColor } && gutter.Sign >= 0) buffer.SetCell(Bounds.X + gutter.Sign, y, new Rune(sign), back.WithForeground(signColor));
        if (RowSource is not null || !isOwn) return;
        var isFolded = Folds.IsCollapsed(line);
        if (isFolded || _isOverGutter && FoldSet.CanFold(Buffer.Lines, line)) buffer.SetCell(Bounds.X + gutter.Fold, y, new Rune(isFolded ? '›' : '⌄'), number);
    }
}
