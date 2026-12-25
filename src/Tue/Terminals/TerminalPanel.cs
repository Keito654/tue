using Tue.App;
using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.Terminals;

/// <summary>One terminal at a time. With several, a column on the left has their numbers.</summary>
sealed class TerminalPanel : Visual, IPanel, IFramed
{
    readonly Workbench _workbench;
    readonly TerminalNumbers _numbers;
    readonly List<TerminalPane> _panes = [];
    readonly State<int> _version = new(0);
    int _selected = -1;
    TerminalPane? _shown;

    public TerminalPanel(Workbench workbench)
    {
        _workbench = workbench;
        _numbers = new TerminalNumbers(() => (_panes.Count, _selected))
        {
            Select = Select,
            Close = at => Close(_panes[at]),
            Menu = () => Menu,
        };
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        AttachChild(_numbers);
    }

    public string Id => "terminal";
    public string Title => "ターミナル";
    public string Note => Current is { } pane ? $"{_selected + 1}: {pane.Title}" : "";
    public Visual View => this;
    public Visual FocusTarget => Current ?? (Visual)this;
    public Action Add => _workbench.Commands["terminal.new"].Run;
    public TerminalPane? Current => _selected >= 0 ? _panes[_selected] : null;

    public IEnumerable<MenuItem> Menu
    {
        get
        {
            string?[] ids = ["terminal.new", "terminal.newInEditor", "terminal.moveToEditor", null, "terminal.next", "terminal.prev", null, "terminal.fullscreen", "terminal.close"];
            return ids.Select(id => id is null ? MenuItem.Separator() : _workbench.Commands.Entry(id));
        }
    }

    public void OnShown()
    {
        if (_panes.Count == 0 && _workbench.IsBottomPanelVisible) Open(new TerminalPane(_workbench));
    }

    public void Open(TerminalPane pane)
    {
        pane.Retitled = _workbench.BottomPanels.Redraw;
        pane.Ended = () => Close(pane);
        pane.OwnerMenu = () => Menu;
        _panes.Insert(_selected + 1, pane);
        Show(_selected + 1);
    }

    public void Close(TerminalPane pane)
    {
        Remove(pane);
        pane.Stop();
    }

    public void Remove(TerminalPane pane)
    {
        if (_panes.IndexOf(pane) is not (>= 0 and var at)) return;
        var hadFocus = HasFocusWithin;
        if (_panes.Count == 1 && _workbench.BottomPanels.Current == this) _workbench.ShowBottomPanel(false);
        _panes.RemoveAt(at);
        Show(at < _selected || _selected == _panes.Count ? _selected - 1 : _selected);
        if (hadFocus && _shown is not null) _workbench.Focus(_shown);
    }

    public void Step(int step)
    {
        if (_panes.Count > 0) Select((_selected + step + _panes.Count) % _panes.Count);
    }

    void Select(int index)
    {
        Show(index);
        _workbench.Focus(_shown!);
    }

    void Show(int index)
    {
        _selected = index;
        if (_shown != Current)
        {
            if (_shown is not null) DetachChild(_shown);
            _shown = Current;
            if (_shown is not null) AttachChild(_shown);
        }
        _version.Value++;
        _workbench.BottomPanels.Redraw();
    }

    protected override int ChildrenCount => _shown is null ? 1 : 2;
    protected override Visual GetChild(int index) => index == 0 ? _numbers : _shown!;

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        _ = _version.Value;
        for (var i = 0; i < ChildrenCount; i++) GetChild(i).Measure(constraints);
        return SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);
    }

    int NumberCells => _panes.Count > 1 && Bounds.Width > 3 * TerminalNumbers.Cells ? TerminalNumbers.Cells : 0;

    protected override void ArrangeCore(in Rectangle r)
    {
        var (cells, line) = (NumberCells, NumberCells > 0 ? 1 : 0);
        _numbers.Arrange(r with { Width = cells });
        _shown?.Arrange(r with { X = r.X + cells + line, Width = r.Width - cells - line });
    }

    /// <summary>The panel is drawn again with its terminal, because the framework cuts wide characters at the edge of what it draws again. Beside the numbers that edge would go through the header and the text above the panel.</summary>
    protected override void RenderOverride(CellBuffer buffer) => _ = _shown?.Version;

    public void AddLines(FrameLines lines)
    {
        if (NumberCells > 0) lines.AddVertical(Bounds.X + NumberCells, Bounds.Y, Bounds.Height);
    }
}

/// <summary>The numbers of the open terminals, like "[>1]" and "[ 2]".</summary>
sealed class TerminalNumbers : Visual, IHasPointerShape
{
    public const int Cells = 4;

    readonly Func<(int Count, int Selected)> _state;

    public TerminalNumbers(Func<(int Count, int Selected)> state)
    {
        _state = state;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
    }

    public required Action<int> Select { get; init; }
    public required Action<int> Close { get; init; }
    public required Func<IEnumerable<MenuItem>> Menu { get; init; }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(Size.Zero, Size.Zero, new Size(Cells, int.MaxValue), 0, 1, 1, 1);

    /// <summary>The first number to show. The selected one is always in sight.</summary>
    int Top => Math.Max(0, _state().Selected - Bounds.Height + 1);

    protected override void RenderOverride(CellBuffer buffer)
    {
        var ((count, selected), top) = (_state(), Top);
        for (var i = top; i < count && i - top < Bounds.Height; i++)
        {
            var number = $"{(i == selected ? ">" : "")}{i + 1}";
            buffer.Write(Bounds.X, Bounds.Y + i - top, $"[{number,2}]", i == selected ? Palette.ActiveTab : Palette.InactiveTab);
        }
    }

    int? At(int y) => Top + y - Bounds.Y is var at && at < _state().Count ? at : null;

    public string? ShapeAt(int x, int y) => At(y) is null ? null : "pointer";

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.IsSecondReport() || At(e.UiY) is not { } at) return;
        e.Handled = true;
        if (e.Button == TerminalMouseButton.Middle) { Close(at); return; }
        Select(at);
        if (e.Button == TerminalMouseButton.Right) ContextMenu.Show(this, Menu(), e.UiX, e.UiY);
    }
}
