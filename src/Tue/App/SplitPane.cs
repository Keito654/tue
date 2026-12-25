using System.Diagnostics;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.App;

sealed class SplitPane : Visual, IFramed, IHasPointerShape
{
    /// <summary>A ratio shares the space. The others keep the length of one side, and that side can be closed.</summary>
    public enum Sizing { Ratio, First, Second }

    static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(300);
    static readonly TimeSpan FrameTime = TimeSpan.FromMilliseconds(16);

    readonly State<double> _size;
    readonly State<int> _shown = new(0);
    readonly State<bool> _isHot = new(false);
    /// <summary>How much of the closable side is out while it slides.</summary>
    readonly State<double> _share = new(1);
    readonly Sizing _sizing;
    bool _sideBySide;
    Visual? _first;
    Visual? _second;
    bool _dragging;
    /// <summary>Whether the user chose the size here. Any other size has to leave a third to the other side.</summary>
    readonly State<bool> _isChosen = new(false);
    bool _isOverGrip;
    int _slide;

    public SplitPane(bool sideBySide, Sizing sizing, double size)
    {
        (_sideBySide, _sizing, _size) = (sideBySide, sizing, new State<double>(size));
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        AddHandler(PointerMovedEvent, (_, e) => Hover(Grip.Contains(e.UiX, e.UiY)), handledEventsToo: true);
    }

    /// <summary>The lines belong to the frame around the body, and parts above each other have no row between them: the line at the top of the lower one divides them.</summary>
    public bool IsFramed { get; init; }

    public Visual? First { get => _first; set { Replace(ref _first, value); _shown.Value++; } }
    public Visual? Second { get => _second; set { Replace(ref _second, value); _shown.Value++; } }
    public bool IsSideBySide { get => _sideBySide; set { _sideBySide = value; _shown.Value++; } }
    public double PaneSize { get => _size.Value; set => (_isChosen.Value, _size.Value) = (false, value); }

    void Replace(ref Visual? field, Visual? value)
    {
        if (ReferenceEquals(field, value)) return;
        if (field is not null) DetachChild(field);
        field = value;
        if (value is not null) AttachChild(value);
    }

    bool Has(Visual? part) => part is not null && part.Parent == this;

    protected override int ChildrenCount => (Has(_first) ? 1 : 0) + (Has(_second) ? 1 : 0);
    protected override Visual GetChild(int index) => index == 0 && Has(_first) ? _first! : _second!;

    bool HasBoth => _first is { IsVisible: true } && _second is { IsVisible: true };
    int Gap => _sideBySide || !IsFramed ? 1 : 0;

    int FirstLength(int length)
    {
        var room = Math.Max(0, length - Gap);
        // A panel in the frame spends three rows on lines and its header.
        var least = Math.Min(IsFramed && !_sideBySide ? 5 : 3, room / 2);
        var wanted = _sizing switch
        {
            Sizing.First => (int)_size.Value,
            Sizing.Second => room - (int)_size.Value,
            _ => (int)Math.Round(room * _size.Value),
        };
        var rest = _isChosen.Value ? least : Math.Max(least, room / 3);
        return _sizing == Sizing.First ? Math.Clamp(wanted, least, room - rest) : Math.Clamp(wanted, _sizing == Sizing.Second ? rest : least, room - least);
    }

    /// <summary>Where the parts lie. The second one keeps its size while it slides, so that a terminal in it need not follow every step.</summary>
    (Rectangle First, Rectangle Second) Place(Rectangle r)
    {
        var length = _sideBySide ? r.Width : r.Height;
        var full = FirstLength(length);
        var at = _sizing switch
        {
            Sizing.First => Math.Max(0, (int)Math.Round((full + Gap) * _share.Value) - Gap),
            Sizing.Second => length - (int)Math.Round((length - full) * _share.Value),
            _ => full,
        };
        var rest = Math.Max(0, length - (_sizing == Sizing.Second ? full : at) - Gap);
        return _sideBySide
            ? (r with { Width = at }, r with { X = r.X + at + Gap, Width = rest })
            : (r with { Height = at }, r with { Y = r.Y + at + Gap, Height = rest });
    }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        _ = _shown.Value;
        // Text that wraps has to know how wide its part is, not the window.
        var all = new Rectangle(0, 0, constraints.MaxWidth, constraints.MaxHeight);
        var (first, second) = HasBoth ? Place(all) : (all, all);
        if (Has(_first)) _first!.Measure(new LayoutConstraints(0, first.Width, 0, first.Height));
        if (Has(_second)) _second!.Measure(new LayoutConstraints(0, second.Width, 0, second.Height));
        return SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);
    }

    protected override void ArrangeCore(in Rectangle r)
    {
        _ = _shown.Value;
        var none = new Rectangle(r.X, r.Y, 0, 0);
        var (first, second) = HasBoth ? Place(r) : (r, r);
        if (Has(_first)) _first!.Arrange(_first.IsVisible ? first : none);
        if (Has(_second)) _second!.Arrange(_second.IsVisible ? second : none);
    }

    public int OpenRows(bool atLeft)
    {
        var part = !HasBoth ? _first is { IsVisible: true } ? _first : _second : _sideBySide && !atLeft ? _second : _first;
        return (part as IFramed)?.OpenRows(atLeft) ?? 0;
    }

    public void AddLines(FrameLines lines)
    {
        if (!HasBoth)
        {
            foreach (var part in (Visual?[])[_first, _second]) if (part is { IsVisible: true }) lines.Add(part, Bounds);
            return;
        }
        var (first, second) = Place(Bounds);
        lines.Add(_first, first);
        lines.Add(_second, second);
        if (_sideBySide && first.Width > 0)
        {
            var open = Math.Min((_first as IFramed)?.OpenRows(atLeft: false) ?? 0, (_second as IFramed)?.OpenRows(atLeft: true) ?? 0);
            lines.AddVertical(first.Right, Bounds.Y + open, Bounds.Height - open);
        }
        if (IsMarked) lines.Color(_sideBySide ? Grip with { Y = Bounds.Y - 1, Height = Bounds.Height + 2 } : Grip with { X = Bounds.X - 1, Width = Bounds.Width + 2 }, Palette.BorderHover);
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        if (IsFramed || !HasBoth) return;
        var (style, grip) = (Palette.Base.WithForeground(IsMarked ? Palette.BorderHover : Palette.Border), Grip);
        for (var y = grip.Y; y < grip.Bottom; y++)
            for (var x = grip.X; x < grip.Right; x++) buffer.SetCell(x, y, _sideBySide ? Palette.Lines.Vertical : Palette.Lines.Horizontal, style);
    }

    /// <summary>The cells to drag the divider by.</summary>
    Rectangle Grip
    {
        get
        {
            if (!HasBoth) return default;
            var first = Place(Bounds).First;
            if (_sideBySide) return new(first.Right, Bounds.Y, 1, Bounds.Height);
            return new(Bounds.X, first.Bottom + (IsFramed ? (_second as IFramed)?.OpenRows(atLeft: true) ?? 0 : 0), Bounds.Width, 1);
        }
    }

    public string? ShapeAt(int x, int y) => _dragging || Grip.Contains(x, y) ? _sideBySide ? "ew-resize" : "ns-resize" : null;

    bool IsMarked => _isHot.Value && Frame.Around(this)?.Look().HighlightDividers == true;

    void Hover(bool isOver)
    {
        if (_isOverGrip == isOver) return;
        _isOverGrip = isOver;
        if (!isOver) { if (!_dragging) _isHot.Value = false; return; }
        if (App is not { } app) return;
        _ = Task.Delay(HoverDelay).ContinueWith(_ => app.Post(() => { if (_isOverGrip) _isHot.Value = true; }), TaskScheduler.Default);
    }

    protected override void OnHoveredChanged(bool value)
    {
        if (!value) Hover(false);
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button != TerminalMouseButton.Left || !Grip.Contains(e.UiX, e.UiY)) return;
        e.Handled = _dragging = true;
        if (_share.Value < 1) { _slide++; _share.Value = 1; IsOpen = true; }
        _isHot.Value = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (!_dragging) return;
        e.Handled = true;
        var length = _sideBySide ? Bounds.Width : Bounds.Height;
        var at = _sideBySide ? e.UiX - Bounds.X : e.UiY - Bounds.Y - (Grip.Y - Place(Bounds).First.Bottom);
        var room = Math.Max(1, length - Gap);
        _isChosen.Value = true;
        _size.Value = _sizing switch
        {
            Sizing.First => Math.Clamp(at, 3, Math.Max(3, room - 3)),
            Sizing.Second => Math.Clamp(room - at, 3, Math.Max(3, room - 3)),
            _ => Math.Clamp((double)at / room, 0.05, 0.95),
        };
    }

    protected override void OnPointerReleased(PointerEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        _isOverGrip = Grip.Contains(e.UiX, e.UiY);
        if (!_isOverGrip) _isHot.Value = false;
    }

    /// <summary>Makes the closable side longer by some cells.</summary>
    public void Resize(int step)
    {
        if (!HasBoth) return;
        var (first, second) = Place(Bounds);
        var side = _sizing == Sizing.First ? first : second;
        (_isChosen.Value, _size.Value) = (true, Math.Max(3, (_sideBySide ? side.Width : side.Height) + step));
    }

    Visual? Side => _sizing == Sizing.First ? _first : _second;

    /// <summary>Whether the closable side is out or on its way there.</summary>
    public bool IsOpen { get; private set; } = true;

    public void Open(bool isOpen, TimeSpan duration = default)
    {
        if (IsOpen == isOpen) return;
        IsOpen = isOpen;
        var (id, side) = (++_slide, Side!);
        if (duration <= TimeSpan.Zero || App is not { } app) { Finish(); return; }
        if (isOpen && !side.IsVisible)
        {
            _share.Value = 0;
            Show(true);
        }
        var (from, to, start) = (_share.Value, isOpen ? 1.0 : 0.0, Stopwatch.GetTimestamp());
        // After a change of mind only the way back is left.
        duration *= Math.Abs(to - from);
        Step();

        void Step()
        {
            if (id != _slide) return;
            var time = Stopwatch.GetElapsedTime(start) / duration;
            if (time >= 1 || double.IsNaN(time)) { Finish(); return; }
            _share.Value = from + (to - from) * (1 - Math.Pow(1 - time, 3));
            _ = Task.Delay(FrameTime).ContinueWith(_ => app.Post(Step), TaskScheduler.Default);
        }

        void Finish()
        {
            _share.Value = 1;
            Show(isOpen);
        }

        // Out of sight it also leaves the window. The framework would draw what lies in its old place again whenever something in it
        // changes, and cut the wide characters there in two.
        void Show(bool isVisible)
        {
            side.IsVisible = isVisible;
            if (isVisible == Has(side)) return;
            if (isVisible) AttachChild(side); else DetachChild(side);
            _shown.Value++;
        }
    }
}
