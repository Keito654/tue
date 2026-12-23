using CsTtt.App;
using CsTtt.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace CsTtt.SourceControl;

/// <summary>One line of a <see cref="ChangeList"/> and what can be done with it.</summary>
/// <param name="Group">Rows of one group follow each other. When a row disappears, the selection stays in its group.</param>
/// <param name="Key">Finds the row again after a refresh. Unique within the group.</param>
sealed record Row(string Group, string Key, string Text, Action? Open = null)
{
    public int Indent { get; init; }
    public string Badge { get; init; } = "";
    public Color Color { get; init; } = Palette.Muted;
    public bool IsHeader { get; init; }
    /// <summary>Muted text after <see cref="Text"/>.</summary>
    public string Detail { get; init; } = "";
    /// <summary>One-cell symbols at the right edge.</summary>
    public (string Glyph, Action Click)[] Buttons { get; init; } = [];
    /// <summary>What the space bar does.</summary>
    public Action? Toggle { get; init; }
    public Action? Discard { get; init; }
    /// <summary>Opens the file itself instead of its changes.</summary>
    public Action? OpenFile { get; init; }
    public IReadOnlyList<MenuItem> Menu { get; init; } = [];
}

/// <summary>The rows of the changes panel with a notice above them. The selection stays on its row when the rows change.</summary>
sealed class ChangeList
{
    readonly State<string> _notice = new("");
    readonly Func<IEnumerable<MenuItem>> _menu;
    readonly RowList _list;
    IReadOnlyList<Row> _rows = [];

    /// <param name="key">Sees the keys that the list has no use for.</param>
    /// <param name="menu">Entries below those of the clicked row.</param>
    public ChangeList(Func<KeyEventArgs, bool> key, Func<IEnumerable<MenuItem>> menu)
    {
        _menu = menu;
        _list = new RowList
        {
            Count = () => _rows.Count, Draw = (buffer, row, area, style) => Draw(buffer, _rows[row], area, style), Pressed = OnPressed,
            Key = e => { if (e.Key != TerminalKey.Enter) return key(e); Selected?.Open?.Invoke(); return true; },
        };
        View = new DockLayout(new Note(() => _notice.Value), _list, null);
    }

    public Visual View { get; }
    public Visual FocusTarget => _list;
    public Row? Selected => _list.Selected >= 0 ? _rows[_list.Selected] : null;

    public void Show(string notice, IReadOnlyList<Row> rows)
    {
        var (before, now) = (_list.Selected, Follow(rows));
        (_notice.Value, _rows) = (notice, rows);
        _list.Select(now, reveal: now != before);
    }

    /// <summary>The place of the selected row in new rows. When it is gone, a neighbor from its group stands in, so that several files can be staged in a row.</summary>
    int Follow(IReadOnlyList<Row> rows)
    {
        var selected = _list.Selected;
        // The first row stays the first one, so that rows which arrive above it later do not move a selection that nobody made.
        if (selected <= 0) return 0;
        var old = _rows[selected];
        var places = new Dictionary<(string, string), int>();
        for (var i = 0; i < rows.Count; i++) places.TryAdd((rows[i].Group, rows[i].Key), i);
        if (places.TryGetValue((old.Group, old.Key), out var at)) return at;
        for (var i = selected + 1; i < _rows.Count && _rows[i].Group == old.Group; i++) if (places.TryGetValue((old.Group, _rows[i].Key), out at)) return at;
        for (var i = selected - 1; i >= 0 && _rows[i].Group == old.Group && !_rows[i].IsHeader; i--) if (places.TryGetValue((old.Group, _rows[i].Key), out at)) return at;
        for (var i = 0; i < rows.Count; i++) if (rows[i].Key == old.Key && !old.IsHeader) return i;
        return selected;
    }

    void OnPressed(int index, PointerEventArgs e)
    {
        var row = index < 0 ? null : _rows[index];
        if (e.Button == TerminalMouseButton.Right)
            ContextMenu.Show(_list, row is null or { Menu.Count: 0 } ? _menu() : [.. row.Menu, MenuItem.Separator(), .. _menu()], e.UiX, e.UiY);
        else if (row is not null && e.Button == TerminalMouseButton.Left)
        {
            var button = e.LocalX - ButtonsStart(row, _list.RowWidth);
            if (button >= 0 && button / 2 < row.Buttons.Length) row.Buttons[button / 2].Click();
            else row.Open?.Invoke();
        }
    }

    static int ButtonsStart(Row row, int width) => width - 2 * row.Buttons.Length;

    static void Draw(CellBuffer buffer, Row row, Rectangle area, Style style)
    {
        var buttons = area.X + ButtonsStart(row, area.Width);
        var end = Math.Min(buttons, area.Right - 1);
        var x = area.X + 1 + row.Indent;
        Write(row.Badge, row.Color, row.Badge.Length > 0 ? 1 : 0);
        Write(row.Text, row.IsHeader ? Palette.Muted : Palette.Text, 1);
        Write(row.Detail, Palette.Muted, 0);
        for (var i = 0; i < row.Buttons.Length; i++) buffer.Write(buttons + 2 * i, area.Y, row.Buttons[i].Glyph, style.WithForeground(Palette.Muted));

        void Write(string text, Color color, int gap)
        {
            text = CellText.Fit(text, end - x);
            buffer.Write(x, area.Y, text, style.WithForeground(color));
            x += CellText.Width(text, 4) + gap;
        }
    }
}
