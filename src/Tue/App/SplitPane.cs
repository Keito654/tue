using System.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.App;

sealed class SplitPane : Visual
{
    public enum Sizing { Ratio, First, Second }

    readonly State<double> _size;
    readonly State<int> _shown = new(0);
    readonly State<int> _drawn = new(0);
    readonly bool _sideBySide;
    readonly Sizing _sizing;
    Visual? _first;
    Visual? _second;
    bool _dragging;
    bool _isRedrawing;

    public SplitPane(bool sideBySide, Sizing sizing, double size)
    {
        (_sideBySide, _sizing, _size) = (sideBySide, sizing, new State<double>(size));
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        AddHandler(KeyDownEvent, (_, _) => Used?.Invoke(), handledEventsToo: true);
        AddHandler(PasteEvent, (_, _) => Used?.Invoke(), handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => Used?.Invoke(), handledEventsToo: true);
    }

    /// <summary>Something inside got a click, a paste or a key that is no command.</summary>
    public event Action? Used;

    public Visual? First { get => _first; set { Replace(ref _first, value); _shown.Value++; } }
    public Visual? Second { get => _second; set { Replace(ref _second, value); _shown.Value++; } }
    public bool IsSideBySide => _sideBySide;
    public double PaneSize { get => _size.Value; set => _size.Value = value; }

    public void Redraw()
    {
        if (_isRedrawing) return;
        _isRedrawing = true;
        _drawn.Value++;
    }

    void Replace(ref Visual? field, Visual? value)
    {
        if (ReferenceEquals(field, value)) return;
        if (field is not null) DetachChild(field);
        field = value;
        if (value is not null) AttachChild(value);
    }

    protected override int ChildrenCount => (_first is null ? 0 : 1) + (_second is null ? 0 : 1);
    protected override Visual GetChild(int index) => index == 0 ? _first ?? _second! : _second!;

    bool HasBoth => _first is { IsVisible: true } && _second is { IsVisible: true };
    int Length => _sideBySide ? Bounds.Width : Bounds.Height;

    int FirstLength(int length)
    {
        var wanted = _sizing switch
        {
            Sizing.First => (int)_size.Value,
            Sizing.Second => length - 1 - (int)_size.Value,
            _ => (int)Math.Round((length - 1) * _size.Value),
        };
        return Math.Clamp(wanted, Math.Min(3, length), Math.Max(3, length - 4));
    }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        _ = _shown.Value;
        _first?.Measure(constraints);
        _second?.Measure(constraints);
        return SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);
    }

    protected override void ArrangeCore(in Rectangle r)
    {
        _ = _shown.Value;
        if (!HasBoth)
        {
            if (_first is not null) _first.Arrange(_first.IsVisible ? r : new Rectangle(r.X, r.Y, 0, 0));
            if (_second is not null) _second.Arrange(_second.IsVisible ? r : new Rectangle(r.X, r.Y, 0, 0));
            return;
        }
        var at = FirstLength(_sideBySide ? r.Width : r.Height);
        _first!.Arrange(_sideBySide ? r with { Width = at } : r with { Height = at });
        _second!.Arrange(_sideBySide
            ? new Rectangle(r.X + at + 1, r.Y, Math.Max(0, r.Width - at - 1), r.Height)
            : new Rectangle(r.X, r.Y + at + 1, r.Width, Math.Max(0, r.Height - at - 1)));
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _drawn.Value;
        _isRedrawing = false;
        if (!HasBoth) return;
        var at = FirstLength(Length);
        var style = Palette.Base.WithForeground(IsHovered || _dragging ? Palette.BorderHover : Palette.Border);
        if (_sideBySide) for (var y = 0; y < Bounds.Height; y++) buffer.SetCell(Bounds.X + at, Bounds.Y + y, Palette.Lines.Vertical, style);
        else for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y + at, Palette.Lines.Horizontal, style);
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button != TerminalMouseButton.Left || !HasBoth || !ReferenceEquals(e.OriginalSource, this)) return;
        e.Handled = _dragging = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (!_dragging) return;
        e.Handled = true;
        var at = _sideBySide ? e.UiX - Bounds.X : e.UiY - Bounds.Y;
        _size.Value = _sizing switch
        {
            Sizing.First => Math.Clamp(at, 3, Math.Max(3, Length - 4)),
            Sizing.Second => Math.Clamp(Length - 1 - at, 3, Math.Max(3, Length - 4)),
            _ => Math.Clamp((double)at / Math.Max(1, Length - 1), 0.05, 0.95),
        };
    }

    protected override void OnPointerReleased(PointerEventArgs e) => _dragging = false;
}
