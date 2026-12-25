using Tue.App;
using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.SourceControl;

sealed record Row(string Group, string Key, string Text, Action? Open = null)
{
    /// <summary>Opens a tab, for a row that has one. True moves the focus there too.</summary>
    public Action<bool>? OpenTab { get; init; }
    public int Depth { get; init; }
    /// <summary>Whether the rows below this one are shown. Null when it never has any.</summary>
    public bool? IsUnfolded { get; init; }
    public Action? Fold { get; init; }
    public string Badge { get; init; } = "";
    public Tone Color { get; init; } = Palette.Muted;
    public FileIcon? Icon { get; init; }
    public bool IsHeader { get; init; }
    public bool IsMuted { get; init; }
    /// <summary>Whether a long text loses its start, as paths do, and not its end.</summary>
    public bool CutsStart { get; init; }
    public string Detail { get; init; } = "";
    public (Icon Icon, Action Click)[] Buttons { get; init; } = [];
    public Action? Toggle { get; init; }
    public Action? Discard { get; init; }
    public Action? OpenFile { get; init; }
    public IReadOnlyList<MenuItem> Menu { get; init; } = [];

    public void Activate(bool focus)
    {
        if (OpenTab is not null) OpenTab(focus);
        else Open?.Invoke();
    }
}

sealed class ChangeList
{
    readonly State<string> _notice = new("");
    readonly Workbench _workbench;
    readonly Func<IEnumerable<MenuItem>> _menu;
    readonly RowList _list;
    IReadOnlyList<Row> _rows = [];

    public ChangeList(Workbench workbench, Func<KeyEventArgs, bool> key, Func<IEnumerable<MenuItem>> menu)
    {
        (_workbench, _menu) = (workbench, menu);
        _list = new RowList
        {
            Count = () => _rows.Count, Draw = (buffer, row, area, style) => Draw(buffer, _rows[row], area, style), Pressed = OnPressed, DoubleClicked = OnDoubleClicked,
            Key = e => key(e) || Selected is { } row && OnKey(row, e.Key),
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

    int Follow(IReadOnlyList<Row> rows)
    {
        var selected = _list.Selected;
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

    bool OnKey(Row row, TerminalKey key)
    {
        switch (key)
        {
            case TerminalKey.Enter: row.Activate(focus: true); return true;
            case TerminalKey.Right when row.IsUnfolded == false:
            case TerminalKey.Left when row.IsUnfolded == true: row.Fold?.Invoke(); return true;
            case TerminalKey.Right:
                if (row.IsUnfolded == true) _list.Move(TerminalKey.Down);
                return true;
            case TerminalKey.Left:
                for (var i = _list.Selected - 1; i >= 0; i--) if (_rows[i].Depth < row.Depth) { _list.Select(i); break; }
                return true;
            default: return false;
        }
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
            else if (IsOnFold(row, e)) row.Fold!();
            else row.Activate(_workbench.Settings.Editor.FocusOnOpen);
        }
    }

    void OnDoubleClicked(int index, PointerEventArgs e)
    {
        if (_rows[index] is var row && e.LocalX < ButtonsStart(row, _list.RowWidth) && !IsOnFold(row, e)) row.OpenTab?.Invoke(true);
    }

    static bool IsOnFold(Row row, PointerEventArgs e) => row.Fold is not null && e.LocalX < row.Depth + 2;

    static int ButtonsStart(Row row, int width) => width - 2 * row.Buttons.Length;

    static void Draw(CellBuffer buffer, Row row, Rectangle area, Style style)
    {
        var buttons = area.X + ButtonsStart(row, area.Width);
        var (x, end) = (area.X + row.Depth, Math.Min(buttons, area.Right) - 1);
        var color = row.IsHeader || row.IsMuted ? Palette.Muted : Palette.Text;
        if (row.IsUnfolded is { } isUnfolded) Write(isUnfolded ? Icons.ChevronDown : Icons.ChevronRight, Palette.Text);
        if (row.Badge.Length > 0) Write(row.Badge, row.Color);
        if (row.Icon is { } icon) Write(icon.Glyph, icon.Color);
        Write(row.CutsStart ? CellText.FitEnd(row.Text, end - x) : row.Text, color);
        Write(row.Detail, Palette.Muted);
        for (var i = 0; i < row.Buttons.Length; i++) buffer.Write(buttons + 2 * i, area.Y, row.Buttons[i].Icon, Palette.Tint(style, color));

        void Write(string text, Tone color)
        {
            text = CellText.Fit(text, end - x);
            buffer.Write(x, area.Y, text, Palette.Tint(style, color));
            x += CellText.Width(text, 4) + 1;
        }
    }
}
