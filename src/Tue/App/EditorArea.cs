using Tue.Editing;
using Tue.Settings;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.App;

sealed partial class EditorGroup : Visual, IFramed, IHasMenu
{
    /// <summary>With fewer rows than this, the text needs those that the tabs would take.</summary>
    const int LeastRowsWithTabs = 6;

    readonly EditorArea _area;
    readonly TabStrip _strip;
    readonly Chip _menu;
    readonly Welcome _welcome;
    readonly List<Tab> _tabs = [];
    readonly State<int> _version = new(0);
    /// <summary>Whether tabs that hide by themselves are out, and whether they soon should be.</summary>
    readonly State<bool> _hasTabsOut = new(false);
    bool _wantsTabsOut;
    Visual _content;

    public EditorGroup(EditorArea area)
    {
        _area = area;
        Find = new FindBar(() => Current?.Editor, area.Focus);
        _strip = new TabStrip(() => _tabs.Count == 0 ? ([new TabLabel("ようこそ", CanClose: false)], 0) : ([.. _tabs.Select(LabelOf)], Selected))
        {
            Select = i => { if (_tabs.Count > 0) Select(i); area.Focus(FocusTarget); },
            Close = i => area.RequestClose(this, _tabs[i]),
            Pin = i => { if (_tabs.Count == 0) return; _tabs[i].IsPreview = false; Redraw(); },
            Move = Move,
            Menu = i => { if (_tabs.Count > 0) Select(i); return area.TabMenu(this, _tabs.ElementAtOrDefault(i)); },
            IsHighlighted = () => area.IsActiveMarked && area.Active == this,
        };
        _menu = new Chip(() => Icons.More, OpenMenu);
        _content = _welcome = new Welcome(area.CommandTable);
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        AttachChild(_strip);
        AttachChild(_menu);
        AttachChild(Find.View);
        AttachChild(_welcome);
        AddHandler(PointerMovedEvent, (_, e) => WatchTopEdge(e.UiX, e.UiY), handledEventsToo: true);
    }

    static TabLabel LabelOf(Tab tab) => new(tab.Title, tab.Document?.Path is { } path ? Icons.OfFile(Path.GetFileName(path)) : null, tab.IsDirty, tab.IsPreview);

    public FindBar Find { get; }
    public IReadOnlyList<Tab> Tabs => _tabs;
    public int Selected { get; private set; } = -1;
    public Tab? Current => Selected >= 0 ? _tabs[Selected] : null;
    public Visual FocusTarget => Current?.FocusTarget ?? _welcome;

    public void Redraw()
    {
        _strip.Redraw();
        _version.Value++;
    }

    public void Add(Tab tab)
    {
        tab.Changed += OnTabChanged;
        if (tab.IsPreview && _tabs.FindIndex(t => t.IsPreview && !t.IsDirty) is >= 0 and var preview)
        {
            Release(_tabs[preview]);
            _tabs[preview] = tab;
            Select(preview);
            return;
        }
        _tabs.Insert(Selected + 1, tab);
        Select(Selected + 1);
    }

    /// <param name="close">False for a tab that goes on in another group.</param>
    public void Remove(Tab tab, bool close = true)
    {
        var at = _tabs.IndexOf(tab);
        if (at < 0) return;
        _tabs.RemoveAt(at);
        Release(tab, close);
        Select(at < Selected ? Selected - 1 : Math.Min(Selected, _tabs.Count - 1));
    }

    void Release(Tab tab, bool close = true)
    {
        tab.Changed -= OnTabChanged;
        if (ReferenceEquals(_content, tab.View)) SetContent(_welcome);
        if (close) tab.OnClosed();
    }

    public void Select(int index)
    {
        Selected = _tabs.Count == 0 ? -1 : Math.Clamp(index, 0, _tabs.Count - 1);
        SetContent(Current?.View ?? _welcome);
        Find.OnEditorChanged();
        Redraw();
        _area.OnSelectionChanged(this);
    }

    void SetContent(Visual view)
    {
        if (ReferenceEquals(_content, view)) return;
        DetachChild(_content);
        _content = view;
        AttachChild(view);
    }

    void OnTabChanged()
    {
        foreach (var tab in _tabs) if (tab.IsDirty) tab.IsPreview = false;
        _strip.Redraw();
        _area.OnTabChanged();
    }

    protected override int ChildrenCount => 4;
    protected override Visual GetChild(int index) => index switch { 0 => _strip, 1 => _menu, 2 => _content, _ => Find.View };

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        _ = _version.Value;
        for (var i = 0; i < ChildrenCount; i++) GetChild(i).Measure(constraints);
        return SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);
    }

    protected override void ArrangeCore(in Rectangle r)
    {
        var hasTabs = r.Height >= LeastRowsWithTabs && _area.TabBarStyle() switch { TabBarStyle.Hidden => false, TabBarStyle.AutoHide => _hasTabsOut.Value, _ => true };
        var top = Math.Min(r.Height, hasTabs ? TabStrip.Rows : 1);
        var menu = hasTabs ? Math.Min(3, r.Width) : 0;
        _strip.Arrange(r with { Height = top });
        _menu.Arrange(new Rectangle(r.Right - menu, r.Y + 1, menu, Math.Min(menu, 1)));
        var content = new Rectangle(r.X, r.Y + top, r.Width, r.Height - top);
        _content.Arrange(content);
        Find.View.Arrange(Find.PlaceOn(content));
    }

    public int OpenRows(bool atLeft) => _strip.Bounds.Height == TabStrip.Rows ? TabStrip.Rows - 1 : 0;

    public void AddLines(FrameLines lines)
    {
        lines.Add(_strip, Bounds);
        lines.Add(_content, Bounds);
    }

    void WatchTopEdge(int x, int y)
    {
        // Once the tabs are out, a pointer that slips off by one cell keeps them.
        var reach = _hasTabsOut.Value ? TabStrip.Rows + 1 : 1;
        WantTabsOut(_strip.IsPressed || y >= Bounds.Y && y < Bounds.Y + reach && x >= Bounds.X && x < Bounds.Right);
    }

    protected override void OnHoveredChanged(bool value)
    {
        if (!value) WantTabsOut(false);
    }

    void WantTabsOut(bool isOut)
    {
        if (_wantsTabsOut == isOut || _area.TabBarStyle() != TabBarStyle.AutoHide || App is not { } app) return;
        _wantsTabsOut = isOut;
        _ = Task.Delay(isOut ? 50 : 100).ContinueWith(_ => app.Post(() => { if (_wantsTabsOut == isOut) _hasTabsOut.Value = isOut; }), TaskScheduler.Default);
    }

    protected override void OnPointerPressed(PointerEventArgs e) => _area.Active = this;
}

sealed partial class EditorArea : Visual, IFramed
{
    const int MaxGroups = 16;

    readonly Action<Visual> _focus;
    readonly State<int> _version = new(0);
    Visual _root;
    EditorGroup _active;

    public EditorArea(CommandTable commands, Action<Visual> focus)
    {
        (_focus, CommandTable) = (focus, commands);
        _root = _active = new EditorGroup(this);
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        AttachChild(_root);
    }

    public required Action<EditorGroup, Tab> RequestClose { get; init; }
    /// <summary>What a tab offers, or without one the whole group.</summary>
    public required Func<EditorGroup, Tab?, IEnumerable<MenuItem>> TabMenu { get; init; }
    public required Func<TabBarStyle> TabBarStyle { get; init; }
    public required Func<bool> MarksActive { get; init; }
    public CommandTable CommandTable { get; }
    /// <summary>Whether the frame shows which group is active. With a single one there is nothing to tell apart.</summary>
    public bool IsActiveMarked => _root is SplitPane && HadFocus && MarksActive();
    /// <summary>Whether the focus is here, or will come back here from a dialog or a menu.</summary>
    public bool HadFocus
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Active.Redraw();
        }
    } = true;
    public event Action? ActiveChanged;

    public event Action? TabChanged;
    public void OnTabChanged() => TabChanged?.Invoke();

    public EditorGroup Active
    {
        get => _active;
        set
        {
            if (_active == value) return;
            ShowAll();
            var old = _active;
            _active = value;
            old.Redraw();
            value.Redraw();
            old.Current?.Editor?.Redraw();
            value.Current?.Editor?.Redraw();
            ActiveChanged?.Invoke();
        }
    }

    public IReadOnlyList<EditorGroup> Groups => [.. Leaves(_root)];

    static IEnumerable<EditorGroup> Leaves(Visual node) => node switch
    {
        EditorGroup group => [group],
        SplitPane split => Leaves(split.First!).Concat(Leaves(split.Second!)),
        _ => [],
    };

    public IEnumerable<Tab> Tabs => Groups.SelectMany(g => g.Tabs);
    public void Focus(Visual visual) => _focus(visual);
    public void FocusActive() => _focus(Active.FocusTarget);

    public void OnSelectionChanged(EditorGroup group)
    {
        if (group == Active) ActiveChanged?.Invoke();
        else TabChanged?.Invoke();
    }

    public EditorGroup? Split(bool sideBySide)
    {
        if (Groups.Count >= MaxGroups) return null;
        ShowAll();
        var (group, added) = (Active, new EditorGroup(this));
        var split = new SplitPane(sideBySide, SplitPane.Sizing.Ratio, 0.5) { IsFramed = true };
        Swap(group, split);
        split.First = group;
        split.Second = added;
        Active = added;
        return added;
    }

    public void Collapse(EditorGroup group)
    {
        if (group.Tabs.Count > 0 || group.Parent is not SplitPane split) return;
        ShowAll();
        var sibling = split.First == group ? split.Second! : split.First!;
        split.First = split.Second = null;
        Swap(split, sibling);
        if (Active == group) Active = Leaves(sibling).First();
    }

    void Swap(Visual old, Visual replacement)
    {
        if (old.Parent is SplitPane parent)
        {
            if (parent.First == old) parent.First = replacement; else parent.Second = replacement;
            return;
        }
        DetachChild(old);
        _root = replacement;
        AttachChild(replacement);
        _version.Value++;
    }

    public EditorGroup? Neighbor(int dx, int dy)
    {
        var here = PlaceOf(Active);
        return (from g in Groups
                let place = PlaceOf(g)
                where g != Active && (dx < 0 ? place.Right <= here.X : dx > 0 ? place.X >= here.Right : dy < 0 ? place.Bottom <= here.Y : place.Y >= here.Bottom)
                orderby Math.Abs(place.X - here.X) + Math.Abs(place.Y - here.Y)
                select g).FirstOrDefault();
    }

    protected override int ChildrenCount => 1;
    protected override Visual GetChild(int index) => _root;

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        _ = _version.Value;
        _root.Measure(constraints);
        return SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);
    }

    protected override void ArrangeCore(in Rectangle r)
    {
        _ = _version.Value;
        _root.Arrange(r);
    }

    public int OpenRows(bool atLeft) => ((IFramed)_root).OpenRows(atLeft);
    public void AddLines(FrameLines lines) => lines.Add(_root, Bounds);
}
