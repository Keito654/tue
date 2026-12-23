using System.Text;
using CsTtt.Editing;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace CsTtt.App;

/// <summary>One pane of the split editor: tabs, a find bar and the view of the selected tab.</summary>
sealed class EditorGroup : Visual
{
    readonly EditorArea _area;
    readonly TabStrip _strip;
    readonly Chip _menu;
    readonly List<Tab> _tabs = [];
    readonly State<int> _version = new(0);
    Visual? _content;

    public EditorGroup(EditorArea area)
    {
        _area = area;
        Find = new FindBar(() => Current?.Editor, area.Focus);
        _strip = new TabStrip(() => ([.. _tabs.Select(t => new TabLabel(t.Title, t.IsDirty, t.IsPreview))], Selected, area.Active == this))
        {
            Select = i => { Select(i); area.Focus(Current!.FocusTarget); },
            Close = i => area.RequestClose(this, _tabs[i]),
            Pin = i => { _tabs[i].IsPreview = false; Redraw(); },
            Move = (from, to) =>
            {
                var tab = _tabs[from];
                _tabs.RemoveAt(from);
                _tabs.Insert(to, tab);
                Selected = to;
                Redraw();
            },
            Menu = i => { Select(i); return area.TabMenu(this); },
        };
        _menu = new Chip("⋮", () => ContextMenu.Show(this, area.TabMenu(this), Bounds.Right - 2, Bounds.Y));
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        AttachChild(_strip);
        AttachChild(_menu);
        AttachChild(Find.View);
    }

    public FindBar Find { get; }
    public IReadOnlyList<Tab> Tabs => _tabs;
    public int Selected { get; private set; } = -1;
    public Tab? Current => Selected >= 0 ? _tabs[Selected] : null;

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

    public void Remove(Tab tab)
    {
        var at = _tabs.IndexOf(tab);
        if (at < 0) return;
        _tabs.RemoveAt(at);
        Release(tab);
        Select(at < Selected ? Selected - 1 : Math.Min(Selected, _tabs.Count - 1));
    }

    void Release(Tab tab)
    {
        tab.Changed -= OnTabChanged;
        if (ReferenceEquals(_content, tab.View)) SetContent(null);
        tab.OnClosed();
    }

    public void Select(int index)
    {
        Selected = _tabs.Count == 0 ? -1 : Math.Clamp(index, 0, _tabs.Count - 1);
        SetContent(Current?.View);
        Redraw();
        _area.OnSelectionChanged(this);
    }

    void SetContent(Visual? view)
    {
        if (ReferenceEquals(_content, view)) return;
        if (_content is not null) DetachChild(_content);
        _content = view;
        if (view is not null) AttachChild(view);
    }

    void OnTabChanged()
    {
        foreach (var tab in _tabs) if (tab.IsDirty) tab.IsPreview = false;
        _strip.Redraw();
        _area.OnTabChanged();
    }

    protected override int ChildrenCount => _content is null ? 3 : 4;
    protected override Visual GetChild(int index) => index switch { 0 => _strip, 1 => _menu, 2 => Find.View, _ => _content! };

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        _ = _version.Value;
        for (var i = 0; i < ChildrenCount; i++) GetChild(i).Measure(constraints);
        return SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);
    }

    protected override void ArrangeCore(in Rectangle r)
    {
        base.ArrangeCore(r);
        var menu = Math.Min(3, r.Width);
        _strip.Arrange(new Rectangle(r.X, r.Y, r.Width - menu, Math.Min(1, r.Height)));
        _menu.Arrange(new Rectangle(r.Right - menu, r.Y, menu, Math.Min(1, r.Height)));
        var find = Find.View.IsVisible ? Math.Min(Find.View.DesiredSize.Height, Math.Max(0, r.Height - 1)) : 0;
        Find.View.Arrange(new Rectangle(r.X, r.Y + 1, r.Width, find));
        _content?.Arrange(new Rectangle(r.X, r.Y + 1 + find, r.Width, Math.Max(0, r.Height - 1 - find)));
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        if (_content is not null) return;
        for (var y = 1; y < Bounds.Height; y++)
            for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y + y, new Rune(' '), Palette.Base);
        string[] hints = ["Ctrl+N       新しいファイル", "Ctrl+K E     エクスプローラー", "Ctrl+K F     複数ファイルを検索", "Ctrl+K C     Git の変更", "Ctrl+T       ターミナル"];
        for (var i = 0; i < hints.Length && i + 3 < Bounds.Height; i++)
            buffer.Write(Bounds.X + 4, Bounds.Y + 3 + i, CellText.Fit(hints[i], Math.Max(0, Bounds.Width - 5)), Palette.Base.WithForeground(Palette.Muted));
    }

    protected override void OnPointerPressed(PointerEventArgs e) => _area.Active = this;
}

/// <summary>The editor groups and how they split the screen.</summary>
sealed class EditorArea : Visual
{
    const int MaxGroups = 16;

    readonly Action<Visual> _focus;
    readonly State<int> _version = new(0);
    Visual _root;
    EditorGroup _active;

    public EditorArea(Action<Visual> focus)
    {
        _focus = focus;
        _root = _active = new EditorGroup(this);
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        AttachChild(_root);
    }

    /// <summary>Asked when the user closes a tab. The workbench decides whether to save first.</summary>
    public required Action<EditorGroup, Tab> RequestClose { get; init; }
    public required Func<EditorGroup, IEnumerable<MenuItem>> TabMenu { get; init; }
    /// <summary>Raised when another tab or group became the active one.</summary>
    public event Action? ActiveChanged;

    /// <summary>Raised when the text, name or language of a shown document changed.</summary>
    public event Action? TabChanged;
    public void OnTabChanged() => TabChanged?.Invoke();

    public EditorGroup Active
    {
        get => _active;
        set
        {
            if (_active == value) return;
            var old = _active;
            _active = value;
            old.Redraw();
            value.Redraw();
            ActiveChanged?.Invoke();
        }
    }

    /// <summary>Groups from left to right and top to bottom.</summary>
    public IReadOnlyList<EditorGroup> Groups => [.. Leaves(_root)];

    static IEnumerable<EditorGroup> Leaves(Visual node) => node switch
    {
        EditorGroup group => [group],
        SplitPane split => Leaves(split.First!).Concat(Leaves(split.Second!)),
        _ => [],
    };

    public IEnumerable<Tab> Tabs => Groups.SelectMany(g => g.Tabs);
    public void Focus(Visual visual) => _focus(visual);
    public void FocusActive() => _focus(Active.Current?.FocusTarget ?? (Visual)this);

    public void OnSelectionChanged(EditorGroup group)
    {
        if (group == Active) ActiveChanged?.Invoke();
    }

    /// <summary>Splits the active group. The new group is on the right or below and becomes active.</summary>
    public EditorGroup? Split(bool sideBySide)
    {
        if (Groups.Count >= MaxGroups) return null;
        var (group, added) = (Active, new EditorGroup(this));
        var split = new SplitPane(sideBySide, SplitPane.Sizing.Ratio, 0.5);
        Swap(group, split);
        split.First = group;
        split.Second = added;
        Active = added;
        return added;
    }

    /// <summary>Removes an empty group and gives its room to the neighbor. The last group stays.</summary>
    public void Collapse(EditorGroup group)
    {
        if (group.Tabs.Count > 0 || group.Parent is not SplitPane split) return;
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

    /// <summary>The nearest group in a direction, or null at the edge.</summary>
    public EditorGroup? Neighbor(int dx, int dy)
    {
        var from = Active.Bounds;
        return Groups.Where(g => g != Active && (dx < 0 ? g.Bounds.Right <= from.X : dx > 0 ? g.Bounds.X >= from.Right : dy < 0 ? g.Bounds.Bottom <= from.Y : g.Bounds.Y >= from.Bottom))
            .MinBy(g => Math.Abs(g.Bounds.X - from.X) + Math.Abs(g.Bounds.Y - from.Y));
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
        base.ArrangeCore(r);
        _ = _version.Value;
        _root.Arrange(r);
    }
}
