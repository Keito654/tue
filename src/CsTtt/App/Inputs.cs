using CsTtt.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Text;

namespace CsTtt.App;

static class Clicks
{
    /// <summary>The library reports the second press of a double-click twice, first as a press and then as a double-click. Whatever acts on a press must leave this one out.</summary>
    public static bool IsSecondReport(this PointerEventArgs e) => e.ClickCount > 1;
}

sealed class DockRow : Visual
{
    const int MinFill = 10;

    readonly Visual[] _children;

    public DockRow(Visual fill, params Visual[] end)
    {
        _children = [fill, .. end];
        HorizontalAlignment = Align.Stretch;
        foreach (var child in _children) AttachChild(child);
    }

    protected override int ChildrenCount => _children.Length;
    protected override Visual GetChild(int index) => _children[index];

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        foreach (var child in _children) child.Measure(constraints);
        return SizeHints.Flex(new Size(0, 1), new Size(0, 1), new Size(int.MaxValue, 1), 1, 0, 1, 0);
    }

    protected override void ArrangeCore(in Rectangle r)
    {
        var right = r.Right;
        for (var i = _children.Length - 1; i > 0; i--)
        {
            var width = _children[i].DesiredSize.Width;
            if (right - width < r.X + MinFill) width = 0;
            _children[i].Arrange(new Rectangle(right - width, r.Y, width, 1));
            right -= width;
        }
        _children[0].Arrange(new Rectangle(r.X, r.Y, Math.Max(0, right - r.X), 1));
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y, new System.Text.Rune(' '), Palette.PanelBase);
    }
}

sealed class Chip : Visual
{
    readonly Func<string> _text;
    readonly Action _click;
    readonly Func<bool>? _isOn;

    public Chip(Func<string> text, Action click, Func<bool>? isOn = null) => (_text, _click, _isOn) = (text, click, isOn);
    public Chip(string text, Action click, Func<bool>? isOn = null) : this(() => text, click, isOn) { }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Fixed(new Size(CellText.Width(_text(), 4) + 2, 1));

    protected override void RenderOverride(CellBuffer buffer)
    {
        var on = _isOn?.Invoke() == true;
        var style = Palette.PanelBase.WithForeground(on || IsHovered ? Palette.Accent : Palette.Muted);
        if (on || IsHovered) style = style.WithBackground(Palette.Border);
        buffer.Write(Bounds.X, Bounds.Y, $" {_text()} ", style);
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button != TerminalMouseButton.Left) return;
        e.Handled = true;
        if (!e.IsSecondReport()) _click();
    }
}
