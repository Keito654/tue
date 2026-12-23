using System.Text;
using CsTtt.App;
using CsTtt.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace CsTtt.SourceControl;

/// <summary>One row of a <see cref="RowList"/>: text from the left, text at the right edge, and what Enter or a click does.</summary>
sealed record ListRow(params (string Text, Color Color)[] Left)
{
    public (string Text, Color Color)[] Right { get; init; } = [];
    public Action? Open { get; init; }
}

/// <summary>A scrolling list. Only the visible rows are drawn.</summary>
sealed class RowList : Visual
{
    readonly Func<int, IReadOnlyList<ListRow>> _source;
    readonly bool _driven;
    readonly State<int> _version = new(0);
    IReadOnlyList<ListRow>? _rows;
    int _width;
    int _top;
    bool _reveal;
    /// <summary>Counted from the end, because wrapped text above the interesting rows changes its height with the width.</summary>
    int _selectedFromEnd;

    /// <param name="source">Makes the rows for a width in cells.</param>
    /// <param name="driven">True when a text field keeps the focus and passes keys to <see cref="OnKey"/>.</param>
    public RowList(Func<int, IReadOnlyList<ListRow>> source, bool driven = false)
    {
        (_source, _driven) = (source, driven);
        Focusable = !driven;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
    }

    IReadOnlyList<ListRow> Rows
    {
        get
        {
            var width = Math.Max(10, Bounds.Width - 3);
            if (_rows is not null && width == _width) return _rows;
            (_width, _reveal) = (width, true);
            return _rows = _source(width);
        }
    }

    public int Selected => Math.Clamp(Rows.Count - _selectedFromEnd, 0, Math.Max(0, Rows.Count - 1));

    /// <summary>Asks for the rows again. The selection keeps its distance from the end.</summary>
    public void Refresh()
    {
        _rows = null;
        _version.Value++;
    }

    public void Select(int index) => SelectFromEnd(Rows.Count - Math.Clamp(index, 0, Math.Max(0, Rows.Count - 1)));

    public void SelectFromEnd(int count)
    {
        (_selectedFromEnd, _reveal) = (count, true);
        _version.Value++;
    }

    void OpenSelected()
    {
        if (Selected < Rows.Count) Rows[Selected].Open?.Invoke();
    }

    /// <summary>Handles a key that moves the selection or opens it. Returns false for other keys.</summary>
    public bool OnKey(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case TerminalKey.Up: Select(Selected - 1); return true;
            case TerminalKey.Down: Select(Selected + 1); return true;
            case TerminalKey.PageUp: Select(Selected - Math.Max(1, Bounds.Height - 1)); return true;
            case TerminalKey.PageDown: Select(Selected + Math.Max(1, Bounds.Height - 1)); return true;
            case TerminalKey.Enter: OpenSelected(); return true;
            default: return false;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        if (e.Key == TerminalKey.Home) Select(0);
        else if (e.Key == TerminalKey.End) Select(Rows.Count - 1);
        else if (e.Key == TerminalKey.Space) OpenSelected();
        else e.Handled = OnKey(e);
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button != TerminalMouseButton.Left) return;
        e.Handled = true;
        if (_top + e.LocalY >= Rows.Count) return;
        Select(_top + e.LocalY);
        OpenSelected();
    }

    protected override void OnPointerWheel(PointerEventArgs e)
    {
        _top += e.WheelDelta > 0 ? -3 : 3;
        _version.Value++;
        e.Handled = true;
    }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(Size.Zero, new Size(MinWidth, MinHeight), new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var (rows, height) = (Rows, Bounds.Height);
        if (_reveal) _top = Math.Clamp(_top, Selected - height + 1, Math.Max(Selected, 0));
        _top = Math.Clamp(_top, 0, Math.Max(0, rows.Count - height));
        _reveal = false;

        var thumb = rows.Count > height ? Math.Max(1, height * height / rows.Count) : 0;
        var thumbTop = rows.Count > height ? _top * (height - thumb) / (rows.Count - height) : 0;
        for (var i = 0; i < height; i++)
        {
            var (y, row) = (Bounds.Y + i, _top + i);
            var style = Palette.PanelBase.WithBackground(row != Selected || row >= rows.Count ? Palette.Panel : HasFocus || _driven ? Palette.Selection : Palette.Border);
            for (var x = Bounds.X; x < Bounds.Right - 1; x++) buffer.SetCell(x, y, new Rune(' '), style);
            buffer.SetCell(Bounds.Right - 1, y, new Rune(' '), Palette.PanelBase.WithBackground(i >= thumbTop && i < thumbTop + thumb ? Palette.Muted : Palette.Panel));
            if (row >= rows.Count) continue;
            var right = Bounds.Right - 2 - rows[row].Right.Sum(part => CellText.Width(part.Text, 4));
            Draw(rows[row].Left, Bounds.X + 1, rows[row].Right.Length > 0 ? right - 1 : right, y, style);
            Draw(rows[row].Right, Math.Max(right, Bounds.X + 1), Bounds.Right - 1, y, style);
        }

        void Draw((string Text, Color Color)[] parts, int x, int limit, int y, Style style)
        {
            foreach (var (text, color) in parts)
            {
                var shown = CellText.Fit(text, limit - x);
                buffer.Write(x, y, shown, style.WithForeground(color));
                x += CellText.Width(shown, 4);
            }
        }
    }
}
