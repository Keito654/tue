using System.Text;
using CsTtt.App;
using CsTtt.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace CsTtt.SourceControl;

/// <summary>One line of a <see cref="RowList"/> and what can be done with it.</summary>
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

/// <summary>A list with one selected row, and a notice above the rows. It only draws and moves the selection.</summary>
sealed class RowList : Visual
{
    readonly State<int> _version = new(0);
    IReadOnlyList<Row> _rows = [];
    string _notice = "";
    int _selected;
    int _top;
    int _noticeHeight;
    bool _reveal;

    public RowList()
    {
        Focusable = true;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
    }

    /// <summary>Sees the keys that the list has no use for.</summary>
    public required Func<KeyEventArgs, bool> Key { get; init; }
    /// <summary>The up key was pressed on the first row.</summary>
    public required Action LeaveUp { get; init; }
    /// <summary>Entries below those of the clicked row.</summary>
    public required Func<IEnumerable<MenuItem>> Menu { get; init; }

    public Row? Selected => _selected < _rows.Count ? _rows[_selected] : null;

    public void Show(string notice, IReadOnlyList<Row> rows)
    {
        _selected = Math.Clamp(Follow(rows), 0, Math.Max(0, rows.Count - 1));
        (_notice, _rows, _reveal) = (notice, rows, true);
        _version.Value++;
    }

    /// <summary>The place of the selected row in new rows. When it is gone, a neighbor from its group stands in, so that several files can be staged in a row.</summary>
    int Follow(IReadOnlyList<Row> rows)
    {
        // The first row stays the first one, so that rows which arrive above it later do not move a selection that nobody made.
        if (_selected == 0 || Selected is not { } old) return 0;
        var places = new Dictionary<(string, string), int>();
        for (var i = 0; i < rows.Count; i++) places.TryAdd((rows[i].Group, rows[i].Key), i);
        if (places.TryGetValue((old.Group, old.Key), out var at)) return at;
        for (var i = _selected + 1; i < _rows.Count && _rows[i].Group == old.Group; i++) if (places.TryGetValue((old.Group, _rows[i].Key), out at)) return at;
        for (var i = _selected - 1; i >= 0 && _rows[i].Group == old.Group && !_rows[i].IsHeader; i--) if (places.TryGetValue((old.Group, _rows[i].Key), out at)) return at;
        for (var i = 0; i < rows.Count; i++) if (rows[i].Key == old.Key && !old.IsHeader) return i;
        return _selected;
    }

    void Select(int index)
    {
        (_selected, _reveal) = (Math.Clamp(index, 0, Math.Max(0, _rows.Count - 1)), true);
        _version.Value++;
    }

    int Height => Math.Max(1, Bounds.Height - _noticeHeight);

    void Scroll(int rows)
    {
        _top = Math.Clamp(_top + rows, 0, Math.Max(0, _rows.Count - Height));
        _version.Value++;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        switch (e.Key)
        {
            case TerminalKey.Up when _selected == 0: LeaveUp(); break;
            case TerminalKey.Up: Select(_selected - 1); break;
            case TerminalKey.Down: Select(_selected + 1); break;
            case TerminalKey.PageUp: Select(_selected - Height + 1); break;
            case TerminalKey.PageDown: Select(_selected + Height - 1); break;
            case TerminalKey.Home: Select(0); break;
            case TerminalKey.End: Select(_rows.Count - 1); break;
            case TerminalKey.Enter: Selected?.Open?.Invoke(); break;
            default: e.Handled = Key(e); break;
        }
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        e.Handled = true;
        var index = _top + e.LocalY - _noticeHeight;
        if (e.LocalY < _noticeHeight || index >= _rows.Count) index = -1;
        if (index >= 0) Select(index);
        if (e.Button == TerminalMouseButton.Right)
        {
            var own = index < 0 ? [] : _rows[index].Menu;
            ContextMenu.Show(this, own.Count == 0 ? Menu() : [.. own, MenuItem.Separator(), .. Menu()], e.UiX, e.UiY);
        }
        else if (index >= 0 && e.Button == TerminalMouseButton.Left)
        {
            var buttons = _rows[index].Buttons;
            var button = (e.LocalX - ButtonsStart(buttons.Length)) / 2;
            if (e.LocalX >= ButtonsStart(buttons.Length) && button < buttons.Length) buttons[button].Click();
            else _rows[index].Open?.Invoke();
        }
    }

    protected override void OnPointerWheel(PointerEventArgs e)
    {
        Scroll(e.WheelDelta > 0 ? -3 : 3);
        e.Handled = true;
    }

    int ButtonsStart(int count) => Bounds.Width - 2 * count;

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        for (var y = 0; y < Bounds.Height; y++) Fill(y, Palette.PanelBase);
        _noticeHeight = DrawNotice(buffer);
        if (_reveal) _top = Math.Clamp(_top, _selected - Height + 1, _selected);
        (_reveal, _top) = (false, Math.Clamp(_top, 0, Math.Max(0, _rows.Count - Height)));
        for (var i = _top; i < _rows.Count && i - _top < Height; i++) DrawRow(_rows[i], _noticeHeight + i - _top, i == _selected);

        void Fill(int y, Style style)
        {
            for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y + y, new Rune(' '), style);
        }

        void DrawRow(Row row, int y, bool selected)
        {
            var style = selected ? Palette.PanelBase.WithBackground(HasFocus ? Palette.Selection : Palette.Border) : Palette.PanelBase;
            Fill(y, style);
            var buttons = ButtonsStart(row.Buttons.Length);
            var end = Math.Min(buttons, Bounds.Width - 1);
            var x = 1 + row.Indent;
            Write(row.Badge, row.Color, row.Badge.Length > 0 ? 1 : 0);
            Write(row.Text, row.IsHeader ? Palette.Muted : Palette.Text, 1);
            Write(row.Detail, Palette.Muted, 0);
            for (var i = 0; i < row.Buttons.Length; i++) buffer.Write(Bounds.X + buttons + 2 * i, Bounds.Y + y, row.Buttons[i].Glyph, style.WithForeground(Palette.Muted));

            void Write(string text, Color color, int gap)
            {
                text = CellText.Fit(text, end - x);
                buffer.Write(Bounds.X + x, Bounds.Y + y, text, style.WithForeground(color));
                x += CellText.Width(text, 4) + gap;
            }
        }
    }

    int DrawNotice(CellBuffer buffer)
    {
        var y = 0;
        foreach (var paragraph in _notice.Length == 0 ? [] : _notice.Split('\n'))
        {
            var rest = paragraph;
            do
            {
                if (y >= Bounds.Height) return y;
                var length = CellText.Width(rest, 4) <= Bounds.Width - 2 ? rest.Length : Math.Max(CellText.Next(rest, 0), CellText.ColumnAt(rest, Bounds.Width - 2, 4));
                buffer.Write(Bounds.X + 1, Bounds.Y + y++, rest[..length], Palette.PanelBase.WithForeground(Palette.Muted));
                rest = rest[length..];
            } while (rest.Length > 0);
        }
        return y;
    }
}
