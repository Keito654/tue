using System.Text;
using CsTtt.App;
using CsTtt.Editing;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace CsTtt.SourceControl;

/// <summary>One row of text in a header. What does not fit is cut.</summary>
sealed class Label : Visual
{
    readonly Func<string> _text;

    public Label(Func<string> text)
    {
        _text = text;
        HorizontalAlignment = Align.Stretch;
    }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(new Size(0, 1), new Size(0, 1), new Size(int.MaxValue, 1), 1, 0, 1, 0);

    protected override void RenderOverride(CellBuffer buffer)
        => buffer.Write(Bounds.X + 1, Bounds.Y, CellText.Fit(_text(), Bounds.Width - 2), Palette.PanelBase);
}

/// <summary>A message in place of a view that has nothing to show. It can hold the focus until the view is there.</summary>
sealed class Notice : Visual
{
    readonly State<string> _text;

    public Notice(string text)
    {
        _text = new(text);
        Focusable = true;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
    }

    public string Text { get => _text.Value; set => _text.Value = value; }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);

    protected override void RenderOverride(CellBuffer buffer)
    {
        for (var y = 0; y < Bounds.Height; y++)
            for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y + y, new Rune(' '), Palette.Base);
        var row = Bounds.Y + 1;
        foreach (var line in TextWrap.Lines(_text.Value, Math.Max(1, Bounds.Width - 4)).Take(Math.Max(0, Bounds.Height - 1))) buffer.Write(Bounds.X + 2, row++, line, Palette.Base);
    }
}

/// <summary>One row of a list: text from the left, text at the right edge, and what Enter or a click does.</summary>
sealed record ListRow(params (string Text, Color Color)[] Left)
{
    public (string Text, Color Color)[] Right { get; init; } = [];
    public Action? Open { get; init; }

    public void Draw(CellBuffer buffer, Rectangle area, Style style)
    {
        var right = area.Right - 1 - Right.Sum(part => CellText.Width(part.Text, 4));
        Draw(Left, area.X + 1, Right.Length > 0 ? right - 1 : right);
        Draw(Right, Math.Max(right, area.X + 1), area.Right);

        void Draw((string Text, Color Color)[] parts, int x, int limit)
        {
            foreach (var (text, color) in parts)
            {
                var shown = CellText.Fit(text, limit - x);
                buffer.Write(x, area.Y, shown, style.WithForeground(color));
                x += CellText.Width(shown, 4);
            }
        }
    }
}

static class TextWrap
{
    /// <summary>Breaks text to a width: between words, or anywhere between wide characters.</summary>
    public static IEnumerable<string> Lines(string text, int cells)
    {
        foreach (var paragraph in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var rest = paragraph.TrimEnd().Replace("\t", "    ");
            while (CellText.Width(rest, 4) > cells)
            {
                var cut = Math.Max(CellText.Next(rest, 0), CellText.ColumnAt(rest, cells, 4));
                var at = cut;
                while (at > 0 && !CanBreak(rest, at)) at--;
                if (at == 0) at = cut;
                yield return rest[..at].TrimEnd();
                rest = rest[at..].TrimStart();
            }
            yield return rest;
        }
    }

    // "、" and "。" stay with the word before them.
    static bool CanBreak(string text, int at) => text[at - 1] == ' ' || (IsWide(text[at - 1]) || IsWide(text[at])) && text[at] is not ('、' or '。' or '」' or '）' or 'ー') && !char.IsLowSurrogate(text[at]) && CellText.Snap(text, at, forward: true) == at;
    static bool IsWide(char c) => c is >= '\u3000' and <= '\u9FFF' or >= '\uFF00' and <= '\uFF60';
}
