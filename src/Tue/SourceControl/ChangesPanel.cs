using System.Diagnostics;
using Tue.App;
using Tue.Git;
using Tue.Settings;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Input;

namespace Tue.SourceControl;

sealed class ChangesPanel : IPanel
{
    const string Conflicts = "競合", Staged = "ステージ済み", Unstaged = "変更";

    readonly Workbench _workbench;
    readonly RepositoryModel _model;
    readonly FileRows _fileRows;
    readonly CommitHistory _history;
    readonly State<string> _branch = new("");
    readonly InputBox _message = new() { HasPrompt = true };
    readonly ChangeList _list;
    readonly ChangeList _commits;
    readonly DockLayout _bottom;
    long _polled;

    public ChangesPanel(Workbench workbench, RepositoryModel model)
    {
        (_workbench, _model) = (workbench, model);
        _fileRows = new FileRows(() => workbench.Settings.Git.FileView == GitFileView.Tree, Render);
        _history = new CommitHistory(workbench, _fileRows, Render);
        _list = new ChangeList(workbench, e => OnKey(_list!, e), () => Menu);
        _commits = new ChangeList(workbench, e => OnKey(_commits!, e), () => Menu);
        _message.Intercept = e =>
        {
            if (e.Key == TerminalKey.Enter) Commit();
            else if (e.Key is TerminalKey.Up or TerminalKey.Escape) workbench.Focus(_list.FocusTarget);
            else if (e.Key == TerminalKey.Down) workbench.Focus(_commits.FocusTarget);
            else return false;
            return true;
        };
        _bottom = new DockLayout(new VStack(_message, new Divider(), new HistoryHeading(() => _branch.Value)), _commits.View, null) { IsVisible = false };
        View = new SplitPane(sideBySide: false, SplitPane.Sizing.Ratio, 0.5) { First = _list.View, Second = _bottom };
        model.Changed += Render;
        workbench.SettingsChanged += Render;
        workbench.Tick += Poll;
    }

    public string Id => "changes";
    public string Title => "変更";
    public Icon? Icon => Icons.PanelChanges;
    public bool HasNews => _model.Ready?.Status is { } status && status.Conflicts.Count + status.Staged.Count + status.Unstaged.Count > 0;
    public Visual View { get; }
    public Visual FocusTarget => _list.FocusTarget;
    bool IsCurrent => _workbench.Sidebar.Current == this;

    public void OnShown()
    {
        Render();
        _model.Refresh();
    }

    void Poll()
    {
        var interval = _workbench.Settings.Git.PollInterval;
        if (!IsCurrent || !_workbench.Sidebar.IsVisible || interval <= 0 || Stopwatch.GetElapsedTime(_polled).TotalSeconds < interval) return;
        _polled = Stopwatch.GetTimestamp();
        _model.Refresh();
    }

    public IEnumerable<MenuItem> Menu
    {
        get
        {
            var commands = _workbench.Commands;
            yield return commands.Entry("changes.refresh");
            if (_model.Ready is null) yield break;
            yield return MenuItem.Separator();
            foreach (var id in (string[])["git.pull", "git.push", "git.sync", "git.fetch"]) yield return commands.Entry(id);
            yield return MenuItem.Separator();
            yield return commands.Entry("git.newBranch");
            yield return MenuItem.Separator();
            yield return Item("すべてステージ", "A", StageAll);
            yield return Item("すべてステージ解除", "U", UnstageAll);
            yield return Item("すべての変更を破棄…", "Shift+D", DiscardAll);
        }
    }

    static MenuItem Item(string text, string keys, Action run) => new(text, run) { Shortcut = keys };

    bool OnKey(ChangeList list, KeyEventArgs e)
    {
        if ((e.Modifiers & (TerminalModifiers.Ctrl | TerminalModifiers.Alt)) != 0) return false;
        var (row, hasFiles) = (list.Selected, list == _list);
        switch (e.Key, e.Char)
        {
            // The message is between the two lists, and only a key at the end of one gets here.
            case (TerminalKey.Down, _) when hasFiles && _bottom.IsVisible:
            case (TerminalKey.Up, _) when !hasFiles: _workbench.Focus(_message); return true;
            case (TerminalKey.Space, _) or (_, ' ' or 's'): row?.Toggle?.Invoke(); return true;
            case (_, 'a') when hasFiles: StageAll(); return true;
            case (_, 'u') when hasFiles: UnstageAll(); return true;
            case (_, 'd') when hasFiles: row?.Discard?.Invoke(); return true;
            case (_, 'D') when hasFiles: DiscardAll(); return true;
            case (_, 'o') when row?.OpenFile is { } open: open(); return true;
            case (_, 'o'): row?.Activate(focus: true); return true;
            case (_, 'r'): _model.Refresh(); return true;
            default: return false;
        }
    }

    void Render()
    {
        if (!IsCurrent) return;
        _bottom.IsVisible = _model.Ready is not null;
        switch (_model.State)
        {
            case RepositoryState.Loading: _list.Show("読み込み中…", []); break;
            case RepositoryState.Failed(var reason): _list.Show(reason, []); break;
            case RepositoryState.NotARepository:
                _list.Show("このフォルダは Git で管理されていません。\n", [new("", "init", "git init で作成", Initialize) { Badge = Icons.Add, Color = Palette.Accent }]);
                break;
            case RepositoryState.Ready(var repository, var status, _):
                List<Row> rows =
                [
                    .. FilesOf(repository, Conflicts, status.Conflicts),
                    .. FilesOf(repository, Staged, status.Staged, (Icons.Remove, UnstageAll)),
                    .. FilesOf(repository, Unstaged, status.Unstaged, (Icons.Discard, DiscardAll), (Icons.Add, StageAll)),
                ];
                _list.Show(rows.Count == 0 ? "変更はありません。" : "", rows);
                _commits.Show("", _history.Rows(repository, status.Head));
                var (name, branch) = (Path.GetFileName(repository.Root), status.Branch ?? status.Head?[..7]);
                (_branch.Value, _message.Placeholder) = ($"{name} · {branch}", $"{name} ({branch}) にコミット");
                break;
        }
    }

    IEnumerable<Row> FilesOf(GitRepository repository, string group, List<Change> changes, params (Icon, Action)[] buttons)
    {
        if (changes.Count == 0) return [];
        void Fold() => _fileRows.Fold(group, "");
        var header = new Row(group, "", $"{group} ({changes.Count})", Fold)
        {
            IsHeader = true, IsUnfolded = _fileRows.IsUnfolded(group, ""), Fold = Fold, Buttons = buttons, Toggle = buttons.Length > 0 ? buttons[^1].Item2 : null,
        };
        return header.IsUnfolded == true ? [header, .. _fileRows.Of(group, "", changes, change => FileRow(repository, group, change), WithActions)] : [header];

        Row WithActions(Row folder, IReadOnlyCollection<Change> files)
        {
            if (group == Conflicts) return folder;
            void Toggle() { if (group == Staged) Unstage(repository, files); else Stage(repository, files); }
            void Discard() => this.Discard(repository, files);
            var toggle = Item(group == Staged ? "フォルダをステージ解除" : "フォルダをステージ", "Space", Toggle);
            return folder with
            {
                Buttons = [(group == Staged ? Icons.Remove : Icons.Add, Toggle)], Toggle = Toggle, Discard = group == Staged ? null : Discard,
                Menu = group == Staged ? [toggle] : [toggle, Item("フォルダの変更を破棄…", "D", Discard)],
            };
        }
    }

    Row FileRow(GitRepository repository, string group, Change change)
    {
        var path = change.Path;
        void OpenFile(bool focus) => _workbench.OpenFile(repository.Absolute(path), preview: true, focus: focus);
        void MoveToFile() => OpenFile(focus: true);
        Action<bool> open = group switch
        {
            Conflicts => focus => Comparisons.OpenConflict(_workbench, repository, path, focus),
            Staged => focus => Comparisons.OpenStaged(_workbench, repository, path, focus),
            _ when change.IsNestedRepository => _ => _workbench.Info($"{path} は別のリポジトリです"),
            _ when change.Kind == ChangeKind.Untracked => OpenFile,
            _ => focus => Comparisons.OpenUnstaged(_workbench, repository, path, focus),
        };
        Action toggle = group switch
        {
            Conflicts => () => StageResolved(repository, change),
            Staged => () => Unstage(repository, [change]),
            _ => () => Stage(repository, [change]),
        };
        Action? discard = group == Unstaged ? () => Discard(repository, [change]) : null;
        List<MenuItem> menu = [Item(change.Kind == ChangeKind.Untracked ? "開く" : "変更を開く", "Enter", () => open(true))];
        if (change.Kind is not (ChangeKind.Deleted or ChangeKind.Untracked)) menu.Add(Item("ファイルを開く", "O", MoveToFile));
        menu.Add(Item(group == Staged ? "ステージ解除" : "ステージ", "Space", toggle));
        if (discard is not null) menu.Add(Item("変更を破棄…", "D", discard));
        return FileRows.Of(group, path, change, open) with
        {
            Buttons = [(group == Staged ? Icons.Remove : Icons.Add, toggle)], Toggle = toggle, Discard = discard, OpenFile = MoveToFile, Menu = menu,
        };
    }

    static string Describe(IReadOnlyCollection<Change> changes) => changes.Count == 1 ? changes.First().Path : $"{changes.Count} 件";

    void Stage(GitRepository repository, IReadOnlyCollection<Change> changes)
    {
        if (changes.Count > 0) _model.Run($"{Describe(changes)} のステージ", () => repository.StageAsync(changes));
    }

    void Unstage(GitRepository repository, IReadOnlyCollection<Change> changes)
    {
        if (changes.Count > 0) _model.Run($"{Describe(changes)} のステージ解除", () => repository.UnstageAsync(changes));
    }

    void StageResolved(GitRepository repository, Change change)
    {
        var file = repository.Absolute(change.Path);
        _workbench.Start(() => Task.FromResult(File.Exists(file) && File.ReadLines(file).Any(line => line.StartsWith("<<<<<<< ", StringComparison.Ordinal))), hasMarkers =>
        {
            if (hasMarkers) _workbench.Choose($"{change.Path} には競合の印 (<<<<<<<) が残っています。解決済みとしてステージしますか？", ("ステージ(S)", () => Stage(repository, [change])));
            else Stage(repository, [change]);
        });
    }

    void StageAll() { if (_model.Ready is var (repository, status, _)) Stage(repository, status.Unstaged); }
    void UnstageAll() { if (_model.Ready is var (repository, status, _)) Unstage(repository, status.Staged); }
    void DiscardAll() { if (_model.Ready is var (repository, status, _)) Discard(repository, status.Unstaged); }

    void Discard(GitRepository repository, IReadOnlyCollection<Change> changes)
    {
        var nested = changes.Where(c => c.IsNestedRepository).ToArray();
        changes = [.. changes.Except(nested)];
        if (nested.Length > 0) _workbench.Info($"{nested[0].Path} は別のリポジトリなので、変更を破棄しません");
        if (changes.Count == 0) return;
        var untracked = changes.Where(c => c.IsOnlyOnDisk).ToArray();
        var question = (changes.Count, untracked.Length) switch
        {
            (1, 1) => $"{Describe(changes)} は未追跡のファイルです。破棄するとファイルが削除され、元に戻せません。",
            (1, 0) => $"{Describe(changes)} の変更を破棄しますか？ 元に戻せません。",
            (_, 0) => $"{changes.Count} 件のファイルの変更を破棄しますか？ 元に戻せません。",
            _ => $"{changes.Count} 件のファイルの変更を破棄しますか？ 元に戻せません。未追跡の {untracked.Length} 件はファイルが削除されます。",
        };
        _workbench.Choose(question, (untracked.Length == changes.Count ? "削除(D)" : "破棄(D)", () => _model.Run($"{Describe(changes)} の変更の破棄", () => repository.DiscardAsync(changes), () =>
        {
            foreach (var path in untracked.Select(c => repository.Absolute(c.Path)).Where(path => _workbench.FindDocument(path) is not null)) _workbench.OnPathDeleted(path);
        })));
    }

    void Commit()
    {
        if (_model.Ready is not var (repository, status, _)) return;
        var message = _message.Value.Trim();
        if (message.Length == 0) { _workbench.Info("コミットメッセージを入力してください"); _workbench.Focus(_message); }
        else if (status.Conflicts.Count > 0) _workbench.Error("競合を解決してからコミットしてください");
        else if (status.Staged.Count > 0 || status.Unstaged.Count == 0 || repository.IsMerging) Run([]);
        else _workbench.Choose($"ステージ済みの変更がありません。{status.Unstaged.Count} 件の変更をすべてステージしてコミットしますか？", ("コミット(M)", () => Run(status.Unstaged)));

        void Run(IReadOnlyCollection<Change> toStage) => _model.Run("コミット", async () =>
        {
            await repository.StageAsync(toStage).ConfigureAwait(false);
            await repository.CommitAsync(message).ConfigureAwait(false);
        }, () =>
        {
            _workbench.Info($"コミットしました: {message}");
            if (_message.Value.Trim() == message) _message.SetText("");
        });
    }

    void Initialize()
    {
        var folder = _workbench.Root;
        _model.Run("git init", async () =>
        {
            var result = await Cli.RunAsync("git", folder, ["init"]).ConfigureAwait(false);
            if (!result.Ok) throw new IOException(result.Message);
        }, () => _workbench.Info("リポジトリを作成しました"));
    }
}
