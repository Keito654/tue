using Tue.Editing;
using Tue.Settings;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.App;

interface IPanel
{
    /// <summary>The name that sidebar.panelOrder knows it by.</summary>
    string Id { get; }
    string Title { get; }
    Icon? Icon => null;
    /// <summary>A dot in front of the title tells that there is something to look at.</summary>
    bool HasNews => false;
    /// <summary>More about what the panel shows now, at the end of the header.</summary>
    string Note => "";
    Visual View { get; }
    Visual FocusTarget { get; }
    void OnShown() { }
    /// <summary>What the "+" in the header does. Without it there is none.</summary>
    Action? Add => null;
    IEnumerable<MenuItem> Menu => [];
}

/// <summary>Panels that share a place: a line, a row with their names, another line, and the one that is chosen. The sidebar is one of these, and so is what lies below the editors.</summary>
sealed class PanelDock : Visual, IFramed, IHasMenu
{
    const int HeaderRows = 3;

    readonly PanelHeader _header;
    readonly Chip _add;
    readonly Chip _menu;
    readonly List<IPanel> _panels = [];
    readonly State<int> _version = new(0);

    public PanelDock(Action<Visual> focus)
    {
        _header = new PanelHeader(this) { Select = panel => { Show(panel); focus(panel.FocusTarget); } };
        _add = new Chip(() => Icons.Add, () => Current?.Add?.Invoke());
        _menu = new Chip(() => Icons.More, OpenMenu);
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        AttachChild(_header);
        AttachChild(_add);
        AttachChild(_menu);
    }

    public Func<SidebarTabStyle> TabStyle { get; init; } = () => SidebarTabStyle.Label;
    public Func<string[]> Order { get; init; } = () => [];

    /// <summary>What the menu offers for each panel here, and a right click on a name.</summary>
    public required Func<IEnumerable<MenuItem>> CommonMenu { get; init; }

    public IPanel? Current { get; private set; }

    /// <summary>In the order of the settings. Those that it does not name follow as they came.</summary>
    public IReadOnlyList<IPanel> Panels
    {
        get
        {
            var order = Order();
            return [.. _panels.OrderBy(panel => Array.IndexOf(order, panel.Id) is >= 0 and var at ? at : int.MaxValue)];
        }
    }

    public void OpenMenu()
    {
        IEnumerable<MenuItem> items = Current?.Menu.ToArray() is { Length: > 0 } own ? [.. own, MenuItem.Separator(), .. CommonMenu()] : CommonMenu();
        ContextMenu.Show(this, items, Bounds.Right - 2, Bounds.Y + 2);
    }

    public void Add(IPanel panel)
    {
        _panels.Add(panel);
        if (Current is null) Show(panel);
        Redraw();
    }

    public void Remove(IPanel panel)
    {
        _panels.Remove(panel);
        if (Current == panel)
        {
            DetachChild(panel.View);
            Current = null;
            if (Panels is [var first, ..]) Show(first);
        }
        Redraw();
    }

    public void Show(IPanel panel)
    {
        if (Current != panel)
        {
            if (Current is not null) DetachChild(Current.View);
            Current = panel;
            AttachChild(panel.View);
            Redraw();
        }
        panel.OnShown();
    }

    /// <summary>The names, the dots or the order changed.</summary>
    public void Redraw()
    {
        _version.Value++;
        _header.Redraw();
    }

    protected override int ChildrenCount => Current is null ? 3 : 4;
    protected override Visual GetChild(int index) => index switch { 0 => _header, 1 => _add, 2 => _menu, _ => Current!.View };

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        _ = _version.Value;
        for (var i = 0; i < ChildrenCount; i++) GetChild(i).Measure(constraints);
        return SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);
    }

    protected override void ArrangeCore(in Rectangle r)
    {
        var (row, height) = (r.Y + 1, Math.Clamp(r.Height - 1, 0, 1));
        var menu = Math.Min(3, r.Width);
        var add = Current?.Add is null ? 0 : Math.Min(3, r.Width - menu);
        _header.Arrange(new Rectangle(r.X, row, r.Width - menu - add, height));
        _add.Arrange(new Rectangle(r.Right - menu - add, row, add, height));
        _menu.Arrange(new Rectangle(r.Right - menu, row, menu, height));
        Current?.View.Arrange(new Rectangle(r.X, r.Y + HeaderRows, r.Width, Math.Max(0, r.Height - HeaderRows)));
    }

    public void AddLines(FrameLines lines)
    {
        lines.AddHorizontal(Bounds.X, Bounds.Y, Bounds.Width);
        lines.AddHorizontal(Bounds.X, Bounds.Y + HeaderRows - 1, Bounds.Width);
        lines.Add(Current?.View, Bounds);
    }
}

/// <summary>The names of the panels in a dock. Those that find no room are in the list behind "»", but never the chosen one.</summary>
sealed class PanelHeader : Visual, IHasPointerShape
{
    const int MoreCells = 3;

    readonly PanelDock _dock;
    readonly State<int> _version = new(0);

    public PanelHeader(PanelDock dock)
    {
        _dock = dock;
        HorizontalAlignment = Align.Stretch;
    }

    public required Action<IPanel> Select { get; init; }

    public void Redraw() => _version.Value++;

    static string LabelOf(IPanel panel, SidebarTabStyle style) => (panel.Icon, style) switch
    {
        (null, _) or (_, SidebarTabStyle.Label) => panel.Title,
        (var icon, SidebarTabStyle.Icon) => icon,
        var (icon, _) => $"{icon} {panel.Title}",
    };

    (List<(IPanel Panel, string Label, int Start, int End)> Shown, List<IPanel> Hidden) Place()
    {
        var tabs = _dock.Panels.Select(panel => (Panel: panel, Label: LabelOf(panel, _dock.TabStyle()))).Select(tab => (tab.Panel, tab.Label, Width: CellText.Width(tab.Label, 4) + 2 + (tab.Panel.HasNews ? 2 : 0))).ToArray();
        var room = Bounds.Width;
        if (tabs.Sum(tab => tab.Width) > room) room -= MoreCells;
        room -= tabs.Where(tab => tab.Panel == _dock.Current).Sum(tab => tab.Width);
        var (shown, hidden, x) = (new List<(IPanel, string, int, int)>(), new List<IPanel>(), Bounds.X);
        foreach (var (panel, label, width) in tabs)
        {
            if (panel != _dock.Current && width > room) { hidden.Add(panel); continue; }
            if (panel != _dock.Current) room -= width;
            shown.Add((panel, label, x, x += width));
        }
        return (shown, hidden);
    }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(new Size(0, 1), new Size(0, 1), new Size(int.MaxValue, 1), 1, 0, 1, 0);

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        var ((shown, hidden), end) = (Place(), Bounds.X);
        var limit = Bounds.Right - (hidden.Count > 0 ? MoreCells : 0);
        foreach (var (panel, label, start, next) in shown)
        {
            var (x, style) = (start + 1, panel == _dock.Current ? Palette.ActiveTab : Palette.InactiveTab);
            if (panel.HasNews)
            {
                buffer.Write(x, Bounds.Y, Icons.Dirty, style.WithForeground(Palette.Warning));
                x += 2;
            }
            buffer.Write(x, Bounds.Y, CellText.Fit(label, Math.Max(0, limit - x)), style);
            end = next;
        }
        if (hidden.Count > 0) buffer.Write(Bounds.Right - 2, Bounds.Y, "»", hidden.Exists(panel => panel.HasNews) ? Palette.InactiveTab.WithForeground(Palette.Warning) : Palette.InactiveTab);
        else if (_dock.Current?.Note is { Length: > 0 } note && CellText.Fit(note, Math.Max(0, Bounds.Right - end - 3)) is { Length: > 1 } fitting)
            buffer.Write(Bounds.Right - 1 - CellText.Width(fitting, 4), Bounds.Y, fitting, Palette.InactiveTab);
    }

    public string? ShapeAt(int x, int y) => Place() is var (shown, hidden) && (shown.Exists(tab => x >= tab.Start && x < tab.End) || hidden.Count > 0 && x >= Bounds.Right - MoreCells) ? "pointer" : null;

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button is not (TerminalMouseButton.Left or TerminalMouseButton.Right)) return;
        e.Handled = true;
        if (e.IsSecondReport()) return;
        var (shown, hidden) = Place();
        if (hidden.Count > 0 && e.UiX >= Bounds.Right - MoreCells)
            ContextMenu.Show(this, hidden.Select(other => new MenuItem((other.HasNews ? $"{Icons.Dirty} " : "") + LabelOf(other, _dock.TabStyle() == SidebarTabStyle.Icon ? SidebarTabStyle.LabelIcon : _dock.TabStyle()), () => Select(other))), Bounds.Right - 2, Bounds.Y + 1);
        else if (shown.Find(tab => e.UiX >= tab.Start && e.UiX < tab.End).Panel is { } panel)
        {
            Select(panel);
            if (e.Button == TerminalMouseButton.Right) ContextMenu.Show(this, _dock.CommonMenu(), e.UiX, e.UiY);
        }
    }
}
