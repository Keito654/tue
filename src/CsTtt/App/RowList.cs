using System.Text;
using CsTtt.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace CsTtt.App;

/// <summary>A list with one selected row. It asks its owner to draw only the rows on screen, so its length costs nothing.</summary>
sealed class RowList : Visual, ITakesText
{
    readonly State<int> _version = new(0);
    int _top;
    bool _reveal;
    bool _dragging;

    public RowList()
    {
        Gate = new TextGate(this, text => Typed?.Invoke(text), OnKey);
        Focusable = true;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
    }

    public TextGate Gate { get; }
    public required Func<int> Count { get; init; }
    /// <summary>Draws a row into an area that is already filled with the style.</summary>
    public required Action<CellBuffer, int, Rectangle, Style> Draw { get; init; }
    /// <summary>A mouse button went down on a row, or on -1 below the last one. A row is selected before this is called.</summary>
    public Action<int, PointerEventArgs>? Pressed { get; init; }
    /// <summary>Sees each key that does not move the selection, also the up key on the first row. Return true to use it up.</summary>
    public Func<KeyEventArgs, bool>? Key { get; init; }
    /// <summary>Text was typed while the list has the focus.</summary>
    public Action<string>? Typed { get; init; }
    /// <summary>What to show instead of rows when there are none.</summary>
    public Func<string> Placeholder { get; init; } = () => "";

    /// <summary>-1 when there are no rows.</summary>
    public int Selected { get; private set; } = -1;

    /// <summary>The rows on screen.</summary>
    public Range Visible => Math.Min(Count(), _top)..Math.Min(Count(), _top + Bounds.Height);

    /// <param name="reveal">False when the user did not ask for it, so that the list does not scroll by itself.</param>
    public void Select(int row, bool reveal = true)
    {
        Selected = Math.Clamp(row, Math.Min(0, Count() - 1), Count() - 1);
        _reveal |= reveal;
        Redraw();
    }

    public void Redraw() => _version.Value++;

    /// <summary>Moves the selection when the key does that. Lets a text field above the list pass keys on.</summary>
    public bool Move(TerminalKey key)
    {
        var page = Math.Max(1, Bounds.Height - 1);
        int? row = key switch
        {
            TerminalKey.Up => Selected - 1,
            TerminalKey.Down => Selected + 1,
            TerminalKey.PageUp => Selected - page,
            TerminalKey.PageDown => Selected + page,
            _ => null,
        };
        if (row is not { } to) return false;
        Select(Math.Max(0, to));
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs e) => Gate.OnKey(e);

    void OnKey(KeyEventArgs e)
    {
        e.Handled = true;
        var isAtTop = e.Key == TerminalKey.Up && Selected <= 0;
        if (!isAtTop && Move(e.Key)) return;
        if (e.Key == TerminalKey.Home) Select(0);
        else if (e.Key == TerminalKey.End) Select(Count() - 1);
        else e.Handled = Key?.Invoke(e) == true || isAtTop;
    }

    protected override void OnTextInput(TextInputEventArgs e) => Gate.OnText(e);

    // ---- Mouse ----

    bool HasScrollBar => Count() > Bounds.Height;
    /// <summary>The width that <see cref="Draw"/> gets.</summary>
    public int RowWidth => Bounds.Width - (HasScrollBar ? 1 : 0);

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        e.Handled = true;
        _dragging = e.Button == TerminalMouseButton.Left && HasScrollBar && e.LocalX == Bounds.Width - 1;
        if (_dragging) { DragTo(e.LocalY); return; }
        var row = _top + e.LocalY < Count() ? _top + e.LocalY : -1;
        if (row >= 0) Select(row);
        Pressed?.Invoke(row, e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_dragging) DragTo(e.LocalY);
    }

    protected override void OnPointerReleased(PointerEventArgs e) => _dragging = false;

    protected override void OnPointerWheel(PointerEventArgs e)
    {
        ScrollTo(_top + (e.WheelDelta > 0 ? -3 : 3));
        e.Handled = true;
    }

    void DragTo(int y) => ScrollTo((int)((long)Math.Clamp(y, 0, Bounds.Height) * Count() / Math.Max(1, Bounds.Height)) - Bounds.Height / 2);

    void ScrollTo(int top)
    {
        _top = Math.Clamp(top, 0, Math.Max(0, Count() - Bounds.Height));
        Redraw();
    }

    // ---- Drawing ----

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(Size.Zero, new Size(MinWidth, MinHeight), new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        var (count, height) = (Count(), Bounds.Height);
        if (_reveal) _top = Math.Clamp(_top, Selected - height + 1, Math.Max(0, Selected));
        _reveal = false;
        _top = Math.Clamp(_top, 0, Math.Max(0, count - height));
        var width = RowWidth;
        for (var y = 0; y < height; y++)
        {
            var row = _top + y;
            var style = row == Selected && row < count ? Palette.PanelBase.WithBackground(HasFocus ? Palette.Selection : Palette.Border) : Palette.PanelBase;
            for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y + y, new Rune(' '), x < width ? style : Palette.PanelBase);
            if (row < count) Draw(buffer, row, new Rectangle(Bounds.X, Bounds.Y + y, width, 1), style);
        }
        if (count == 0) Note.Draw(buffer, Bounds, Placeholder());
        if (!HasScrollBar) return;
        var size = Math.Max(1, height * height / count);
        var top = (int)((long)_top * (height - size) / (count - height));
        for (var i = top; i < top + size; i++) buffer.SetCell(Bounds.Right - 1, Bounds.Y + i, new Rune(' '), Palette.PanelBase.WithBackground(Palette.Muted));
    }
}

/// <summary>Muted text above or instead of a list. It wraps at any character, as Japanese has no spaces to wrap at.</summary>
sealed class Note(Func<string> text) : Visual
{
    static IEnumerable<string> Wrap(string text, int cells)
    {
        foreach (var line in text.Split('\n'))
        {
            var rest = line;
            while (CellText.Width(rest, 4) > cells && CellText.ColumnAt(rest, cells, 4) is > 0 and var end)
            {
                yield return rest[..end];
                rest = rest[end..];
            }
            yield return rest;
        }
    }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Fixed(new Size(constraints.MaxWidth, text().Length == 0 ? 0 : Math.Min(constraints.MaxHeight, Wrap(text(), constraints.MaxWidth - 2).Count())));

    protected override void RenderOverride(CellBuffer buffer) => Draw(buffer, Bounds, text());

    public static void Draw(CellBuffer buffer, Rectangle area, string text)
    {
        var y = area.Y;
        foreach (var line in Wrap(text, area.Width - 2).Take(area.Height)) buffer.Write(area.X + 1, y++, line, Palette.PanelBase.WithForeground(Palette.Muted));
    }
}
