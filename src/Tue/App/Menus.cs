using System.Text;
using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.App;

static class ContextMenu
{
    /// <summary>Opens a menu at a screen cell.</summary>
    public static void Show(Visual target, IEnumerable<MenuItem> items, int x, int y) => new MenuSheet(target.App!).Open([.. items], x, y);
}

/// <summary>An entry shows its icon before the text. Every entry of a menu moves over when one of them has any, so an entry that could be on has an empty one.</summary>
static class Checks
{
    public static MenuItem Checked(this MenuItem item, bool isOn)
    {
        item.Icon = isOn ? "✓" : "";
        return item;
    }

    public static string TextOf(Visual? visual) => (visual as TextBlock)?.Text ?? "";
}

/// <summary>The titles of the menus in the first row of the window.</summary>
sealed class MenuBar : Visual, IHasPointerShape
{
    readonly List<(string Title, char Letter, Func<IReadOnlyList<MenuItem>> Items)> _menus = [];
    readonly State<int> _version = new(0);

    public MenuBar() => HorizontalAlignment = Align.Stretch;

    public int Count => _menus.Count;

    /// <param name="items">Makes the entries each time the menu opens, because they show settings and keys.</param>
    public int Add(string title, char letter, Func<IReadOnlyList<MenuItem>> items)
    {
        _menus.Add((title, letter, items));
        return _menus.Count - 1;
    }

    public IReadOnlyList<MenuItem> ItemsOf(int menu) => _menus[menu].Items();
    public int IndexOf(char letter) => _menus.FindIndex(menu => menu.Letter == char.ToLowerInvariant(letter));

    public void Redraw() => _version.Value++;

    public void Open(int menu) => new MenuSheet(App!).Open(this, menu);
    /// <summary>Selects the first title. Arrow keys and letters go on from there.</summary>
    public void Enter() => new MenuSheet(App!).Enter(this);

    IEnumerable<(int Menu, int Start, int End)> Places
    {
        get
        {
            var x = Bounds.X + 1;
            for (var i = 0; i < _menus.Count; i++)
            {
                var end = x + CellText.Width(_menus[i].Title, 4) + 2;
                yield return (i, x, end);
                x = end + 1;
            }
        }
    }

    public int MenuAt(int x) => Places.Where(place => x >= place.Start && x < place.End).Select(place => place.Menu).FirstOrDefault(-1);
    public string? ShapeAt(int x, int y) => MenuAt(x) >= 0 ? "pointer" : null;
    public int StartOf(int menu) => Places.ElementAt(menu).Start;

    public void Draw(CellBuffer buffer, int y, int width, int active)
    {
        for (var x = 0; x < width; x++) buffer.SetCell(Bounds.X + x, y, new Rune(' '), Palette.MenuItem);
        foreach (var (menu, start, end) in Places)
            if (end <= Bounds.X + width) buffer.Write(start, y, $" {_menus[menu].Title} ", menu == active ? Palette.MenuActive : Palette.MenuItem);
    }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(new Size(0, 1), new Size(0, 1), new Size(int.MaxValue, 1), 1, 0, 1, 0);

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        Draw(buffer, Bounds.Y, Bounds.Width, active: IsHovered ? _hovered : -1);
    }

    int _hovered = -1;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (MenuAt(e.UiX) is var menu && menu == _hovered) return;
        _hovered = menu;
        Redraw();
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button != TerminalMouseButton.Left || MenuAt(e.UiX) is not (>= 0 and var menu)) return;
        e.Handled = true;
        if (!e.IsSecondReport()) Open(menu);
    }
}

/// <summary>Lies over the whole window while a menu is open, and draws it with its submenus. What an entry does runs after the sheet is gone and the focus is back.</summary>
/// <remarks>The menus of the framework have no place for keys on the right side or for check marks.</remarks>
sealed class MenuSheet : Visual, IModalVisual
{
    sealed class Level(IReadOnlyList<MenuItem> items, int row = 0)
    {
        public IReadOnlyList<MenuItem> Items => items;
        /// <summary>Which entry of the level before opened this one.</summary>
        public int Row => row;
        public int Selected { get; set; } = -1;
        public int Top { get; set; }
    }

    readonly TerminalApp _app;
    readonly Visual? _before;
    readonly List<Level> _levels = [];
    readonly State<int> _version = new(0);
    MenuBar? _bar;
    int _menu = -1;
    (int X, int Y) _at;
    Rectangle _control;
    bool _isArmed;

    public MenuSheet(TerminalApp app)
    {
        (_app, _before) = (app, app.FocusedElement);
        Focusable = true;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
    }

    public bool IsModal => true;

    public void Open(IReadOnlyList<MenuItem> items, int x, int y)
    {
        _at = (x, y);
        _levels.Add(new(items));
        Step(1);
        Show();
    }

    /// <summary>Opens a list below a control, as wide as the control or wider.</summary>
    public void Open(IReadOnlyList<MenuItem> items, Rectangle control, int selected)
    {
        (_at, _control) = ((control.X, control.Bottom), control);
        _levels.Add(new(items));
        if (selected >= 0) Select(_levels[0], selected);
        Show();
    }

    public void Open(MenuBar bar, int menu)
    {
        _bar = bar;
        Turn(menu, open: true);
        Show();
    }

    public void Enter(MenuBar bar)
    {
        _bar = bar;
        Turn(0, open: false);
        Show();
    }

    void Show()
    {
        ((WindowLayer)_app.Root).AddWindow(this);
        _app.Focus(this);
    }

    void Close(Action? then = null)
    {
        if (App is null) return;
        ((WindowLayer)_app.Root).RemoveWindow(this);
        if (_before?.App == _app) _app.Focus(_before);
        if (then is not null) _app.Post(then);
    }

    void Redraw() => _version.Value++;

    /// <summary>Goes to another title of the menu bar.</summary>
    void Turn(int menu, bool open)
    {
        (_menu, _at) = ((menu + _bar!.Count) % _bar.Count, default);
        _at = (_bar.StartOf(_menu), _bar.Bounds.Y + 1);
        _levels.Clear();
        if (open)
        {
            _levels.Add(new(_bar.ItemsOf(_menu)));
            Step(1);
        }
        Redraw();
    }

    static bool IsChoice(MenuItem item) => !item.IsSeparator && item.IsEnabled;

    void Step(int direction)
    {
        var level = _levels[^1];
        var count = level.Items.Count;
        var row = level.Selected < 0 && direction < 0 ? count : level.Selected;
        for (var i = 0; i < count; i++)
        {
            row = (row + direction + count) % count;
            if (IsChoice(level.Items[row])) { Select(level, row); return; }
        }
    }

    void Select(Level level, int row)
    {
        level.Selected = row;
        var rows = Math.Max(1, BoxOf(_levels.IndexOf(level)).Height - 2);
        level.Top = Math.Clamp(level.Top, Math.Max(0, row - rows + 1), Math.Max(0, row));
        Redraw();
    }

    bool OpenSubmenu()
    {
        if (_levels is not [.., { Selected: >= 0 and var row } level] || level.Items[row].Items is not { Count: > 0 } items) return false;
        _levels.Add(new([.. items], row));
        Step(1);
        return true;
    }

    void Run(MenuItem item)
    {
        if (IsChoice(item) && item.Action.Invoke is { } run) Close(run);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        if (Stroke.From(e.RawEvent, Stroke.EncodingOf(_app)) is not { } key) return;
        switch (key.ToString())
        {
            case "escape" when _levels.Count > 1: _levels.RemoveAt(_levels.Count - 1); Redraw(); break;
            case "escape" or "f10": Close(); break;
            case "down" or "up" or "enter" or "space" when _levels.Count == 0: Turn(_menu, open: true); break;
            case "tab" or "shift+tab" or "home" or "end" when _levels.Count == 0: break;
            case "down" or "tab": Step(1); break;
            case "up" or "shift+tab": Step(-1); break;
            case "home": _levels[^1].Selected = -1; Step(1); break;
            case "end": _levels[^1].Selected = -1; Step(-1); break;
            case "right" when _levels.Count > 0 && OpenSubmenu(): break;
            case "right" when _bar is not null: Turn(_menu + 1, _levels.Count > 0); break;
            case "left" when _levels.Count > 1: _levels.RemoveAt(_levels.Count - 1); Redraw(); break;
            case "left" when _bar is not null: Turn(_menu - 1, _levels.Count > 0); break;
            case "enter" or "space":
                if (!OpenSubmenu() && _levels[^1] is { Selected: >= 0 and var row } level) Run(level.Items[row]);
                break;
            default:
                if (_bar is not null && key is { Key: [var letter], Modifiers: TerminalModifiers.Alt or TerminalModifiers.None } && _bar.IndexOf(letter) is >= 0 and var menu) Turn(menu, open: true);
                break;
        }
    }

    // Letters that a menu knows arrive as text too.
    protected override void OnTextInput(TextInputEventArgs e) => e.Handled = true;

    (Level Level, int Row)? RowAt(int x, int y)
    {
        for (var i = _levels.Count - 1; i >= 0; i--)
            if (BoxOf(i) is var box && box.Contains(x, y))
                return (_levels[i], y > box.Y && y < box.Bottom - 1 && x > box.X && x < box.Right - 1 ? TopOf(_levels[i], box) + y - box.Y - 1 : -1);
        return null;
    }

    int TitleAt(int x, int y) => _bar is not null && y == _bar.Bounds.Y ? _bar.MenuAt(x) : -1;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        _isArmed = true;
        if (TitleAt(e.UiX, e.UiY) is >= 0 and var menu) { if (menu != _menu) Turn(menu, _levels.Count > 0); }
        else if (RowAt(e.UiX, e.UiY) is (var level, >= 0 and var row) && !IsOpenAt(level, row)) Point(level, row);
    }

    /// <summary>Whether an entry is selected, and its submenu is open if it has one. The first entry of a menu is selected before the pointer comes to it.</summary>
    bool IsOpenAt(Level level, int row) => level.Selected == row && (level.Items[row].Items.Count == 0 || level != _levels[^1]);

    void Point(Level level, int row)
    {
        _levels.RemoveRange(_levels.IndexOf(level) + 1, _levels.Count - _levels.IndexOf(level) - 1);
        Select(level, IsChoice(level.Items[row]) ? row : -1);
        OpenSubmenu();
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        e.Handled = true;
        if (e.IsSecondReport()) return;
        _isArmed = true;
        if (TitleAt(e.UiX, e.UiY) is >= 0 and var menu && (menu != _menu || _levels.Count == 0)) Turn(menu, open: true);
        else if (RowAt(e.UiX, e.UiY) is not var (level, row)) Close();
        else if (row >= 0 && !IsOpenAt(level, row))
        {
            Point(level, row);
            // In a small window the submenu can still open over the pointer.
            _isArmed = RowAt(e.UiX, e.UiY)?.Level == level;
        }
    }

    /// <summary>Entries run when the button is let go, so a press on the title can go on to an entry. The click that opened the menu does not count.</summary>
    protected override void OnPointerReleased(PointerEventArgs e)
    {
        if (_isArmed && e.Button == TerminalMouseButton.Left && RowAt(e.UiX, e.UiY) is (var level, >= 0 and var row) && level.Items[row].Items.Count == 0) Run(level.Items[row]);
    }

    protected override void OnPointerWheel(PointerEventArgs e)
    {
        e.Handled = true;
        if (RowAt(e.UiX, e.UiY) is not var (level, _)) return;
        level.Top = TopOf(level, BoxOf(_levels.IndexOf(level))) + (e.WheelDelta > 0 ? -1 : 1);
        Redraw();
    }

    /// <summary>The first entry that shows. A window that has grown since the menu scrolled has room for some of those above it.</summary>
    static int TopOf(Level level, Rectangle box) => Math.Clamp(level.Top, 0, Math.Max(0, level.Items.Count - box.Height + 2));

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);

    static bool HasChecks(IReadOnlyList<MenuItem> items) => items.Any(item => item.Icon is not null);

    static int WidthOf(IReadOnlyList<MenuItem> items)
    {
        var keys = items.Max(item => CellText.Width(Checks.TextOf(item.Shortcut), 4));
        return Math.Max(15, 6 + items.Max(item => CellText.Width(Checks.TextOf(item.Header), 4)) + (HasChecks(items) ? 2 : 0) + (keys > 0 ? keys + 2 : 0) + (items.Any(item => item.Items.Count > 0) ? 2 : 0));
    }

    Rectangle BoxOf(int index)
    {
        var (level, window) = (_levels[index], _app.Root.Bounds);
        if (level.Items.Count == 0) return default;
        var (width, height) = (Math.Min(Math.Max(WidthOf(level.Items), _control.Width), window.Width), level.Items.Count + 2);
        int x, y;
        if (index > 0)
        {
            var parent = BoxOf(index - 1);
            (x, y) = (parent.Right - 1, parent.Y + level.Row - TopOf(_levels[index - 1], parent));
            if (x + width > window.Right) x = parent.X - width + 1;
            if (x < window.X)
            {
                // Next to the entry rather than over it, because the pointer is there.
                x = window.Right - width;
                y += y + 2 + height <= window.Bottom ? 2 : 1 - height;
            }
        }
        else
        {
            (x, y) = _at;
            // Above the pointer or the control rather than over it.
            if (_bar is null && y + height > window.Bottom && y - _control.Height - height >= window.Y) y -= _control.Height + height;
        }
        var top = _bar is null ? window.Y : Math.Min(_at.Y, window.Bottom - 3);
        height = Math.Min(height, window.Bottom - top);
        return new(Math.Clamp(x, window.X, window.Right - width), Math.Clamp(y, top, window.Bottom - height), width, height);
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        // Also for a menu bar that is hidden, so it shows where the arrow keys go.
        _bar?.Draw(buffer, _bar.Bounds.Y, Bounds.Width, _menu);
        for (var i = 0; i < _levels.Count; i++) Draw(buffer, _levels[i], BoxOf(i));
    }

    static void Draw(CellBuffer buffer, Level level, Rectangle box)
    {
        if (box.Width == 0) return;
        var (plain, line) = (Palette.PopupBase, Palette.PopupBase.WithForeground(Palette.Border));
        var frame = new LineJoints();
        frame.AddBox(box);
        foreach (var (x, y, glyph) in frame.In(Palette.Lines)) buffer.SetCell(x, y, glyph, line);
        var top = TopOf(level, box);
        for (var i = 0; i < box.Height - 2; i++)
        {
            var (item, y) = (level.Items[top + i], box.Y + 1 + i);
            var isSelected = top + i == level.Selected;
            var style = isSelected ? Palette.PopupSelectedRow : item.IsEnabled ? plain : Palette.PopupDim;
            for (var x = box.X + 1; x < box.Right - 1; x++) buffer.SetCell(x, y, item.IsSeparator ? Palette.Lines.Horizontal : new Rune(' '), item.IsSeparator ? line : style);
            if (item.IsSeparator) continue;
            var (start, end) = (box.X + (item.Icon is null ? 2 : 3), box.Right - (item.Items.Count > 0 ? 4 : 2));
            buffer.Write(box.X + 1, y, Checks.TextOf(item.Icon), style);
            if (Checks.TextOf(item.Shortcut) is { Length: > 0 } keys)
            {
                end -= CellText.Width(keys, 4);
                buffer.Write(end, y, keys, isSelected ? style : Palette.PopupDim);
                end -= 2;
            }
            buffer.Write(start, y, CellText.Fit(Checks.TextOf(item.Header), end - start), style);
            if (item.Items.Count > 0) buffer.Write(box.Right - 3, y, Icons.ChevronRight, style);
        }
        // More of them than rows.
        if (top > 0) buffer.Write(box.Right - 3, box.Y, Icons.ChevronUp, line);
        if (top + box.Height - 2 < level.Items.Count) buffer.Write(box.Right - 3, box.Bottom - 1, Icons.ChevronDown, line);
    }
}
