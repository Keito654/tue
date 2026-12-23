using System.Runtime.CompilerServices;
using CsTtt.Editing;
using CsTtt.Settings;
using CsTtt.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Hosting;
using XenoAtom.Terminal.UI.Input;

namespace CsTtt.App;

/// <summary>Marks a control that sends keys to a program, so only <see cref="Scope.Global"/> commands work there.</summary>
interface ITakesRawKeys;

/// <summary>The whole window, and the services that features use: opening files, dialogs, messages, focus and events.</summary>
/// <remarks>Everything here runs on the UI thread. Background work comes back through <see cref="Post"/>.</remarks>
sealed partial class Workbench
{
    static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(2);

    readonly SplitPane _body;
    readonly SplitPane _main;
    readonly StatusBar _status = new();
    readonly MenuBar _menuBar = new();
    readonly List<(string Title, string Mnemonic, List<string?> Ids)> _menus = [];
    readonly List<Action> _beforeAttach = [];
    TerminalApp? _app;

    public Workbench(string root, string settingsPath)
    {
        (Root, SettingsPath) = (Path.GetFullPath(root), Path.GetFullPath(settingsPath));
        (Settings, var error) = SettingsFile.Load(SettingsPath);
        if (error is not null) _status.Show(error, true, Post);
        Commands = new CommandTable(() => Focused, Post);
        Editors = new EditorArea(Focus) { RequestClose = Close, TabMenu = TabMenu };
        Editors.ActiveChanged += () => { ActiveEditorChanged?.Invoke(); _status.Redraw(); };
        Editors.TabChanged += _status.Redraw;
        Sidebar = new Sidebar(Focus);
        _main = new SplitPane(sideBySide: false, SplitPane.Sizing.Second, 12) { First = Editors };
        _body = new SplitPane(sideBySide: true, SplitPane.Sizing.First, 32) { First = Sidebar, Second = _main };
        View = new DockLayout(_menuBar, _body, _status);
        RegisterCommands();
    }

    public Visual View { get; }
    public CommandTable Commands { get; }
    public EditorArea Editors { get; }
    public Sidebar Sidebar { get; }
    public AppSettings Settings { get; private set; }
    public string SettingsPath { get; }

    /// <summary>The open folder. Explorer, search, git and new terminals work here.</summary>
    public string Root { get; private set; }

    public event Action? RootChanged;
    public event Action? SettingsChanged;
    /// <summary>The active tab, group or editor changed.</summary>
    public event Action? ActiveEditorChanged;
    /// <summary>The caret of the active editor moved.</summary>
    public event Action? CaretMoved;
    /// <summary>Files under the root changed: saved here, or changed by git, a rename or a replace.</summary>
    public event Action? FilesChanged;
    /// <summary>Fires every two seconds, for cheap checks such as "did the file change on disk".</summary>
    public event Action? Tick;

    // ---- Running ----

    public void Run()
    {
        // No update callback: passing one keeps the loop waking on a timer even when nothing happens.
        Attach(new TerminalApp(View, Terminal.Instance, Options));
        _app!.Run();
    }

    public static TerminalAppOptions Options => new()
    {
        HostKind = TerminalHostKind.Fullscreen,
        // Plain F12 would open the framework's debug overlay.
        ToggleDebugOverlayGesture = new KeyGesture(TerminalKey.F12, TerminalModifiers.Ctrl | TerminalModifiers.Alt | TerminalModifiers.Shift),
    };

    /// <summary>Connects to the app that shows <see cref="View"/>. Tests call this with their own app.</summary>
    public void Attach(TerminalApp app)
    {
        View.Style(Palette.Theme);
        app.RemoveGlobalCommand(TerminalApp.DefaultQuitCommandId);
        foreach (var command in Commands.All) if (command.Gesture is not null || command.Sequence is not null) app.AddGlobalCommand(command);
        foreach (var (title, _, ids) in _menus) _menuBar.Items.Add(Commands.Menu(title, [.. ids]));
        BindingManager.Current.ValueChanged += binding =>
        {
            if (ReferenceEquals(binding.Owner, app) && binding.Accessor.Name == nameof(TerminalApp.FocusedElement)) OnFocusChanged();
        };
        app.Post(Editors.FocusActive);
        lock (_beforeAttach)
        {
            _app = app;
            foreach (var action in _beforeAttach) app.Post(action);
            _beforeAttach.Clear();
        }
        _ = TickForever();
    }

    async Task TickForever()
    {
        using var timer = new PeriodicTimer(TickInterval);
        while (await timer.WaitForNextTickAsync().ConfigureAwait(false)) Deliver(() => { ReloadChangedFiles(); Tick?.Invoke(); });
    }

    /// <summary>Runs an action on the UI thread. Safe to call from any thread.</summary>
    public void Post(Action action)
    {
        void Guarded()
        {
            try { action(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Error(e.Message); }
        }
        lock (_beforeAttach)
        {
            if (_app is null) _beforeAttach.Add(Guarded);
            else _app.Post(Guarded);
        }
    }

    /// <summary>Runs work in the background and hands the result to <paramref name="then"/> on the UI thread. Failures show as messages.</summary>
    public async void Start<T>(Func<Task<T>> work, Action<T> then)
    {
        try
        {
            var result = await Task.Run(work).ConfigureAwait(false);
            Deliver(() => then(result));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Post(() => Error(e.Message)); }
    }

    /// <summary>Hands in what happened in the background, but not between the two strokes of a shortcut. If the focus moved then, the second stroke would become text.</summary>
    void Deliver(Action action) => Post(() =>
    {
        if (_app is { } app && StrokesOfOpenShortcut(app) > 0) Task.Delay(50).ContinueWith(_ => Deliver(action), TaskScheduler.Default);
        else action();
    });

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_PendingCommandSequenceCount")]
    static extern int StrokesOfOpenShortcut(TerminalApp app);

    public Visual? Focused => _app?.FocusedElement;
    public void Focus(Visual visual) => _app?.Focus(visual);

    Visual? _lastFocus;

    void OnFocusChanged()
    {
        for (var visual = Focused; visual is not null; visual = visual.Parent)
        {
            if (visual is EditorGroup group) Editors.Active = group;
            if (visual == _body) _lastFocus = Focused;
        }
        // A click on the menu bar gives it the focus, also after the menu closed. Typing must go on where the user was.
        if (Focused == _menuBar) Post(() =>
        {
            if (Focused != _menuBar) return;
            if (_lastFocus is { App: not null } last) Focus(last);
            else Editors.FocusActive();
        });
        _status.Redraw();
    }

    // ---- Messages and dialogs ----

    public void Info(string message) => _status.Show(message, false, Post);
    public void Error(string message) => _status.Show(message, true, Post);

    /// <summary>Adds a status bar entry. Call <see cref="RedrawStatus"/> when its text changes.</summary>
    public void AddStatus(StatusItem item, bool left)
    {
        if (left) _status.Left.Add(item); else _status.Right.Insert(0, item);
    }
    public void RedrawStatus() => _status.Redraw();

    /// <summary>Asks the user to pick one action. Escape cancels. The first choice has the focus.</summary>
    public void Choose(string message, params (string Label, Action Run)[] choices)
    {
        Dialog dialog = null!;
        var buttons = choices.Append(("キャンセル", () => { })).Select(choice => new Button(choice.Item1).Click((_, _) =>
        {
            dialog.Close();
            choice.Item2();
        })).ToArray();
        for (var i = 0; i < buttons.Length; i++)
        {
            var (at, count) = (i, buttons.Length);
            buttons[i].KeyDown((_, e) =>
            {
                if (e.Key is not (TerminalKey.Left or TerminalKey.Right)) return;
                Focus(buttons[(at + (e.Key == TerminalKey.Left ? count - 1 : 1)) % count]);
                e.Handled = true;
            });
        }
        dialog = Show("確認", new VStack(new TextBlock(message) { Wrap = true, MaxWidth = 70 }, new HStack(buttons).Spacing(1)).Spacing(1));
        Focus(buttons[0]);
    }

    /// <summary>Asks for one line of text. Escape cancels, an empty answer is ignored.</summary>
    public void Prompt(string title, string initial, Action<string> then)
    {
        Dialog dialog = null!;
        var input = new InputBox(text: initial) { MinWidth = 50 };
        input.Intercept = e =>
        {
            if (e.Key != TerminalKey.Enter) return false;
            dialog.Close();
            if (input.Value.Trim() is { Length: > 0 } answer) then(answer);
            return true;
        };
        dialog = Show(title, input);
        Focus(input);
        input.SelectAll();
    }

    /// <summary>Shows a text that is too long for the status bar, such as the output of a failed command.</summary>
    public void Report(string title, string text)
    {
        const int maxLines = 15;
        Dialog dialog = null!;
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var shown = string.Join('\n', lines.TakeLast(maxLines).Select(line => CellText.Fit(line, 200)));
        var close = new Button("閉じる").Click((_, _) => dialog.Close());
        dialog = Show(title, new VStack(new TextBlock(shown) { Wrap = true, MaxWidth = 70 }, close).Spacing(1));
        Focus(close);
    }

    /// <summary>Opens a dialog that Escape closes. Prefer <see cref="Choose"/> or <see cref="Prompt"/> when they are enough.</summary>
    public Dialog Show(string title, Visual content)
    {
        var dialog = new Dialog(title, content) { IsModal = true };
        dialog.KeyDown((_, e) =>
        {
            if (e.Key != TerminalKey.Escape) return;
            e.Handled = true;
            dialog.Close();
        });
        dialog.Show();
        return dialog;
    }

    // ---- Layout ----

    IPanel? _bottom;

    /// <summary>The panel below the editors. The terminal feature sets it.</summary>
    public IPanel? BottomPanel
    {
        get => _bottom;
        set
        {
            _bottom = value;
            if (value is not null) value.View.IsVisible = false;
            _main.Second = value?.View;
        }
    }

    public bool IsBottomPanelVisible => _bottom?.View.IsVisible == true;

    public void ShowBottomPanel(bool visible)
    {
        if (_bottom is null) return;
        var hadFocus = _bottom.View.HasFocusWithin;
        if (!visible) Editors.IsVisible = true;
        _bottom.View.IsVisible = visible;
        if (visible) { _bottom.OnShown(); Focus(_bottom.FocusTarget); }
        else if (hadFocus) Editors.FocusActive();
    }

    /// <summary>Gives the bottom panel the room of the editors, or gives it back.</summary>
    public void MaximizeBottomPanel()
    {
        if (!IsBottomPanelVisible) ShowBottomPanel(true);
        Editors.IsVisible = !Editors.IsVisible;
        Focus(_bottom!.FocusTarget);
    }

    public void ShowSidebar(bool visible)
    {
        var hadFocus = Sidebar.HasFocusWithin;
        Sidebar.IsVisible = visible;
        if (!visible && hadFocus) Editors.FocusActive();
    }

    /// <summary>Opens a sidebar panel and moves the focus there.</summary>
    public void ShowPanel(IPanel panel)
    {
        Sidebar.IsVisible = true;
        Sidebar.Show(panel);
        Focus(panel.FocusTarget);
    }

    void FocusNextArea(int step)
    {
        var areas = new List<(Visual Area, Visual Pane, Action Enter)>();
        if (Sidebar is { IsVisible: true, Current: { } panel }) areas.Add((Sidebar, Sidebar, () => Focus(panel.FocusTarget)));
        if (Editors.IsVisible)
            foreach (var group in Editors.Groups)
                foreach (var pane in group.Current?.Panes ?? [Editors]) areas.Add((group, pane, () =>
                {
                    Editors.Active = group;
                    Focus(pane);
                    // The caret may be outside of the view after scrolling along with another pane.
                    if (pane is EditorView view) view.Select(view.Selection, onGap: true);
                }));
        if (IsBottomPanelVisible) areas.Add((_bottom!.View, _bottom.View, () => Focus(_bottom.FocusTarget)));
        if (areas.Count == 0) return;
        var at = areas.FindIndex(a => a.Pane.HasFocus || a.Pane.HasFocusWithin);
        // The focus may be beside the panes, such as in the find bar.
        if (at < 0) at = areas.FindIndex(a => a.Area.HasFocusWithin);
        areas[(at + step + areas.Count) % areas.Count].Enter();
    }
}
