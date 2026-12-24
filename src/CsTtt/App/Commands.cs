using CsTtt.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Commands;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Input;

namespace CsTtt.App;

enum Scope
{
    Global,
    App,
    Editor,
}

sealed class CommandTable
{
    readonly Dictionary<string, Command> _commands = [];
    readonly Dictionary<string, string?> _keys = [];
    readonly List<(string Id, Scope Scope)> _listed = [];
    readonly List<(KeyGesture First, KeyGesture Second, Scope Scope)> _shortcutsOfTwo = [];
    readonly State<KeyGesture?> _firstStroke = new(null);
    readonly Func<Visual?> _focus;
    readonly Action<Action> _post;

    public CommandTable(Func<Visual?> focus, Action<Action> post)
    {
        (_focus, _post) = (focus, post);
        _commands.Add("shortcut.cancel", Build("shortcut.cancel", "", new KeyGesture(TerminalKey.Escape), () => IsShortcutOpen, EndShortcut));
    }

    public IEnumerable<Command> All => _commands.Values;
    public Command this[string id] => _commands[id];
    public IEnumerable<string> Available => from command in _listed where IsIn(command.Scope) select command.Id;

    /// <summary>Whether the first of two strokes was pressed, so the next key may be the second.</summary>
    public bool IsShortcutOpen => _firstStroke.Value is not null;
    public void EndShortcut() => _firstStroke.Value = null;

    public void Add(string id, string title, string? keys, Scope scope, Action run)
    {
        var bindings = keys?.Split('|') ?? [];
        _keys.Add(id, bindings.Length > 0 ? bindings[0] : null);
        _listed.Add((id, scope));
        Bind(id, title, _keys[id], scope, run);
        for (var i = 1; i < bindings.Length; i++) Bind($"{id}#{i}", title, bindings[i], scope, run);
    }

    /// <remarks>
    /// The framework knows shortcuts of two strokes, but forgets the first when the mouse moves, when the window changes
    /// its size and after 1.5 seconds. The second then becomes text. So each stroke is a command of its own here.
    /// </remarks>
    void Bind(string id, string title, string? keys, Scope scope, Action run)
    {
        var strokes = keys?.Split(' ').Select(Parse).ToArray() ?? [];
        if (strokes is not [var first, var second])
        {
            KeyGesture? gesture = strokes is [var only] ? only : null;
            _commands.Add(id, Build(id, title, gesture, () => IsIn(scope) && !IsSecondStroke(gesture), () =>
            {
                EndShortcut();
                if (gesture is { Char: { } c } && !char.IsControl(c)) TextGate.DropTextOf(c);
                TextGate.InOrder(_focus(), run);
            }));
            return;
        }
        _shortcutsOfTwo.Add((first, second, scope));
        _commands.TryAdd($"shortcut {first}", Build($"shortcut {first}", "", first, () => _shortcutsOfTwo.Any(s => s.First == first && IsIn(s.Scope)), () => _firstStroke.Value = first));
        _commands.Add(id, Build(id, title, second, () => _firstStroke.Value == first && IsIn(scope), () =>
        {
            EndShortcut();
            if (second.Char is { } c) TextGate.DropTextOf(c);
            TextGate.InOrder(_focus(), run);
        }));
    }

    bool IsSecondStroke(KeyGesture? gesture) => _shortcutsOfTwo.Any(s => s.First == _firstStroke.Value && s.Second == gesture && IsIn(s.Scope));

    static Command Build(string id, string title, KeyGesture? gesture, Func<bool> isAvailable, Action run) => new()
    {
        Id = id, LabelMarkup = title, Gesture = gesture, ConsumesGestureWhenUnavailable = false, IsVisible = _ => isAvailable(), Execute = _ => run(),
    };

    bool IsIn(Scope scope) => scope switch
    {
        Scope.Editor => _focus() is EditorView,
        Scope.App => _focus() is not ITakesRawKeys,
        _ => true,
    };

    static KeyGesture Parse(string stroke) => stroke switch
    {
        // Terminals send Ctrl+/ as 0x1F (sometimes with Shift on Windows, or without modifiers in VT input) or as '/' with Ctrl.
        "ctrl+/" => new KeyGesture('\x1f', TerminalModifiers.Ctrl),
        "ctrl+shift+/" => new KeyGesture('\x1f', TerminalModifiers.Ctrl | TerminalModifiers.Shift),
        "ctrl+slash" => new KeyGesture('/', TerminalModifiers.Ctrl),
        "ctrl+us" => new KeyGesture('\x1f'),
        "ctrl+@" => new KeyGesture('\0'),
        // The framework cannot parse the Command key.
        "cmd+/" => new KeyGesture('/', TerminalModifiers.Meta),
        _ => KeyGesture.TryParse(stroke, out var gesture) ? gesture : throw new FormatException($"Unknown key: {stroke}"),
    };

    public MenuItem Menu(string title, params string?[] ids)
    {
        var menu = new MenuItem(title);
        foreach (var id in ids) menu.Items.Add(id is null ? MenuItem.Separator() : Entry(id));
        return menu;
    }

    /// <summary>A menu entry. The command runs once the menu has closed, because closing moves the focus back to where it was.</summary>
    public MenuItem Entry(string id)
    {
        var command = _commands[id];
        var item = new MenuItem(command.LabelMarkup, () => _post(() => command.Execute(_focus()!)));
        if (ShortcutOf(id) is { } shortcut) item.Shortcut = shortcut;
        return item;
    }

    public string? ShortcutOf(string id) => _keys.GetValueOrDefault(id) is not { } keys ? null : string.Join(' ', keys.Split(' ').Select(stroke => string.Join('+', stroke.Split('+').Select(part => char.ToUpperInvariant(part[0]) + part[1..]))));
}

static class ContextMenu
{
    /// <summary>Opens a menu at a screen cell. Use this instead of <see cref="ContextMenuService"/>, whose actions run before the menu gives the focus back.</summary>
    public static void Show(Visual target, IEnumerable<MenuItem> items, int x, int y)
        => ContextMenuService.Show(target, items.Select(item => Deferred(item, target.App!)).ToArray(), x, y);

    static MenuItem Deferred(MenuItem item, TerminalApp app)
    {
        if (item.Action.Invoke is { } run) item.Action = new Action(() => app.Post(run));
        foreach (var child in item.Items) Deferred(child, app);
        return item;
    }
}
