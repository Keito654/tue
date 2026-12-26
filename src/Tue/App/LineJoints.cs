using System.Text;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.App;

sealed class LineJoints
{
    [Flags]
    enum Arms : byte { None = 0, Up = 1, Down = 2, Left = 4, Right = 8, IsFlat = 16 }

    readonly Dictionary<(int X, int Y), Arms> _cells = [];

    public void AddHorizontal(int x, int y, int length)
    {
        for (var i = 0; i < length; i++) Add(x + i, y, Arms.IsFlat | (i > 0 ? Arms.Left : 0) | (i < length - 1 ? Arms.Right : 0));
    }

    public void AddVertical(int x, int y, int length)
    {
        for (var i = 0; i < length; i++) Add(x, y + i, (i > 0 ? Arms.Up : 0) | (i < length - 1 ? Arms.Down : 0));
    }

    public void AddBox(Rectangle box)
    {
        AddHorizontal(box.X, box.Y, box.Width);
        AddHorizontal(box.X, box.Y + box.Height - 1, box.Width);
        AddVertical(box.X, box.Y, box.Height);
        AddVertical(box.X + box.Width - 1, box.Y, box.Height);
    }

    public IEnumerable<(int X, int Y, Rune Glyph)> In(LineGlyphs lines) => _cells.Select(cell => (cell.Key.X, cell.Key.Y, Glyph(cell.Value, lines)));

    void Add(int x, int y, Arms arms) => _cells[(x, y)] = _cells.GetValueOrDefault((x, y)) | arms;

    static Rune Glyph(Arms arms, LineGlyphs lines) => (arms & ~Arms.IsFlat) switch
    {
        Arms.Up | Arms.Down | Arms.Left | Arms.Right => lines.Cross,
        Arms.Down | Arms.Left | Arms.Right => lines.TeeTop,
        Arms.Up | Arms.Left | Arms.Right => lines.TeeBottom,
        Arms.Up | Arms.Down | Arms.Right => lines.TeeLeft,
        Arms.Up | Arms.Down | Arms.Left => lines.TeeRight,
        Arms.Down | Arms.Right => lines.TopLeft,
        Arms.Down | Arms.Left => lines.TopRight,
        Arms.Up | Arms.Right => lines.BottomLeft,
        Arms.Up | Arms.Left => lines.BottomRight,
        Arms.Left | Arms.Right or Arms.Left or Arms.Right => lines.Horizontal,
        Arms.None when arms.HasFlag(Arms.IsFlat) => lines.Horizontal,
        _ => lines.Vertical,
    };
}
