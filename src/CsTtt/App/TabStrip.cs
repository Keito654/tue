using System.Text;
using CsTtt.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace CsTtt.App;

readonly record struct TabLabel(string Text, bool IsDirty = false, bool IsPreview = false, bool CanClose = true);

sealed class TabStrip : Visual
{
    readonly Func<(IReadOnlyList<TabLabel> Tabs, int Selected, bool Active)> _state;
    readonly State<int> _version = new(0);
    int _pressed = -1;

    public TabStrip(Func<(IReadOnlyList<TabLabel>, int, bool)> state)
    {
        _state = state;
        HorizontalAlignment = Align.Stretch;
    }

    public Action<int>? Select { get; init; }
    public Action<int>? Close { get; init; }
    public Action<int>? Pin { get; init; }
    public Action<int, int>? Move { get; init; }
    public Func<int, IEnumerable<MenuItem>>? Menu { get; init; }

    public void Redraw() => _version.Value++;

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(new Size(0, 1), new Size(0, 1), new Size(int.MaxValue, 1), 1, 0, 1, 0);

    /// <summary>Works out which tabs fit and where they stand. A click asks again, because tabs may have come and gone since they were drawn.</summary>
    List<(int Tab, string Text, int Start, int End)> Place(IReadOnlyList<TabLabel> tabs, int selected)
    {
        var texts = tabs.Select(t => $" {(t.IsDirty ? "● " : "")}{CellText.Fit(t.Text, 28)} {(t.CanClose ? "✕ " : "")}").ToArray();
        var first = 0;
        var width = texts.Take(selected + 1).Sum(t => CellText.Width(t, 4));
        while (first < selected && width > Bounds.Width - 2) width -= CellText.Width(texts[first++], 4);
        var places = new List<(int, string, int, int)>();
        var at = Bounds.X + (first > 0 ? 1 : 0);
        for (var i = first; i < texts.Length && at + CellText.Width(texts[i], 4) is var end && end <= Bounds.Right; i++, at = end) places.Add((i, texts[i], at, end));
        return places;
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        var (tabs, selected, active) = _state();
        for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y, new Rune(' '), Palette.PanelBase);
        var places = Place(tabs, selected);
        foreach (var (tab, text, start, _) in places)
        {
            var style = tab == selected ? Palette.Base.WithForeground(active ? Palette.Accent : Palette.Text) : Palette.PanelBase.WithForeground(Palette.Muted);
            if (tabs[tab].IsPreview) style |= TextStyle.Italic;
            if (tab == selected && active) style |= TextStyle.Bold;
            buffer.Write(start, Bounds.Y, text, style);
        }
        var (hasMoreLeft, hasMoreRight) = places.Count > 0 ? (places[0].Tab > 0, places[^1].Tab < tabs.Count - 1) : (false, tabs.Count > 0);
        if (hasMoreLeft) buffer.Write(Bounds.X, Bounds.Y, "‹", Palette.PanelBase.WithForeground(Palette.Muted));
        if (hasMoreRight) buffer.Write(Bounds.Right - 1, Bounds.Y, "›", Palette.PanelBase.WithForeground(Palette.Muted));
    }

    (int Tab, bool IsClose)? HitTest(int x)
    {
        var (tabs, selected, _) = _state();
        foreach (var (tab, _, start, end) in Place(tabs, selected)) if (x >= start && x < end) return (tab, tabs[tab].CanClose && x == end - 2);
        return null;
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (HitTest(e.UiX) is not var (tab, isClose)) return;
        e.Handled = true;
        if (e.IsSecondReport()) { if (e.Button == TerminalMouseButton.Left && _pressed == tab) Pin?.Invoke(tab); }
        else if (e.Button == TerminalMouseButton.Right) { if (Menu is not null) ContextMenu.Show(this, Menu(tab), e.UiX, e.UiY); }
        else if (isClose || e.Button == TerminalMouseButton.Middle) { if (_state().Tabs[tab].CanClose) Close?.Invoke(tab); }
        else { _pressed = tab; Select?.Invoke(tab); }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_pressed < 0 || Move is null || HitTest(e.UiX) is not var (over, _) || over == _pressed) return;
        Move(_pressed, over);
        _pressed = over;
    }

    protected override void OnPointerReleased(PointerEventArgs e) => _pressed = -1;
}
