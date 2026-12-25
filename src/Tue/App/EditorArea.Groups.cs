using Tue.Editing;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;

namespace Tue.App;

sealed partial class EditorGroup
{
    public void OpenMenu() => ContextMenu.Show(this, _area.TabMenu(this, null), Bounds.Right - 2, Bounds.Y + 1);

    public void Move(int from, int to)
    {
        var (tab, current) = (_tabs[from], Current);
        _tabs.RemoveAt(from);
        _tabs.Insert(to, tab);
        Selected = _tabs.IndexOf(current!);
        Redraw();
    }
}

sealed partial class EditorArea
{
    // Without a tab, the area itself has the focus.
    public void OpenMenu() => Active.OpenMenu();

    /// <summary>Where the groups were before one of them took the whole area.</summary>
    Dictionary<EditorGroup, Rectangle>? _placesBefore;

    static IEnumerable<SplitPane> Splits(Visual node) => node is SplitPane split ? [split, .. Splits(split.First!), .. Splits(split.Second!)] : [];

    /// <summary>Gives every group the same width, and the same height to those above each other.</summary>
    public void EvenOut()
    {
        foreach (var split in Splits(_root))
        {
            var (first, second) = (CountIn(split.First!, split.IsSideBySide), CountIn(split.Second!, split.IsSideBySide));
            split.PaneSize = (double)first / (first + second);
        }

        static int CountIn(Visual node, bool sideBySide)
        {
            if (node is not SplitPane split) return 1;
            var (first, second) = (CountIn(split.First!, sideBySide), CountIn(split.Second!, sideBySide));
            return split.IsSideBySide == sideBySide ? first + second : Math.Max(first, second);
        }
    }

    /// <summary>Lets the active group take the whole area, or gives the others their places back.</summary>
    public void ToggleMaximized()
    {
        if (_placesBefore is not null) { ShowAll(); return; }
        if (Groups.Count < 2) return;
        _placesBefore = Groups.ToDictionary(group => group, group => group.Bounds);
        foreach (var split in Splits(_root))
            foreach (var part in (Visual[])[split.First!, split.Second!]) part.IsVisible = Leaves(part).Contains(Active);
    }

    void ShowAll()
    {
        if (_placesBefore is null) return;
        _placesBefore = null;
        foreach (var split in Splits(_root)) split.First!.IsVisible = split.Second!.IsVisible = true;
    }

    Rectangle PlaceOf(EditorGroup group) => _placesBefore?.GetValueOrDefault(group) ?? group.Bounds;
}
