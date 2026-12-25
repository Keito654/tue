using System.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.App;

static class Boxes
{
    /// <summary>Draws the frame of a box that lies over the text, and clears what is inside.</summary>
    public static void DrawBox(this CellBuffer buffer, Rectangle r, Style inside)
    {
        if (r.Width < 2 || r.Height < 2) return;
        var (lines, frame) = (Palette.Lines, Palette.Base.WithForeground(Palette.Border));
        for (var y = r.Y; y < r.Bottom; y++)
        {
            var (isTop, isBottom) = (y == r.Y, y == r.Bottom - 1);
            buffer.SetCell(r.X, y, isTop ? lines.TopLeft : isBottom ? lines.BottomLeft : lines.Vertical, frame);
            for (var x = r.X + 1; x < r.Right - 1; x++) buffer.SetCell(x, y, isTop || isBottom ? lines.Horizontal : new Rune(' '), isTop || isBottom ? frame : inside);
            buffer.SetCell(r.Right - 1, y, isTop ? lines.TopRight : isBottom ? lines.BottomRight : lines.Vertical, frame);
        }
    }
}
