using Tue.Editing;
using Tue.Files;
using Tue.Settings;
using Tue.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Hosting;
using XenoAtom.Terminal.UI.Input;

namespace Tue.App;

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

    /// <param name="isMac">Which default keys to use. Null means those of this system.</param>
    public Workbench(string root, string settingsPath, bool? isMac = null)
    {
        (Root, SettingsPath) = (FileNames.Real(Path.GetFullPath(root)), FileNames.Canonical(settingsPath));
        KeybindingsPath = KeybindingsFile.PathBeside(SettingsPath);
        (Settings, var error) = SettingsFile.Load(SettingsPath);
        if (error is not null) _status.Show(error, true, Post);
        Commands = new CommandTable(() => Focused, () => Stroke.EncodingOf(_app), Post, isMac ?? OperatingSystem.IsMacOS());
        Editors = new EditorArea(Focus) { RequestClose = Close, TabMenu = TabMenu, ShortcutOf = Commands.ShortcutOf };
        Editors.ActiveChanged += () => { ActiveEditorChanged?.Invoke(); _status.Redraw(); };
        Editors.TabChanged += _status.Redraw;
        Sidebar = new Sidebar(Focus);
        _main = new SplitPane(sideBySide: false, SplitPane.Sizing.Second, 12) { First = Editors };
        _body = new SplitPane(sideBySide: true, SplitPane.Sizing.First, 32) { First = Sidebar, Second = _main };
        _body.Used += Commands.EndShortcut;
        _status.Hint = () => Commands.IsShortcutOpen ? "次のキーを待っています (Esc で取り消し)" : "";
        View = new CommandRoot(Commands, new DockLayout(_menuBar, _body, _status));
        RegisterCommands();
    }

    public Visual View { get; }
    public CommandTable Commands { get; }
    public EditorArea Editors { get; }
    public Sidebar Sidebar { get; }
    public AppSettings Settings { get; private set; }
    public string SettingsPath { get; }
    public string KeybindingsPath { get; }

    public string Root { get; private set; }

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
        using var session = Terminal.Open(options: TerminalOptions);
        using var title = session.Instance.UseTitle(Title);
        // No update callback: passing one keeps the loop waking on a timer even when nothing happens.
        Attach(new TerminalApp(View, session.Instance, Options));
        _app!.Run();
    }

    public static TerminalOptions TerminalOptions => new()
    {
        WindowsVtInputDecoder = TerminalWindowsVtInputDecoderMode.Enabled,
    };

    public static TerminalAppOptions Options => new()
    {
        HostKind = TerminalHostKind.Fullscreen,
        // Plain F12 would open the framework's debug overlay.
        ToggleDebugOverlayGesture = new KeyGesture(TerminalKey.F12, TerminalModifiers.Ctrl | TerminalModifiers.Alt | TerminalModifiers.Shift),
    };

    public void Attach(TerminalApp app)
    {
        View.Style(Palette.Theme);
        app.RemoveGlobalCommand(TerminalApp.DefaultQuitCommandId);
        ReloadKeybindings();
        foreach (var (title, _, ids) in _menus) _menuBar.Items.Add(Commands.Menu(title, [.. ids]));
        Action keepWide = KeepWideCharactersWhole;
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
        _ = TickForever();
        _ = WaitForKeyEncoding();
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

    async Task TickForever()
    {
        using var timer = new PeriodicTimer(TickInterval);
        while (await timer.WaitForNextTickAsync().ConfigureAwait(false)) Deliver(() => { ReloadChangedFiles(byOthers: true); Commands.Refresh(); Tick?.Invoke(); });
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
            var result = await Task.Run(work).ConfigureAwait(false);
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
    }

    void FocusMain()
    {
        if (!Editors.IsVisible && IsBottomPanelVisible) Focus(_bottom!.FocusTarget);
        else Editors.FocusActive();
    }

    // XenoAtom.Terminal.UI draws again only the rectangle around what changed, and loses the wide characters that its left
    // and right edges cut in two. Only a dialog, a menu or a list over the text has any there. The body is as wide as the window.
    void KeepWideCharactersWhole()
    {
        if (Focused != _lastFocus || Focused is EditorView { Popup: not null }) _body.Redraw();
    }

    Visual? _lastFocus;

    void OnFocusChanged()
    {
        for (var visual = Focused; visual is not null; visual = visual.Parent)
        {
            if (visual is EditorGroup group) Editors.Active = group;
            if (visual == _body) _lastFocus = Focused;
        }
        if (Focused != _lastFocus) Commands.EndShortcut();
        // A click on the menu bar gives it the focus, also after the menu closed. Typing must go on where the user was.
        if (Focused == _menuBar) Post(() =>
        {
            if (Focused != _menuBar) return;
            if (_lastFocus is { App: not null } last) Focus(last);
            else Editors.FocusActive();
        });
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
        dialog = Show("確認", new VStack(Paragraphs(message), new HStack(buttons).Spacing(1)).Spacing(1));
        Focus(buttons[0]);
    }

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

    public void Report(string title, string text)
    {
        const int maxLines = 15;
        Dialog dialog = null!;
        var close = new Button("閉じる").Click((_, _) => dialog.Close());
        dialog = Show(title, new VStack(Paragraphs(text, maxLines), close).Spacing(1));
        Focus(close);
    }

    /// <remarks>A TextBlock draws a line break as a space.</remarks>
    static VStack Paragraphs(string text, int maxLines = int.MaxValue)
        => new([.. text.ReplaceLineEndings("\n").Split('\n').TakeLast(maxLines).Select(line => new TextBlock(line.Length == 0 ? " " : CellText.Fit(line, 200)) { Wrap = true, MaxWidth = 70 })]);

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

    IPanel? _bottom;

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
        if (!visible && hadFocus) FocusMain();
    }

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
                    if (pane is EditorView view) view.Select(view.Selection, onGap: true);
                }));
        if (IsBottomPanelVisible) areas.Add((_bottom!.View, _bottom.View, () => Focus(_bottom.FocusTarget)));
        if (areas.Count == 0) return;
        var at = areas.FindIndex(a => a.Pane.HasFocus || a.Pane.HasFocusWithin);
        if (at < 0) at = areas.FindIndex(a => a.Area.HasFocusWithin);
        areas[(at + step + areas.Count) % areas.Count].Enter();
    }
}
