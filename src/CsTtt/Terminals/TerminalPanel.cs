using System.Text;
using CsTtt.App;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace CsTtt.Terminals;

/// <summary>The bottom panel: a row of terminal tabs and the selected terminal.</summary>
sealed class TerminalPanel : Visual, IPanel
{
    readonly Workbench _workbench;
    readonly TabStrip _strip;
    readonly Chip _add;
    readonly Chip _menu;
    readonly List<TerminalPane> _panes = [];
    readonly State<int> _version = new(0);
    int _selected = -1;
    TerminalPane? _shown;

    public TerminalPanel(Workbench workbench)
    {
        _workbench = workbench;
        _strip = new TabStrip(() => ([.. _panes.Select((p, i) => new TabLabel($"{i + 1}: {p.Title}"))], _selected, HasFocusWithin))
        {
            Select = Select,
            Close = i => Close(_panes[i]),
            Menu = i => { Select(i); return Menu; },
        };
        _add = new Chip("+", () => workbench.Commands["terminal.new"].Execute(this));
        _menu = new Chip("⋮", () => ContextMenuService.Show(this, Menu, Bounds.Right - 2, Bounds.Y));
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        AttachChild(_strip);
        AttachChild(_add);
        AttachChild(_menu);
    }

    public string Title => "ターミナル";
    public Visual View => this;
    public Visual FocusTarget => Current ?? (Visual)this;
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
        if (_panes.Count == 0) Add(new TerminalPane(_workbench));
    }

    public void Add(TerminalPane pane)
    {
        pane.Retitled = _strip.Redraw;
        pane.Ended = () => Close(pane);
        pane.OwnerMenu = Menu;
        _panes.Insert(_selected + 1, pane);
        Show(_selected + 1);
    }

    public void Close(TerminalPane pane)
    {
        Remove(pane);
        pane.Stop();
    }

    /// <summary>Takes a terminal out without ending its program. The panel hides with the last one.</summary>
    public void Remove(TerminalPane pane)
    {
        if (_panes.IndexOf(pane) is not (>= 0 and var at)) return;
        var hadFocus = HasFocusWithin;
        if (_panes.Count == 1) _workbench.ShowBottomPanel(false);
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
        _strip.Redraw();
    }

    protected override int ChildrenCount => _shown is null ? 3 : 4;
    protected override Visual GetChild(int index) => index switch { 0 => _strip, 1 => _add, 2 => _menu, _ => _shown! };

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        _ = _version.Value;
        for (var i = 0; i < ChildrenCount; i++) GetChild(i).Measure(constraints);
        return SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);
    }

    protected override void ArrangeCore(in Rectangle r)
    {
        base.ArrangeCore(r);
        var (chip, row) = (Math.Min(3, r.Width / 2), Math.Min(1, r.Height));
        _strip.Arrange(new Rectangle(r.X, r.Y, r.Width - 2 * chip, row));
        _add.Arrange(new Rectangle(r.Right - 2 * chip, r.Y, chip, row));
        _menu.Arrange(new Rectangle(r.Right - chip, r.Y, chip, row));
        _shown?.Arrange(new Rectangle(r.X, r.Y + 1, r.Width, Math.Max(0, r.Height - 1)));
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y, new Rune(' '), Palette.PanelBase);
    }
}
