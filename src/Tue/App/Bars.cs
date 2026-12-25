using System.Text;
using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.App;

/// <param name="IsFlexible">Gets the space that the other items on its side leave, and gives it to messages.</param>
sealed record StatusItem(Func<string> Text, Action? Click = null, bool IsFlexible = false);

sealed class StatusBar : Visual, IHasPointerShape
{
    readonly State<int> _version = new(0);
    readonly List<(int Start, int End, Action Click)> _hits = [];
    (string Text, bool IsError) _message = ("", false);
    long _messageId;

    public StatusBar() => HorizontalAlignment = Align.Stretch;

    public List<StatusItem> Left { get; } = [];
    public List<StatusItem> Right { get; } = [];
    public string Message => _message.Text;
    /// <summary>Takes the place of the message while it is not empty.</summary>
    public Func<string> Hint { get; set; } = () => "";
    /// <summary>Whether the row is there only for a message or a hint.</summary>
    public Func<bool> IsHidden { get; set; } = () => false;

    public void Redraw() => _version.Value++;

    public void Show(string text, bool isError, Action<Action> post)
    {
        _message = (text.ReplaceLineEndings(" "), isError);
        var id = ++_messageId;
        Redraw();
        _ = Task.Delay(TimeSpan.FromSeconds(isError ? 15 : 5)).ContinueWith(_ => post(() =>
        {
            if (id != _messageId) return;
            _message = ("", false);
            Redraw();
        }), TaskScheduler.Default);
    }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        _ = _version.Value;
        var rows = IsHidden() && Message.Length + Hint().Length == 0 ? 0 : 1;
        return SizeHints.Flex(new Size(0, rows), new Size(0, rows), new Size(int.MaxValue, rows), 1, 0, 1, 0);
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        _hits.Clear();
        if (Bounds.Height == 0) return;
        var style = Palette.StatusBar;
        for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y, new Rune(' '), style);
        const int leftGap = 2, rightGap = 3;
        var left = Bounds.X + 1;
        foreach (var item in Left.Where(item => !item.IsFlexible)) left = Draw(item.Text(), item.Click, left, Bounds.Right);
        var (message, isError) = Hint() is { Length: > 0 } hint ? (hint, false) : _message;
        var right = Bounds.Right + rightGap - 1;
        foreach (var item in Enumerable.Reverse(Right))
        {
            var text = item.Text();
            var width = CellText.Width(text, 4);
            if (width == 0) continue;
            // A message soon goes away again, and nobody can scroll to what did not fit.
            if (right - rightGap - width < left + (message.Length > 0 ? CellText.Width(message, 4) + leftGap : 0)) break;
            right -= rightGap + width;
            Draw(text, item.Click, right, Bounds.Right);
        }
        if (message.Length > 0) buffer.Write(left, Bounds.Y, CellText.Fit(message, Math.Max(0, right - left - leftGap)), isError ? style.WithForeground(Palette.Danger) : style);
        else foreach (var item in Left.Where(item => item.IsFlexible)) left = Draw(item.Text(), item.Click, left, right - leftGap);

        int Draw(string text, Action? onClick, int x, int limit)
        {
            if (text.Length == 0 || x >= limit) return x;
            text = CellText.Fit(text, limit - x);
            buffer.Write(x, Bounds.Y, text, style);
            var end = x + CellText.Width(text, 4);
            if (onClick is { } click) _hits.Add((x, end, click));
            return end + leftGap;
        }
    }

    public string? ShapeAt(int x, int y) => _hits.Exists(hit => x >= hit.Start && x < hit.End) ? "pointer" : null;

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button != TerminalMouseButton.Left || _hits.FirstOrDefault(h => e.UiX >= h.Start && e.UiX < h.End).Click is not { } click) return;
        e.Handled = true;
        if (!e.IsSecondReport()) click();
    }
}
