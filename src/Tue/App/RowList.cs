using System.Text;
using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.App;

sealed class RowList : Visual, IHasScope, ITakesText, IHasMenu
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
    public Scope Scope { get; init; } = Scope.App;
    public required Func<int> Count { get; init; }
    public required Action<CellBuffer, int, Rectangle, Style> Draw { get; init; }
    public Action<int, PointerEventArgs>? Pressed { get; init; }
    public Action<int, PointerEventArgs>? DoubleClicked { get; init; }
    public Func<KeyEventArgs, bool>? Key { get; init; }
    public Action<string>? Typed { get; init; }
    public Action<int>? Moved { get; init; }
    public Func<string> Placeholder { get; init; } = () => "";
    /// <summary>Whether to show which row is selected. A list shows it while the keyboard is on the list, and one that is worked from a field for longer.</summary>
    public Func<bool>? ShowsSelection { get; init; }
    /// <summary>Rows that look selected without being it, such as the file in the editor.</summary>
    public Func<int, bool>? IsMarked { get; init; }

    public bool IsPopup { get; init { field = value; Focusable = !value; } }

    public int Selected { get; private set; } = -1;

    public Range Visible => Math.Min(Count(), _top)..Math.Min(Count(), _top + Bounds.Height);

    public void Select(int row, bool reveal = true)
    {
        var before = Selected;
        Selected = Math.Clamp(row, Math.Min(0, Count() - 1), Count() - 1);
        _reveal |= reveal;
        Redraw();
        if (Selected != before) Moved?.Invoke(Selected);
    }

    public void Redraw() => _version.Value++;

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
        var isAtEnd = e.Key == TerminalKey.Up && Selected <= 0 || e.Key == TerminalKey.Down && Selected == Count() - 1;
        if (!isAtEnd && Move(e.Key)) return;
        if (e.Key == TerminalKey.Home) Select(0);
        else if (e.Key == TerminalKey.End) Select(Count() - 1);
        else e.Handled = Key?.Invoke(e) == true || isAtEnd;
    }

    protected override void OnTextInput(TextInputEventArgs e) => Gate.OnText(e);

    bool HasScrollBar => Count() > Bounds.Height;
    public int RowWidth => Bounds.Width - (HasScrollBar ? 1 : 0);

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        e.Handled = true;
        _dragging = e.Button == TerminalMouseButton.Left && HasScrollBar && e.LocalX == Bounds.Width - 1;
        if (_dragging) { DragTo(e.LocalY); return; }
        var row = _top + e.LocalY < Count() ? _top + e.LocalY : -1;
        if (e.IsSecondReport()) { if (row >= 0 && e.Button == TerminalMouseButton.Left) DoubleClicked?.Invoke(row, e); return; }
        if (row >= 0) Select(row);
        Pressed?.Invoke(row, e);
    }

    /// <summary>Does what a right click on the selected row does.</summary>
    public void OpenMenu()
    {
        var (x, y) = (Bounds.X + 4, Bounds.Y + Math.Max(0, Selected - _top) + 1);
        Pressed?.Invoke(Selected, new() { RawEvent = new() { X = x, Y = y, Kind = TerminalMouseKind.Down, Button = TerminalMouseButton.Right }, UiX = x, UiY = y });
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

    public bool Scroll(TerminalKey key)
    {
        var page = Math.Max(1, Bounds.Height - 1);
        var rows = key switch { TerminalKey.Up => -1, TerminalKey.Down => 1, TerminalKey.PageUp => -page, TerminalKey.PageDown => page, _ => 0 };
        if (rows != 0) ScrollTo(_top + rows);
        return rows != 0;
    }

    void DragTo(int y) => ScrollTo((int)((long)Math.Clamp(y, 0, Bounds.Height) * Count() / Math.Max(1, Bounds.Height)) - Bounds.Height / 2);

    void ScrollTo(int top)
    {
        _top = Math.Clamp(top, 0, Math.Max(0, Count() - Bounds.Height));
        Redraw();
    }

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
        var plain = IsPopup ? Palette.PopupBase : Palette.PanelBase;
        var showsSelection = IsPopup || (ShowsSelection?.Invoke() ?? HasFocus);
        for (var y = 0; y < height; y++)
        {
            var row = _top + y;
            var isSelected = row < count && (row == Selected && showsSelection || IsMarked?.Invoke(row) == true);
            var style = !isSelected ? plain : IsPopup ? Palette.PopupSelectedRow : Palette.SelectedRow;
            for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y + y, new Rune(' '), x < width ? style : plain);
            if (row < count) Draw(buffer, row, new Rectangle(Bounds.X, Bounds.Y + y, width, 1), style);
        }
        if (count == 0) Note.Draw(buffer, Bounds, Placeholder());
        if (HasScrollBar) new ScrollBar(height, count, _top, []).Draw(buffer, Bounds.Right - 1, Bounds.Y, default);
    }
}

sealed class Note(Func<string> text) : Visual
{
    public static int HeightOf(string text, int cells) => Wrap(text, cells - 2).Count();

    static IEnumerable<string> Wrap(string text, int cells)
    {
        foreach (var line in text.Split('\n'))
        {
            var rest = line;
            while (CellText.Width(rest, 4) > cells && CellText.ColumnAt(rest, cells, 4) is > 0 and var end)
            {
                var word = end;
                while (word > 0 && char.IsAsciiLetterOrDigit(rest[word - 1]) && char.IsAsciiLetterOrDigit(rest[word])) word--;
                if (word > 0) end = word;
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

sealed record ListRow(params (string Text, Tone Color)[] Left)
{
    /// <summary>Stays whole. What does not fit beside it is cut off the left side.</summary>
    public (string Text, Tone Color)[] Right { get; init; } = [];
    /// <summary>Goes to the right too, but gives way to the left side and loses its start first. For paths.</summary>
    public string Detail { get; init; } = "";
    public Action? Open { get; init; }
    /// <summary>What the Tab key puts into the field above the list.</summary>
    public string? Completion { get; init; }
    /// <summary>What one click does, for a row where that is less than <see cref="Open"/>.</summary>
    public Action? Preview { get; init; }
    /// <summary>Opens it beside the active editor. Null when there is no difference.</summary>
    public Action? OpenAside { get; init; }
    /// <summary>Shows what it opens while the user is still choosing.</summary>
    public Action? Show { get; init; }

    public int Width => Left.Concat(Right).Sum(part => CellText.Width(part.Text, 4));

    public bool Contains(string[] words)
    {
        var text = string.Concat(Left.Concat(Right).Select(part => part.Text)) + Detail;
        return words.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>0 when a part on the left side is the text, 1 when one starts with it, and 2 for all others.</summary>
    public int RankOf(string text) => Left.Min(part => !part.Text.AsSpan().Trim().StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 2 : part.Text.AsSpan().Trim().Length > text.Length ? 1 : 0);

    public void Draw(CellBuffer buffer, Rectangle area, Style style)
    {
        var right = area.Right - 1 - Right.Sum(part => CellText.Width(part.Text, 4));
        var end = Draw(Left, area.X + 1, Right.Length > 0 ? right - 1 : right);
        Draw(Right, Math.Max(right, area.X + 1), area.Right);
        var detail = CellText.FitEnd(Detail, right - end - 3);
        Draw([(detail, Palette.Muted)], right - CellText.Width(detail, 4), right);

        int Draw((string Text, Tone Color)[] parts, int x, int limit)
        {
            foreach (var (text, color) in parts)
            {
                var shown = CellText.Fit(text, limit - x);
                buffer.Write(x, area.Y, shown, Palette.Tint(style, color));
                x += CellText.Width(shown, 4);
            }
            return x;
        }
    }
}
