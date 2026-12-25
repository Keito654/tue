using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.App;

readonly record struct TabLabel(string Text, FileIcon? Icon = null, bool IsDirty = false, bool IsPreview = false, bool CanClose = true);

/// <summary>The tabs of an editor group. The selected one stands in a box that opens to the text below. With a single row only a line is left.</summary>
sealed class TabStrip : Visual, IFramed, IHasPointerShape
{
    public const int Rows = 3;

    const int WidestName = 32;
    const int ArrowCells = 3;
    const int MenuCells = 4;
    const int WheelCells = 6;
    /// <summary>In less room than this, the arrows would leave nothing of the tabs.</summary>
    const int LeastRoomWithArrows = 14;

    readonly record struct Place(int Tab, string Name, int Start, int End);
    /// <summary>Which part of the row the tabs have, and where each of them stands. Those that stick out of it are cut.</summary>
    readonly record struct Layout(IReadOnlyList<TabLabel> Tabs, int Selected, Place[] Places, int Left, int Right, bool HasMoreLeft, bool HasMoreRight);

    readonly Func<(IReadOnlyList<TabLabel> Tabs, int Selected)> _state;
    readonly State<int> _version = new(0);
    int _offset;
    /// <summary>The tab that was selected when the wheel moved the others. Until another one is selected it may stay out of sight.</summary>
    int? _leftBehind;
    int _pressed = -1;
    bool _isDragging;

    public TabStrip(Func<(IReadOnlyList<TabLabel>, int)> state)
    {
        _state = state;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
    }

    public required Action<int> Select { get; init; }
    public required Action<int> Close { get; init; }
    public required Action<int> Pin { get; init; }
    public required Action<int, int> Move { get; init; }
    public required Func<int, IEnumerable<MenuItem>> Menu { get; init; }
    public required Func<bool> IsHighlighted { get; init; }

    public bool IsPressed => _pressed >= 0;
    public void Redraw() => _version.Value++;

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(new Size(0, 1), new Size(0, 1), new Size(int.MaxValue, Rows), 1, 0, 1, 0);

    /// <remarks>A click asks again, because tabs may have come and gone since they were drawn.</remarks>
    Layout Lay()
    {
        var (tabs, selected) = _state();
        var places = new Place[tabs.Count];
        var total = 0;
        for (var i = 0; i < places.Length; i++)
        {
            var (tab, name) = (tabs[i], CellText.Fit(tabs[i].Text, WidestName));
            var width = CellText.Width(name, 4) + 2 + (tab.IsDirty ? 2 : 0) + (tab.Icon is null ? 0 : 2) + (i != selected ? 0 : tab.CanClose ? 4 : 2);
            places[i] = new(i, name, total, total += width);
        }
        var room = Math.Max(0, Bounds.Width - MenuCells);
        var arrows = total > room && room >= LeastRoomWithArrows ? ArrowCells : 0;
        room = Math.Max(0, room - 2 * arrows);
        if (_leftBehind != selected) _leftBehind = null;
        if (selected >= 0 && _leftBehind is null && _pressed < 0) _offset = Math.Min(Math.Max(_offset, places[selected].End - room), places[selected].Start);
        _offset = Math.Clamp(_offset, 0, Math.Max(0, total - room));
        var left = Bounds.X + arrows;
        return new(tabs, selected, [.. places.Select(place => place with { Start = place.Start + left - _offset, End = place.End + left - _offset })], left, left + room, arrows > 0 && _offset > 0, arrows > 0 && total - _offset > room);
    }

    public void AddLines(FrameLines lines)
    {
        var (r, layout) = (Bounds, Lay());
        var line = r.Bottom - 1;
        if (r.Height < Rows || layout.Selected < 0 || layout.Places[layout.Selected] is var (_, _, start, end) && (start >= layout.Right || end <= layout.Left))
            lines.AddHorizontal(r.X, line, r.Width);
        else
        {
            var (from, to) = (Math.Max(start, layout.Left), Math.Min(end, layout.Right));
            lines.AddHorizontal(from, r.Y, to - from, joins: false);
            if (from == start) lines.AddVertical(start, r.Y, Rows);
            if (to == end) lines.AddVertical(end - 1, r.Y, Rows);
            lines.AddHorizontal(r.X, line, from - r.X + (from == start ? 1 : 0));
            lines.AddHorizontal(to == end ? end - 1 : to, line, r.Right - to + (to == end ? 1 : 0));
        }
        if (IsHighlighted()) lines.Color(r, Palette.BorderActive);
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        if (Bounds.Height < Rows) return;
        var (y, layout) = (Bounds.Y + 1, Lay());
        foreach (var (at, name, start, _) in layout.Places)
        {
            var (tab, isSelected, x) = (layout.Tabs[at], at == layout.Selected, start);
            var style = isSelected ? Palette.ActiveTab : Palette.InactiveTab;
            x += isSelected ? 2 : 1;
            if (tab.IsDirty) Write($"{Icons.Dirty} ", style.WithForeground(Palette.Warning));
            if (tab.Icon is var (glyph, color)) Write($"{glyph} ", style.WithForeground(color));
            Write(name, tab.IsPreview ? style | TextStyle.Italic : style);
            if (isSelected && tab.CanClose) Write($" {Icons.Close}", style);

            void Write(string text, Style style)
            {
                var walker = new CellText.Walker(text, 4);
                while (walker.MoveNext())
                    if (x + walker.Cell >= layout.Left && x + walker.EndCell <= layout.Right) buffer.WriteText(x + walker.Cell, y, CellText.Visible(walker.Element), style);
                x += walker.EndCell;
            }
        }
        if (layout.HasMoreLeft) buffer.SetCell(Bounds.X + 1, y, Icons.ArrowLeft, Palette.Base.WithForeground(Palette.Muted));
        if (layout.HasMoreRight) buffer.SetCell(layout.Right + 1, y, Icons.ArrowRight, Palette.Base.WithForeground(Palette.Muted));
    }

    enum Part { Tab, Close, ToLeft, ToRight }

    (Part Part, int Tab)? Hit(int x, int y)
    {
        if (Bounds.Height < Rows || y != Bounds.Y + 1) return null;
        var layout = Lay();
        if (x < layout.Left) return layout.HasMoreLeft ? (Part.ToLeft, layout.Selected - 1) : null;
        if (x >= layout.Right) return layout.HasMoreRight && x < layout.Right + ArrowCells ? (Part.ToRight, layout.Selected + 1) : null;
        foreach (var (tab, _, start, end) in layout.Places)
            if (x >= start && x < end) return (tab == layout.Selected && layout.Tabs[tab].CanClose && x == end - 3 ? Part.Close : Part.Tab, tab);
        return null;
    }

    public string? ShapeAt(int x, int y) => _isDragging ? "grabbing" : Hit(x, y) is null ? null : "pointer";

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (Hit(e.UiX, e.UiY) is not var (part, tab)) return;
        e.Handled = true;
        var tabs = _state().Tabs;
        if (part is Part.ToLeft or Part.ToRight) { if (!e.IsSecondReport() && tab >= 0 && tab < tabs.Count) { _leftBehind = null; Select(tab); } }
        else if (e.IsSecondReport()) { if (e.Button == TerminalMouseButton.Left && _pressed == tab) Pin(tab); }
        else if (e.Button == TerminalMouseButton.Right) ContextMenu.Show(this, Menu(tab), e.UiX, e.UiY);
        else if (part == Part.Close || e.Button == TerminalMouseButton.Middle) { if (tabs[tab].CanClose) Close(tab); }
        else { _pressed = tab; Select(tab); }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        // The pressed tab is the selected one, unless it has closed or the user went to another since.
        if (_pressed >= 0 && _pressed != _state().Selected) (_pressed, _isDragging) = (-1, false);
        if (_pressed < 0) return;
        _isDragging = true;
        if (Hit(e.UiX, Bounds.Y + 1) is not (Part.Tab or Part.Close, var over) || over == _pressed) return;
        var places = Lay().Places;
        var width = places[_pressed].End - places[_pressed].Start;
        // The tab moves only when it lands under the pointer. Next to a wider one it would jump back and forth.
        if (over > _pressed ? e.UiX < places[over].End - width : e.UiX >= places[over].Start + width) return;
        Move(_pressed, over);
        _pressed = over;
    }

    protected override void OnPointerReleased(PointerEventArgs e)
    {
        if (_pressed < 0) return;
        (_pressed, _isDragging) = (-1, false);
        // The tabs did not scroll during the drag, so a wide one may stick out until now.
        Scrolled();
    }

    /// <summary>The box around the chosen tab belongs to the frame.</summary>
    void Scrolled()
    {
        Redraw();
        Frame.Around(this)?.Redraw();
    }

    protected override void OnPointerWheel(PointerEventArgs e)
    {
        e.Handled = true;
        _leftBehind = Lay().Selected;
        _offset += e.WheelDelta > 0 ? -WheelCells : WheelCells;
        Scrolled();
    }
}
