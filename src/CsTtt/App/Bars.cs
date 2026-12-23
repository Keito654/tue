using System.Text;
using CsTtt.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace CsTtt.App;

/// <summary>One entry of the status bar. It is hidden while the text is empty.</summary>
/// <param name="IsFlexible">For a long text on the right: it is cut to the free room, and gives way to a message.</param>
sealed record StatusItem(Func<string> Text, Action? Click = null, bool IsFlexible = false);

/// <summary>The bottom row: items on the left, a passing message, items on the right.</summary>
sealed class StatusBar : Visual
{
    readonly State<int> _version = new(0);
    readonly List<(int Start, int End, Action Click)> _hits = [];
    (string Text, bool IsError) _message = ("", false);
    long _messageId;

    public StatusBar() => HorizontalAlignment = Align.Stretch;

    public List<StatusItem> Left { get; } = [];
    public List<StatusItem> Right { get; } = [];
    public string Message => _message.Text;

    public void Redraw() => _version.Value++;

    /// <summary>Shows a message. It goes away after a few seconds, errors stay longer.</summary>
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
        => SizeHints.Flex(new Size(0, 1), new Size(0, 1), new Size(int.MaxValue, 1), 1, 0, 1, 0);

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        _hits.Clear();
        var style = Palette.PanelBase.WithForeground(Palette.Muted);
        for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y, new Rune(' '), style);
        var left = Bounds.X + 1;
        foreach (var item in Left) left = Draw(item.Text(), item.Click, left, Bounds.Right);
        var right = Bounds.Right;
        foreach (var item in Enumerable.Reverse(Right))
        {
            var text = item.Text();
            if (item.IsFlexible) text = _message.Text.Length > 0 ? "" : CellText.Fit(text, right - left - 2);
            var width = CellText.Width(text, 4);
            if (width == 0 || right - width - 2 < left) continue;
            right -= width + 2;
            Draw(text, item.Click, right, Bounds.Right);
        }
        if (_message.Text.Length > 0 && right - left > 1)
            buffer.Write(left, Bounds.Y, CellText.Fit(_message.Text, right - left - 1), style.WithForeground(_message.IsError ? Palette.Danger : Palette.Text));

        int Draw(string text, Action? onClick, int x, int limit)
        {
            if (text.Length == 0 || x >= limit) return x;
            text = CellText.Fit(text, limit - x);
            buffer.Write(x, Bounds.Y, text, style);
            var end = x + CellText.Width(text, 4);
            if (onClick is { } click) _hits.Add((x, end, click));
            return end + 2;
        }
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button != TerminalMouseButton.Left || _hits.FirstOrDefault(h => e.UiX >= h.Start && e.UiX < h.End).Click is not { } click) return;
        e.Handled = true;
        click();
    }
}

/// <summary>A tool that lives in the sidebar or in the bottom panel.</summary>
interface IPanel
{
    string Title { get; }
    Visual View { get; }
    /// <summary>What gets the focus when the panel is opened by key.</summary>
    Visual FocusTarget { get; }
    /// <summary>Called each time the panel comes into view, a good moment to refresh.</summary>
    void OnShown() { }
    /// <summary>Entries of the "⋮" menu.</summary>
    IEnumerable<XenoAtom.Terminal.UI.Controls.MenuItem> Menu => [];
}

/// <summary>The left pane: one row of panel names and the selected panel.</summary>
sealed class Sidebar : Visual
{
    readonly TabStrip _strip;
    readonly Chip _menu;
    readonly List<IPanel> _panels = [];
    readonly State<int> _version = new(0);
    IPanel? _current;

    public Sidebar(Action<Visual> focus)
    {
        _strip = new TabStrip(() => ([.. _panels.Select(p => new TabLabel(p.Title, CanClose: false))], _current is null ? -1 : _panels.IndexOf(_current), HasFocusWithin))
        {
            Select = i => { Show(_panels[i]); focus(_panels[i].FocusTarget); },
        };
        _menu = new Chip("⋮", () => { if (_current?.Menu.ToArray() is { Length: > 0 } items) ContextMenu.Show(this, items, Bounds.Right - 2, Bounds.Y + 1); });
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        AttachChild(_strip);
        AttachChild(_menu);
    }

    public IPanel? Current => _current;
    public IReadOnlyList<IPanel> Panels => _panels;

    public void Add(IPanel panel)
    {
        _panels.Add(panel);
        if (_current is null) Show(panel);
        _strip.Redraw();
    }

    public void Remove(IPanel panel)
    {
        _panels.Remove(panel);
        if (_current == panel)
        {
            DetachChild(panel.View);
            _current = null;
            if (_panels.Count > 0) Show(_panels[0]);
        }
        _version.Value++;
        _strip.Redraw();
    }

    public void Show(IPanel panel)
    {
        if (_current != panel)
        {
            if (_current is not null) DetachChild(_current.View);
            _current = panel;
            AttachChild(panel.View);
            _version.Value++;
            _strip.Redraw();
        }
        panel.OnShown();
    }

    protected override int ChildrenCount => _current is null ? 2 : 3;
    protected override Visual GetChild(int index) => index switch { 0 => _strip, 1 => _menu, _ => _current!.View };

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        _ = _version.Value;
        for (var i = 0; i < ChildrenCount; i++) GetChild(i).Measure(constraints);
        return SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);
    }

    protected override void ArrangeCore(in Rectangle r)
    {
        base.ArrangeCore(r);
        var menu = Math.Min(3, r.Width);
        _strip.Arrange(new Rectangle(r.X, r.Y, r.Width - menu, Math.Min(1, r.Height)));
        _menu.Arrange(new Rectangle(r.Right - menu, r.Y, menu, Math.Min(1, r.Height)));
        _current?.View.Arrange(new Rectangle(r.X, r.Y + 1, r.Width, Math.Max(0, r.Height - 1)));
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        for (var y = 0; y < Bounds.Height; y++)
            for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y + y, new Rune(' '), Palette.PanelBase);
    }
}
