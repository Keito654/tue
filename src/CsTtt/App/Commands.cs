using CsTtt.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Commands;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Input;

namespace CsTtt.App;

enum Scope
{
    /// <summary>Works wherever the focus is, the integrated terminal included.</summary>
    Global,
    /// <summary>Works everywhere except in the integrated terminal, where the key goes to the shell.</summary>
    App,
    /// <summary>Works only while an editor has the focus. Elsewhere the key goes to the focused control.</summary>
    Editor,
}

/// <summary>Every action a key or menu can run, by id. Ids and default keys follow ttt.</summary>
sealed class CommandTable
{
    readonly Dictionary<string, Command> _commands = [];
    readonly Dictionary<string, string?> _keys = [];
    readonly Func<Visual?> _focus;
    readonly Action<Action> _post;

    public CommandTable(Func<Visual?> focus, Action<Action> post) => (_focus, _post) = (focus, post);

    public IEnumerable<Command> All => _commands.Values;
    public Command this[string id] => _commands[id];

    /// <param name="keys">One stroke such as "ctrl+s", or two separated by a space such as "ctrl+k e". Several bindings are separated by "|".</param>
    public void Add(string id, string title, string? keys, Scope scope, Action run)
    {
        var bindings = keys?.Split('|') ?? [];
        _keys.Add(id, bindings.Length > 0 ? bindings[0] : null);
        _commands.Add(id, Build(id, title, _keys[id], scope, run));
        for (var i = 1; i < bindings.Length; i++) _commands.Add($"{id}#{i}", Build($"{id}#{i}", title, bindings[i], scope, run));
    }

    Command Build(string id, string title, string? keys, Scope scope, Action run)
    {
        var strokes = keys?.Split(' ').Select(Parse).ToArray() ?? [];
        return new Command
        {
            Id = id,
            LabelMarkup = title,
            Gesture = strokes.Length == 1 ? strokes[0] : null,
            Sequence = strokes.Length > 1 ? new KeySequence(strokes) : null,
            ConsumesGestureWhenUnavailable = false,
            // Not CanExecute: for keys of two strokes the framework looks only at IsVisible, and would take Ctrl+K away from the shell.
            IsVisible = scope switch
            {
                Scope.Editor => _ => _focus() is EditorView,
                Scope.App => _ => _focus() is not ITakesRawKeys,
                _ => null,
            },
            Execute = _ =>
            {
                if (strokes is [_, .., { Char: { } c }] && !char.IsControl(c)) TextGate.DropTextOf(c);
                TextGate.InOrder(_focus(), run);
            },
        };
    }

    static KeyGesture Parse(string stroke)
    {
        // Terminals send Ctrl+/ as the control character 0x1F.
        if (stroke == "ctrl+/") return new KeyGesture('\x1f', TerminalModifiers.Ctrl);
        return KeyGesture.TryParse(stroke, out var gesture) ? gesture : throw new FormatException($"Unknown key: {stroke}");
    }

    /// <summary>A menu of command ids. Null adds a separator.</summary>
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

    /// <summary>The keys of a command as people read them, such as "Ctrl+K E".</summary>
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
