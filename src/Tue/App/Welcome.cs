using System.Text;
using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.App;

/// <summary>What an editor group shows while no file is open: the name of the program and commands to begin with.</summary>
sealed class Welcome : Visual, IHasPointerShape
{
    // Gives way to a smaller one before the space between the commands does.
    static readonly string[][] Titles =
    [
        [
            "████████╗██╗   ██╗███████╗",
            "╚══██╔══╝██║   ██║██╔════╝",
            "   ██║   ██║   ██║█████╗  ",
            "   ██║   ██║   ██║██╔══╝  ",
            "   ██║   ╚██████╔╝███████╗",
            "   ╚═╝    ╚═════╝ ╚══════╝",
        ],
        [
            "┏┳┓ ╻ ╻ ┏━╸",
            " ┃  ┃ ┃ ┣╸ ",
            " ╹  ┗━┛ ┗━╸",
        ],
        ["tue"],
    ];
    const string Subtitle = "ターミナルのテキストエディタ";
    const string Hint = "↑↓ 選択   enter 開く";

    readonly record struct Layout(string[] Title, int Gap, bool HasHint, int Top, int Height);

    readonly CommandTable _commands;
    readonly State<int> _selected = new(0);
    Rectangle[] _rows = [];

    public Welcome(CommandTable commands)
    {
        _commands = commands;
        Focusable = true;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
    }

    Command[] Items => [.. from id in (string[])["workspace.openFolder", "file.new", "file.quickOpen", "settings.open", "command.palette"] where _commands.Has(id) select _commands[id]];

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);

    static Layout Lay(int width, int height, int count)
    {
        foreach (var gap in (int[])[1, 0])
            foreach (var title in Titles)
            {
                var rows = title.Length + 1 + gap + count + (count - 1) * gap + (title.Length > 1 ? 2 : 0);
                if (title[0].Length > width || rows > height) continue;
                var hasHint = rows + 2 <= height;
                if (hasHint) rows += 2;
                return new(title, gap, hasHint, (height - rows) / 2, rows);
            }
        return new([], 0, false, Math.Max(0, (height - count) / 2), Math.Min(count, height));
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        var (r, items, muted) = (Bounds, Items, Palette.Base.WithForeground(Palette.Muted));
        buffer.ClearCurrentClip(Palette.Base);
        var layout = Lay(r.Width, r.Height, items.Length);
        var y = r.Y + layout.Top;
        foreach (var line in layout.Title) buffer.Write(r.X + (r.Width - line.Length) / 2, y++, line, Palette.Base.WithForeground(Palette.BorderActive));
        if (layout.Title.Length > 1) { Center(y + 1, Subtitle); y += 2; }
        if (layout.Title.Length > 0) y += 1 + layout.Gap;

        var keys = items.Select(item => _commands.ShortcutOf(item.Id) ?? "").ToArray();
        var width = Math.Min(r.Width, items.Zip(keys, (item, key) => CellText.Width(item.Title, 4) + 6 + key.Length).Max() + 4);
        _rows = [.. items.Select((_, i) => new Rectangle(r.X + (r.Width - width) / 2, y + i * (1 + layout.Gap), width, 1))];
        for (var i = 0; i < items.Length && _rows[i] is var row && row.Y < r.Bottom; i++)
        {
            var isSelected = i == _selected.Value && HasFocus;
            if (isSelected) for (var x = row.X; x < row.Right; x++) buffer.SetCell(x, row.Y, new Rune(' '), Palette.PopupSelectedRow);
            buffer.Write(row.X + 2, row.Y, CellText.Fit(items[i].Title, Math.Max(0, width - 4)), isSelected ? Palette.PopupSelectedRow : Palette.Base);
            if (width - 6 - CellText.Width(items[i].Title, 4) >= keys[i].Length) buffer.Write(row.Right - 2 - keys[i].Length, row.Y, keys[i], isSelected ? Palette.PopupSelectedRow : muted);
        }
        if (layout.HasHint) Center(r.Y + layout.Top + layout.Height - 1, Hint);

        void Center(int row, string text) => buffer.Write(r.X + Math.Max(0, r.Width - CellText.Width(text, 4)) / 2, row, CellText.Fit(text, r.Width), muted);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var (items, at) = (Items, _selected.Value);
        int? to = e.Key switch
        {
            TerminalKey.Up => (at + items.Length - 1) % items.Length,
            TerminalKey.Down => (at + 1) % items.Length,
            TerminalKey.Home => 0,
            TerminalKey.End => items.Length - 1,
            _ => null,
        };
        if (e.Modifiers != TerminalModifiers.None) return;
        if (to is { } next) _selected.Value = next;
        else if (e.Key == TerminalKey.Enter) items[at].Run();
        else return;
        e.Handled = true;
    }

    public string? ShapeAt(int x, int y) => Array.Exists(_rows, row => row.Contains(x, y)) ? "pointer" : null;

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button != TerminalMouseButton.Left || Array.FindIndex(_rows, row => row.Contains(e.UiX, e.UiY)) is not (>= 0 and var at)) return;
        // The group above still wants to become the active one.
        _selected.Value = at;
        if (!e.IsSecondReport() && App is { } app) app.Post(Items[at].Run);
    }
}
