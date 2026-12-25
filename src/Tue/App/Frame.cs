using System.Text;
using Tue.Editing;
using Tue.Settings;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.App;

/// <summary>A part of the window that leaves room for lines. The one <see cref="Frame"/> around all parts draws them, so that they join.</summary>
interface IFramed
{
    /// <summary>How many rows at a top corner stay open, because tabs stand there instead of a line.</summary>
    int OpenRows(bool atLeft) => 0;
    void AddLines(FrameLines lines);
}

/// <summary>Collects the lines of all parts. A line that ends next to one across joins it, so each part knows only its own rectangle.</summary>
sealed class FrameLines(Rectangle area)
{
    readonly List<(int X, int Y, int Length, bool Joins)> _horizontal = [];
    readonly List<(int X, int Y, int Length)> _vertical = [];
    readonly List<(Rectangle Area, Tone Color)> _colors = [];
    Rectangle _area = area;

    /// <param name="joins">False for the top of a tab, which stands apart from the lines next to it.</param>
    public void AddHorizontal(int x, int y, int length, bool joins = true)
    {
        var end = Math.Min(x + length, _area.Right);
        x = Math.Max(x, _area.X);
        if (end > x && y >= _area.Y && y < _area.Bottom) _horizontal.Add((x, y, end - x, joins));
    }

    public void AddVertical(int x, int y, int length)
    {
        var end = Math.Min(y + length, _area.Bottom);
        y = Math.Max(y, _area.Y);
        if (end > y && x >= _area.X && x < _area.Right) _vertical.Add((x, y, end - y));
    }

    /// <summary>Colors the lines in an area. The last call for a cell counts.</summary>
    public void Color(Rectangle area, Tone color) => _colors.Add((area, color));

    /// <summary>Adds the lines of a part without what lies outside of the area, as while it slides in.</summary>
    public void Add(Visual? part, Rectangle area)
    {
        if (part is not IFramed framed) return;
        var outer = _area;
        var (x, y) = (Math.Max(outer.X, area.X), Math.Max(outer.Y, area.Y));
        _area = new(x, y, Math.Min(outer.Right, area.Right) - x, Math.Min(outer.Bottom, area.Bottom) - y);
        framed.AddLines(this);
        _area = outer;
    }

    public void Draw(CellBuffer buffer)
    {
        var (flat, upright, joints) = (new HashSet<(int, int)>(), new HashSet<(int, int)>(), new LineJoints());
        foreach (var (x, y, length, _) in _horizontal) for (var i = 0; i < length; i++) flat.Add((x + i, y));
        foreach (var (x, y, length) in _vertical) for (var i = 0; i < length; i++) upright.Add((x, y + i));
        foreach (var (x, y, length, joins) in _horizontal)
        {
            var (before, after) = (joins && upright.Contains((x - 1, y)) ? 1 : 0, joins && upright.Contains((x + length, y)) ? 1 : 0);
            joints.AddHorizontal(x - before, y, before + length + after);
        }
        foreach (var (x, y, length) in _vertical)
        {
            var (before, after) = (flat.Contains((x, y - 1)) ? 1 : 0, flat.Contains((x, y + length)) ? 1 : 0);
            joints.AddVertical(x, y - before, before + length + after);
        }
        foreach (var (x, y, glyph) in joints.In(Palette.Lines))
        {
            var color = Palette.Border;
            foreach (var (area, tone) in _colors) if (area.Contains(x, y)) color = tone;
            buffer.SetCell(x, y, glyph, Palette.Base.WithForeground(color));
        }
    }
}

/// <summary>Everything between the menu bar and the status bar, in one frame that its parts share.</summary>
sealed class Frame : Visual
{
    readonly Visual _content;
    readonly Edge _edge = new();
    readonly State<int> _drawn = new(0);
    bool _isRedrawing;

    public Frame(Visual content)
    {
        _content = content;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        AttachChild(content);
        AttachChild(_edge);
        AddHandler(PasteEvent, (_, _) => Used?.Invoke(), handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => Used?.Invoke(), handledEventsToo: true);
    }

    /// <summary>Something inside got a click or a paste.</summary>
    public event Action? Used;

    public required Func<AppearanceSettings> Look { get; init; }

    public static Frame? Around(Visual visual)
    {
        var above = visual.Parent;
        while (above is not (null or Frame)) above = above.Parent;
        return above as Frame;
    }

    public void Redraw()
    {
        if (_isRedrawing) return;
        _isRedrawing = true;
        _drawn.Value++;
    }

    protected override int ChildrenCount => 2;
    protected override Visual GetChild(int index) => index == 0 ? _content : _edge;

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        var inside = new LayoutConstraints(0, Math.Max(0, constraints.MaxWidth - 2), 0, Math.Max(0, constraints.MaxHeight - 1));
        _content.Measure(inside);
        _edge.Measure(inside);
        return SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);
    }

    protected override void ArrangeCore(in Rectangle r)
    {
        var inside = new Rectangle(r.X + 1, r.Y, Math.Max(0, r.Width - 2), Math.Max(0, r.Height - 1));
        _content.Arrange(inside);
        _edge.Arrange(inside.Width > 0 ? inside with { X = inside.Right - 1, Width = 1 } : inside);
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _drawn.Value;
        _isRedrawing = false;
        buffer.ClearCurrentClip(Palette.Base);
        var (r, lines) = (Bounds, new FrameLines(Bounds));
        foreach (var (x, atLeft) in ((int, bool)[])[(r.X, true), (r.Right - 1, false)])
        {
            var open = (_content as IFramed)?.OpenRows(atLeft) ?? 0;
            lines.AddVertical(x, r.Y + open, r.Height - open);
        }
        lines.AddHorizontal(r.X, r.Bottom - 1, r.Width);
        lines.Add(_content, r);
        lines.Draw(buffer);
    }
}

/// <summary>Clears the wide characters that a panel sliding past the right end of the frame leaves half inside. A terminal would show the other half over the line, and the framework would not know that the line is gone.</summary>
sealed class Edge : Visual
{
    public Edge()
    {
        IsHitTestVisible = false;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
    }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(Size.Zero, Size.Zero, new Size(1, int.MaxValue), 0, 1, 1, 1);

    protected override void RenderOverride(CellBuffer buffer)
    {
        for (var y = Bounds.Y; y < Bounds.Bottom; y++)
            if (buffer.GetCell(Bounds.X, y) is var cell && CellText.WidthOf(cell.Grapheme ?? cell.Rune.ToString()) > 1) buffer.SetCell(Bounds.X, y, new Rune(' '), cell.Style);
    }
}
