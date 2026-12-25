using System.Text;
using Tue.App;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.Editing;

/// <summary>The frame of the <see cref="FindBar"/> over the top right corner of the text, laid out as in ttt.</summary>
sealed class FindBox : Visual
{
    const int Widest = 40;
    /// <summary>From the frame to the text of the inputs, where the arrow is.</summary>
    const int TextStart = 3;
    const int NarrowestText = 4;
    const string Up = "▲", Down = "▼";

    readonly InputBox _find;
    readonly InputBox _replace;
    readonly State<(string Count, string Message, bool IsError)> _told = new(("", "", false));
    (string Count, bool HasArrows, bool HasClose) _shown;

    public FindBox(InputBox find, InputBox replace)
    {
        (_find, _replace) = (find, replace);
        _replace.IsVisible = false;
        AttachChild(find);
        AttachChild(replace);
    }

    public required Action<int> Step { get; init; }
    public required Action Close { get; init; }
    public required Action ToggleReplace { get; init; }
    public required Func<bool> CanReplace { get; init; }

    /// <summary>Shows how many matches there are, and a message on a row of its own.</summary>
    public void Tell(string count, string message = "", bool isError = false) => _told.Value = (count, message, isError);

    public Rectangle PlaceOn(Rectangle text)
    {
        // The scroll bar stays free.
        var width = Math.Clamp(text.Width - 1, 0, Widest);
        return new(text.Right - 1 - width, text.Y, width, Math.Min(Rows, text.Height));
    }

    int Rows => 3 + (_replace.IsVisible ? 1 : 0) + (_told.Value.Message.Length > 0 ? 1 : 0);

    protected override int ChildrenCount => 2;
    protected override Visual GetChild(int index) => index == 0 ? _find : _replace;

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        _find.Measure(constraints);
        _replace.Measure(constraints);
        return SizeHints.Fixed(new Size(Widest, Rows));
    }

    protected override void ArrangeCore(in Rectangle r)
    {
        var room = Math.Max(0, r.Width - 2 - TextStart);
        var count = _told.Value.Count is { Length: > 0 } text ? $" {text}" : "";
        var hasArrows = count.Length > 0 && count != " 0/0" || _replace.IsVisible;
        // What fits least goes first, so that a few cells for text always stay.
        if (WidthOf(count, hasArrows, true) > room - NarrowestText) count = "";
        if (WidthOf(count, hasArrows, true) > room - NarrowestText) hasArrows = false;
        _shown = (count, hasArrows, WidthOf(count, hasArrows, true) <= room - NarrowestText);
        // An input keeps a cell of its own before the text.
        _find.Arrange(new(r.X + TextStart, r.Y + 1, 1 + room - WidthOf(_shown.Count, _shown.HasArrows, _shown.HasClose), Math.Min(1, Math.Max(0, r.Height - 1))));
        _replace.Arrange(new(r.X + TextStart, r.Y + 2, 1 + room, Math.Min(1, Math.Max(0, r.Height - 2))));
    }

    static int WidthOf(string count, bool hasArrows, bool hasClose) => CellText.Width(count, 4) + (hasArrows ? 4 : 0) + (hasClose ? 3 : 0);

    protected override void RenderOverride(CellBuffer buffer)
    {
        var (r, lines, frame, inside) = (Bounds, Palette.Lines, Palette.Base.WithForeground(Palette.Border), Palette.Input);
        if (r.Width < 2 || r.Height < 2) return;
        for (var y = r.Y; y < r.Bottom; y++)
        {
            var (isTop, isBottom) = (y == r.Y, y == r.Bottom - 1);
            buffer.SetCell(r.X, y, isTop ? lines.TopLeft : isBottom ? lines.BottomLeft : lines.Vertical, frame);
            for (var x = r.X + 1; x < r.Right - 1; x++) buffer.SetCell(x, y, isTop || isBottom ? lines.Horizontal : new Rune(' '), isTop || isBottom ? frame : inside);
            buffer.SetCell(r.Right - 1, y, isTop ? lines.TopRight : isBottom ? lines.BottomRight : lines.Vertical, frame);
        }
        if (r.Height < 3) return;
        var muted = inside.WithForeground(Palette.Muted);
        if (CanReplace() && r.Width > TextStart) buffer.SetCell(r.X + 2, r.Y + 1, _replace.IsVisible ? Icons.ChevronDown : Icons.ChevronRight, muted);
        buffer.Write(_find.Bounds.Right, r.Y + 1, $"{_shown.Count}{(_shown.HasArrows ? $" {Up} {Down}" : "")}{(_shown.HasClose ? $" {Icons.Close} " : "")}", muted);
        var (_, message, isError) = _told.Value;
        if (message.Length > 0 && r.Height > 3) buffer.Write(r.X + TextStart + 1, r.Bottom - 2, CellText.Fit(message, Math.Max(0, r.Width - 2 - TextStart)), isError ? inside.WithForeground(Palette.Danger) : muted);
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.OriginalSource != this) return;
        e.Handled = true;
        if (e.Button != TerminalMouseButton.Left || e.IsSecondReport() || e.LocalY != 1) return;
        var close = Bounds.Width - 4;
        var next = close - (_shown.HasClose ? 1 : -2);
        if (e.LocalX is > 0 and <= TextStart && CanReplace()) ToggleReplace();
        else if (_shown.HasClose && e.LocalX >= close) Close();
        else if (_shown.HasArrows && e.LocalX is var x && x >= next - 3 && x <= next) Step(x >= next - 1 ? 1 : -1);
    }
}
