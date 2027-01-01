using System.Runtime.InteropServices;
using Tue.Editing;
using Tue.Files;
using Tue.Lsp;
using Tue.Settings;
using Tue.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Hosting;
using XenoAtom.Terminal.UI.Input;

namespace Tue.App;

readonly record struct DocumentFormatter(Func<Document, bool> CanFormat, Func<EditorView, bool, bool> Format);

sealed partial class Workbench
{
    readonly StatusBar _status = new();
    readonly MenuBar _menuBar = new();
    readonly List<Action> _beforeAttach = [];
    CancellationTokenSource? _tickStop;
    TerminalApp? _app;
    volatile bool _stopped;

    public Workbench(string root, string settingsPath, bool? isMac = null)
    {
        (Root, SettingsPath) = (FileNames.Real(Path.GetFullPath(root)), FileNames.Canonical(settingsPath));
        KeybindingsPath = KeybindingsFile.PathBeside(SettingsPath);
        OpenedFolders = [Root];
        var (settings, error) = SettingsFile.Load(SettingsPath);
        Settings = settings ?? new();
        Commands = new CommandTable(() => Focused, () => Stroke.EncodingOf(_app), Post, isMac ?? OperatingSystem.IsMacOS());
        Editors = new EditorArea(Commands, Focus)
        {
            RequestClose = Close, TabMenu = TabMenu,
            TabBarStyle = () => IsZen ? TabBarStyle.Hidden : Settings.Editor.TabBarStyle, MarksActive = () => Settings.Appearance.HighlightActiveGroupBorder,
        };
        Editors.ActiveChanged += () => { ActiveEditorChanged?.Invoke(); _status.Redraw(); };
        Editors.TabChanged += _status.Redraw;
        Sidebar = new PanelDock(Focus) { TabStyle = () => Settings.Sidebar.TabStyle, Order = () => Settings.Sidebar.PanelOrder, CommonMenu = () => MenuOf("sidebar.movePanelLeft", "sidebar.movePanelRight") };
        BottomPanels = new PanelDock(Focus) { CommonMenu = () => MenuOf(Settings.Panel.Position == PanelPosition.Right ? "panel.dockBottom" : "panel.dockRight", "panel.toggle") };
        _main = new SplitPane(sideBySide: false, SplitPane.Sizing.Second, PanelHeight) { IsFramed = true, First = Editors, Second = BottomPanels };
        _main.Open(false);
        _body = new SplitPane(sideBySide: true, SplitPane.Sizing.First, Settings.Sidebar.Width) { IsFramed = true, First = Sidebar, Second = _main };
        _frame = new Frame(_body) { Look = () => Settings.Appearance };
        _frame.Used += Commands.EndShortcut;
        Commands.Missed += keys => Info($"{keys.Shown} は割り当てられていません");
        _status.Hint = () => Commands.IsShortcutOpen ? "次のキーを待っています (Esc で取り消し)" : "";
        _status.IsHidden = () => IsZen;
        View = new CommandRoot(Commands, new DockLayout(_menuBar, _frame, _status))
        {
            EscapedTwice = () => { if (IsZen) ToggleZen(); },
            TakeFocusChange = TakeFocusChange,
            ClearFocusChange = ClearFocusChange,
            Drawing = () => _pointer?.LookSoon(),
        };
        var (badTheme, badIcons) = (UseTheme(Settings.Theme), Icons.Use(Settings.Appearance));
        if ((error ?? badTheme ?? badIcons) is { } problem) _status.Show(problem, true, Post);
        _laidOutFor = Settings;
        LayOut();
        SettingsChanged += LayOut;
        RegisterCommands();
        RegisterShellCommands();
    }

    public Visual View { get; }
    public CommandTable Commands { get; }
    public EditorArea Editors { get; }
    public PanelDock Sidebar { get; }
    public PanelDock BottomPanels { get; }
    public AppSettings Settings { get; private set; }
    public string SettingsPath { get; }
    public string KeybindingsPath { get; }

    public string Root { get; private set; }
    public string[] OpenedFolders { get; private set; }
    public bool IsStopped => _stopped;
    internal TimeSpan TickInterval { get; init; } = TimeSpan.FromSeconds(2);
    internal Func<Func<Task>, Task>? RunBackground { get; init; }
    internal SharedLspConnector? SharedLsp { get; init; }

    // On Unix the title goes into an escape sequence as it is, and a folder name may hold control characters.
    string Title => "tue:" + string.Concat((Path.GetFileName(Root) is { Length: > 0 } name ? name : Root).Select(c => char.IsControl(c) ? '\uFFFD' : c));

    public event Action? RootChanged;
    public event Action? SettingsChanged;
    public event Action? ActiveEditorChanged;
    public event Action? CaretMoved;
    public event Action<EditorView, string>? Typed;
    public event Action? FilesChanged;
    public event Action? Tick;

    public void Run()
    {
        using var session = Terminal.Open(options: TerminalOptions(Settings.Appearance.ColorDepth));
        using var title = session.Instance.UseTitle(Title);
        // The first one comes when the window of the terminal is closed. Many people end tue that way.
        using var hangup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ => Killed?.Invoke());
        using var termination = PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => Killed?.Invoke());
        // No update callback: passing one keeps the loop waking on a timer even when nothing happens.
        Attach(new TerminalApp(View, session.Instance, Options));
        try { _app!.Run(); }
        finally
        {
            UseCursorStyle(CursorStyle.Default);
            _pointer?.Reset();
        }
    }

    public static TerminalAppOptions Options => new()
    {
        HostKind = TerminalHostKind.Fullscreen,
        // Plain F12 would open the framework's debug overlay.
        ToggleDebugOverlayGesture = new KeyGesture(TerminalKey.F12, TerminalModifiers.Ctrl | TerminalModifiers.Alt | TerminalModifiers.Shift),
    };

    public void Attach(TerminalApp app)
    {
        app.RemoveGlobalCommand(TerminalApp.DefaultQuitCommandId);
        ReloadKeybindings();
        Action keepWide = KeepWideCharactersWhole;
        _pointer = new PointerShapes(app, () => Settings.Appearance.PointerShapes);
        BindingManager.Current.ValueChanged += binding =>
        {
            if (ReferenceEquals(binding.Owner, app) && binding.Accessor.Name == nameof(TerminalApp.FocusedElement)) OnFocusChanged();
            BindingManager.Current.RunAfterTracking(keepWide);
        };
        RootChanged += () => app.Terminal.Title = Title;
        app.Post(Editors.FocusActive);
        lock (_beforeAttach)
        {
            _app = app;
            foreach (var action in _beforeAttach) app.Post(action);
            _beforeAttach.Clear();
        }
        UseCursorStyle(Settings.Editor.CursorStyle);
        SettingsChanged += () => UseCursorStyle(Settings.Editor.CursorStyle);
        if (!_stopped)
        {
            _tickStop = new();
            _ = TickForever(_tickStop.Token);
            _ = WaitForKeyEncoding();
        }
    }

    /// <summary>The terminal tells soon after the start which keys it sends. The slowest ones are left to <see cref="TickForever"/>.</summary>
    async Task WaitForKeyEncoding()
    {
        for (var i = 0; i < 10; i++)
        {
            await Task.Delay(100).ConfigureAwait(false);
            Post(Commands.Refresh);
        }
    }

    async Task TickForever(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TickInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                Deliver(() => { if (!_stopped) { ReloadChangedFiles(byOthers: true); Commands.Refresh(); Tick?.Invoke(); } });
        }
        catch (OperationCanceledException) { }
    }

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

    public async void Start<T>(Func<Task<T>> work, Action<T> then)
    {
        try
        {
            T result = default!;
            async Task Run() => result = await Task.Run(work).ConfigureAwait(false);
            if (RunBackground is not null) await RunBackground(Run).ConfigureAwait(false);
            else await Run().ConfigureAwait(false);
            Deliver(() => then(result));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Post(() => Error(e.Message)); }
    }

    /// <summary>Hands in what happened in the background, but for a few seconds not between the two strokes of a shortcut. If the focus moved then, the second stroke would act on something else.</summary>
    void Deliver(Action action, int patience = 60) => Post(() =>
    {
        if (Commands.IsShortcutOpen && patience > 0) Task.Delay(50).ContinueWith(_ => Deliver(action, patience - 1), TaskScheduler.Default);
        else action();
    });

    public Visual? Focused => _app?.FocusedElement;

    public void Focus(Visual visual)
    {
        for (var above = visual; above is not null; above = above.Parent)
            if (above == Editors) Editors.IsVisible = true;
        _app?.Focus(visual);
        _focusChange = null;
    }

    void FocusMain()
    {
        if (!Editors.IsVisible && IsBottomPanelVisible) Focus(BottomPanels.Current!.FocusTarget);
        else Editors.FocusActive();
    }

    // XenoAtom.Terminal.UI draws again only the rectangle around what changed, and loses the wide characters that its left
    // and right edges cut in two. Only a dialog, a menu, a list, hint or field over the text, or a group that another one hides has any there.
    // The frame is as wide as the window.
    void KeepWideCharactersWhole()
    {
        if (Focused != _lastFocus || Focused is EditorView { Popup: not null } or EditorView { CallHint: not null } || Editors.HidesGroups || Editors.Groups.Any(group => group.Find.View.IsVisible)) _frame.Redraw();
    }

    Visual? _lastFocus;
    Visual? _focused;
    (Visual? From, Visual? To)? _focusChange;

    (Visual? From, Visual? To)? TakeFocusChange()
    {
        var change = _focusChange;
        _focusChange = null;
        return change;
    }

    void ClearFocusChange() => _focusChange = null;

    void OnFocusChanged()
    {
        var previous = _focused;
        _focused = Focused;
        if (!ReferenceEquals(previous, _focused)) _focusChange = (previous, _focused);
        var isInEditors = false;
        for (var visual = _focused; visual is not null; visual = visual.Parent)
        {
            if (visual is EditorGroup group) Editors.Active = group;
            isInEditors |= visual == Editors;
            if (visual == _frame) (_lastFocus, Editors.HadFocus) = (_focused, isInEditors);
        }
        if (_focused != _lastFocus) Commands.EndShortcut();
        _status.Redraw();
    }

    public void Info(string message) => _status.Show(message, false, Post);
    public void Error(string message) => _status.Show(message, true, Post);

    public void AddStatus(StatusItem item, bool left)
    {
        if (left) _status.Left.Add(item); else _status.Right.Insert(0, item);
    }
    public void RedrawStatus() => _status.Redraw();
    public Func<Document, string> DescribeLanguage { get; set; } = document => document.Highlighter.LanguageName;
    public event Action? LanguageClicked;
    public Func<Document, Task<IReadOnlyList<Symbol>>> SymbolsOf { get; set; } = _ => Task.FromException<IReadOnlyList<Symbol>>(new IOException("シンボルを調べられません"));
    public DocumentFormatter? BuiltInFormatter { get; set; }

    void FocusNextArea(int step)
    {
        var areas = new List<(Visual Area, Visual Pane, Action Enter)>();
        if (Sidebar is { IsVisible: true, Current: { } panel }) areas.Add((Sidebar, Sidebar, () => Focus(panel.FocusTarget)));
        if (Editors.IsVisible)
            foreach (var group in Editors.Groups)
                foreach (var pane in group.Current?.Panes ?? [group.FocusTarget]) areas.Add((group, pane, () =>
                {
                    Editors.Active = group;
                    Focus(pane);
                    if (pane is EditorView view) view.Select(view.Selections, onGap: true);
                }));
        if (IsBottomPanelVisible) areas.Add((BottomPanels, BottomPanels, () => Focus(BottomPanels.Current!.FocusTarget)));
        if (areas.Count == 0) return;
        var at = areas.FindIndex(a => a.Pane.HasFocus || a.Pane.HasFocusWithin);
        if (at < 0) at = areas.FindIndex(a => a.Area.HasFocusWithin);
        areas[(at + step + areas.Count) % areas.Count].Enter();
    }
}
