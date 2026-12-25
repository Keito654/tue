using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Input;

namespace Tue.App;

/// <summary>Where the keys of a command work. When two commands share a key, the one that is bound to a smaller place gets it.</summary>
enum Scope
{
    /// <summary>Everywhere. Two keys in a row do not work in a terminal though, so shells keep Ctrl+K.</summary>
    Global,
    /// <summary>Everywhere but in a terminal. There the keys work that a shell could not tell from others anyway, such as Ctrl+Shift+F.</summary>
    App,
    // The others are the places themselves. What has the focus tells which one it is.
    Editor,
    Explorer,
    Find,
    Search,
    Terminal,
}

interface IHasScope
{
    Scope Scope { get; }
}

sealed class Command(string id, string title, Scope scope, IReadOnlyList<Shortcut> defaultKeys, Action run, Func<bool>? when)
{
    public string Id => id;
    public string Title => title;
    public Scope Scope => scope;
    public Func<bool>? When => when;
    public IReadOnlyList<Shortcut> DefaultKeys => defaultKeys;
    /// <summary>The keys that the user chose in keybindings.json, or null for the default ones.</summary>
    public IReadOnlyList<Shortcut>? OwnKeys { get; set; }
    public IReadOnlyList<Shortcut> Keys => OwnKeys ?? DefaultKeys;
    public void Run() => run();
}

sealed class CommandTable(Func<Visual?> focus, Func<KeyEncoding> encoding, Action<Action> post, bool isMac)
{
    readonly Dictionary<string, Command> _commands = [];
    readonly State<Stroke?> _first = new(null);
    readonly State<int> _version = new(0);
    KeyEncoding _shownFor;
    (Shortcut Keys, Command Command)[]? _bindings;

    public IEnumerable<Command> All => _commands.Values;
    public Command this[string id] => _commands[id];
    public bool Has(string id) => _commands.ContainsKey(id);
    public IEnumerable<Command> Available => from command in All where IsHere(command.Scope) select command;

    /// <summary>Whether the first of two strokes was pressed, so the next key may be the second.</summary>
    public bool IsShortcutOpen => _first.Value is not null;
    public void EndShortcut() => _first.Value = null;
    /// <summary>Two keys were pressed that have no command here.</summary>
    public event Action<Shortcut>? Missed;

    /// <param name="keys">
    /// Several keys go apart with "|", the most important one first: "ctrl+shift+e|shift+cmd+e|ctrl+k e". "mac:" and "pc:" before
    /// a key keep it to macOS or to the other systems. What begins with Ctrl+K also works with Command instead of Ctrl.
    /// </param>
    /// <param name="when">Leaves the keys to other commands while it is false.</param>
    public void Add(string id, string title, string? keys, Scope scope, Action run, Func<bool>? when = null)
    {
        _commands.Add(id, new Command(id, title, scope, [.. (keys?.Split('|') ?? []).SelectMany(ForThisSystem)], run, when));
        _bindings = null;
    }

    IEnumerable<Shortcut> ForThisSystem(string keys)
    {
        if (keys.StartsWith("pc:", StringComparison.Ordinal)) return isMac ? [] : [Shortcut.Parse(keys[3..])];
        if (keys.StartsWith("mac:", StringComparison.Ordinal)) return isMac ? [Shortcut.Parse(keys[4..])] : [];
        var shortcut = Shortcut.Parse(keys);
        // Also on Linux, where tue may run for a terminal on a Mac.
        return shortcut is { First: { Key: "k", Modifiers: TerminalModifiers.Ctrl } first, Second: { } second } ? [shortcut, new(WithCommand(first), WithCommand(second))] : [shortcut];
    }

    static Stroke WithCommand(Stroke stroke) => stroke.Ctrl ? stroke with { Modifiers = stroke.Modifiers & ~TerminalModifiers.Ctrl | TerminalModifiers.Meta } : stroke;

    /// <summary>Takes the keys from keybindings.json instead of the default ones, and returns what is wrong with them.</summary>
    public IReadOnlyList<string> Load(IReadOnlyDictionary<string, string[]> own)
    {
        var problems = new List<string>();
        foreach (var command in All) command.OwnKeys = null;
        foreach (var (id, keys) in own)
        {
            if (!_commands.TryGetValue(id, out var command)) { problems.Add($"「{id}」というコマンドはありません"); continue; }
            try { command.OwnKeys = [.. keys.Select(Shortcut.Parse)]; }
            catch (FormatException e) { problems.Add($"{id}: {e.Message}"); }
        }
        _bindings = null;
        _version.Value++;
        return problems;
    }

    /// <summary>The commands that have the same key somewhere where this one works too.</summary>
    public IEnumerable<Command> RivalsOf(string id, Shortcut keys)
        => from command in All
           where command.Id != id && Meets(command.Scope, _commands[id].Scope) && command.Keys.Any(other => other.First == keys.First && (other.Second is null || keys.Second is null || other.Second == keys.Second))
           select command;

    static bool Meets(Scope a, Scope b) => a == b || a == Scope.Global || b == Scope.Global || (a == Scope.App && b != Scope.Terminal) || (b == Scope.App && a != Scope.Terminal);

    // Keys of the user come first. Then the smaller place wins, and a command that only sometimes wants its key.
    (Shortcut Keys, Command Command)[] Bindings => _bindings ??=
    [
        .. from command in All
           from keys in command.Keys
           orderby command.OwnKeys is null, command.Scope switch { Scope.Global => 2, Scope.App => 1, _ => 0 }, command.When is null
           select (keys, command),
    ];

    (Shortcut Keys, Command Command)? Find(Stroke? first, Stroke stroke)
    {
        foreach (var (keys, command) in Bindings)
            if ((first is null ? keys.First == stroke : keys.First == first && keys.Second == stroke) && IsTaken(keys, command.Scope) && command.When?.Invoke() != false) return (keys, command);
        return null;
    }

    public bool IsMac => isMac;
    /// <summary>Shells know ESC b and ESC f themselves.</summary>
    public bool TakesOptionArrows => isMac && Here != Scope.Terminal;

    public Stroke? StrokeOf(TerminalKeyEvent key) => Stroke.From(TakesOptionArrows ? Stroke.OptionArrow(key) : key, encoding());

    Scope Here => (focus() as IHasScope)?.Scope ?? Scope.App;
    bool IsHere(Scope scope) => scope == Here || scope == Scope.Global || (scope == Scope.App && Here != Scope.Terminal);

    bool IsTaken(Shortcut keys, Scope scope)
        => Here != Scope.Terminal || scope == Scope.Terminal ? IsHere(scope) : keys.Second is null && (scope == Scope.Global || (scope == Scope.App && !keys.First.IsForPrograms));

    /// <summary>Runs the command of a key, or waits for the second key. Returns false when the key means nothing here.</summary>
    /// <remarks>
    /// The framework has commands with keys of its own, but it takes Alt+Shift+F for Alt+F when it arrives as ESC F.
    /// It also forgets the first of two keys when the mouse moves, when the window changes its size and after 1.5 seconds.
    /// The second one then becomes text.
    /// </remarks>
    public bool Press(TerminalKeyEvent key)
    {
        Refresh();
        if (StrokeOf(key) is not { } stroke) { EndShortcut(); return false; }
        if (_first.Value is { } first)
        {
            if (stroke == new Stroke("escape")) { EndShortcut(); return true; }
            if ((Find(first, stroke) ?? Find(first, stroke.AsSecond(encoding()))) is var (_, second)) { Run(second, key); return true; }
            EndShortcut();
            var typed = key is { Char: >= ' ' and not '\x7f' and var c, Modifiers: TerminalModifiers.None or TerminalModifiers.Shift } ? c : '\0';
            // No key has a name outside ASCII, so this is a text from an input method.
            if (typed > '\x7f') return false;
            Missed?.Invoke(new(first, stroke));
            if (typed != '\0') TextGate.Refuse(focus(), typed);
            return true;
        }
        if (Find(null, stroke) is not var (keys, command)) { EndShortcut(); return false; }
        if (keys.Second is null) Run(command, key);
        else _first.Value = stroke;
        return true;
    }

    void Run(Command command, TerminalKeyEvent key)
    {
        EndShortcut();
        if (key.Char is { } c && !char.IsControl(c)) TextGate.DropTextOf(c);
        TextGate.InOrder(focus(), command.Run);
    }

    /// <summary>Draws the keys in menus again when the terminal turned out to send others. It tells so only some time after the start.</summary>
    public void Refresh()
    {
        if (_shownFor == encoding()) return;
        _shownFor = encoding();
        _version.Value++;
    }

    /// <summary>A menu entry.</summary>
    public MenuItem Entry(string id) => EntryAs(id, _commands[id].Title);

    /// <summary>A menu entry with another name than the command.</summary>
    public MenuItem EntryAs(string id, string label) => new(label, () => post(_commands[id].Run)) { Shortcut = ShortcutOf(id) ?? "" };

    /// <summary>The first key of a command that this terminal sends.</summary>
    public string? ShortcutOf(string id)
    {
        _ = _version.Value;
        var command = _commands[id];
        foreach (var keys in command.Keys) if (keys.IsSentBy(encoding())) return keys.Shown;
        // The user knows better which keys arrive.
        return command.OwnKeys is [var own, ..] ? own.Shown : null;
    }
}

/// <summary>Offers every key to the commands before the control with the focus gets it. Dialogs and menus lie outside, so nothing runs there.</summary>
sealed class CommandRoot : ContentVisual
{
    readonly CommandTable _commands;
    bool _wasEscape;

    /// <summary>Escape was pressed twice, and at the second time there was nothing left to close.</summary>
    public Action? EscapedTwice { get; init; }

    public CommandRoot(CommandTable commands, Visual content)
    {
        (_commands, Content) = (commands, content);
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            var isEscape = e.Key == TerminalKey.Escape && e.Modifiers == TerminalModifiers.None;
            if (isEscape && _wasEscape && !e.Handled) EscapedTwice?.Invoke();
            _wasEscape = isEscape;
            // A field asks before it does anything with a key. The framework has no such step for other controls.
            if (e.OriginalSource is ITakesText) return;
            if (e.Handled) commands.EndShortcut();
            else e.Handled = commands.Press(e.RawEvent);
        }, handledEventsToo: true);
    }

    static CommandTable? Above(Visual? visual)
    {
        while (visual is not (null or CommandRoot)) visual = visual.Parent;
        return (visual as CommandRoot)?._commands;
    }

    public static bool Press(Visual focused, KeyEventArgs e) => e.Handled = Above(focused)?.Press(e.RawEvent) == true;
    public static bool TakesOptionArrows(Visual focused) => Above(focused)?.TakesOptionArrows ?? OperatingSystem.IsMacOS();
    public static bool IsMac(Visual focused) => Above(focused)?.IsMac ?? OperatingSystem.IsMacOS();
}
