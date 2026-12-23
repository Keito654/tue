using System.Diagnostics;
using CsTtt.App;
using CsTtt.Git;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Input;

namespace CsTtt.SourceControl;

/// <summary>The sidebar panel "変更": commit message, conflicts, staged and unstaged files, and the commit history.</summary>
sealed class ChangesPanel : IPanel
{
    const string Conflicts = "競合", Staged = "ステージ済み", Unstaged = "変更", History = "コミットの履歴";

    readonly Workbench _workbench;
    readonly RepositoryModel _model;
    readonly CommitHistory _history;
    readonly InputBox _message = new("コミットメッセージ");
    readonly DockRow _commitRow;
    readonly RowList _list;
    readonly HashSet<string> _collapsed = [];
    long _polled;

    public ChangesPanel(Workbench workbench, RepositoryModel model)
    {
        (_workbench, _model) = (workbench, model);
        _history = new CommitHistory(workbench, Render);
        _list = new RowList { Key = OnKey, LeaveUp = () => { if (_commitRow!.IsVisible) workbench.Focus(_message); }, Menu = () => Menu };
        _commitRow = new DockRow(_message, new Chip("コミット", Commit)) { IsVisible = false };
        _message.Intercept = e =>
        {
            if (e.Key == TerminalKey.Enter) Commit();
            else if (e.Key is TerminalKey.Down or TerminalKey.Escape) workbench.Focus(_list);
            else return false;
            return true;
        };
        View = new DockLayout(_commitRow, _list, null);
        model.Changed += Render;
        workbench.Tick += Poll;
    }

    public string Title => "変更";
    public Visual View { get; }
    public Visual FocusTarget => _list;
    /// <summary>The panel stays current while the sidebar is hidden, and must be up to date when it comes back.</summary>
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

    // A menu gives the focus back after its action ran, which would take it from a dialog that the action opened.
    MenuItem Item(string text, string keys, Action run) => new(text, () => _workbench.Post(run)) { Shortcut = keys };

    bool OnKey(KeyEventArgs e)
    {
        if ((e.Modifiers & (TerminalModifiers.Ctrl | TerminalModifiers.Alt)) != 0) return false;
        var row = _list.Selected;
        switch (e.Key, e.Char)
        {
            case (TerminalKey.Space, _) or (_, ' ' or 's'): row?.Toggle?.Invoke(); return true;
            case (_, 'a'): StageAll(); return true;
            case (_, 'u'): UnstageAll(); return true;
            case (_, 'd'): row?.Discard?.Invoke(); return true;
            case (_, 'D'): DiscardAll(); return true;
            case (_, 'o'): (row?.OpenFile ?? row?.Open)?.Invoke(); return true;
            case (_, 'r'): _model.Refresh(); return true;
            default: return false;
        }
    }

    // ---- Rows ----

    void Render()
    {
        if (!IsCurrent) return;
        _commitRow.IsVisible = _model.Ready is not null;
        switch (_model.State)
        {
            case RepositoryState.Loading: _list.Show("読み込み中…", []); break;
            case RepositoryState.Failed(var reason): _list.Show(reason, []); break;
            case RepositoryState.NotARepository:
                _list.Show("このフォルダは Git で管理されていません。\n", [new Row("", "init", "リポジトリを作成 (git init)", Initialize) { Badge = "+", Color = Palette.Accent }]);
                break;
            case RepositoryState.Ready(var repository, var status, _):
                List<Row> rows =
                [
                    .. FileRows(repository, Conflicts, status.Conflicts),
                    .. FileRows(repository, Staged, status.Staged, ("-", UnstageAll)),
                    .. FileRows(repository, Unstaged, status.Unstaged, ("✕", DiscardAll), ("+", StageAll)),
                ];
                var notice = rows.Count == 0 ? "変更はありません。" : "";
                rows.Add(Header(History, ""));
                if (!_collapsed.Contains(History)) rows.AddRange(_history.Rows(History, repository, status.Head));
                _list.Show(notice, rows);
                break;
        }
    }

    Row Header(string group, string count, params (string, Action)[] buttons)
    {
        var isOpen = !_collapsed.Contains(group);
        return new Row(group, "", group, () => { if (!_collapsed.Remove(group)) _collapsed.Add(group); Render(); })
        {
            Badge = isOpen ? "⌄" : "›", IsHeader = true, Detail = count, Buttons = buttons, Toggle = buttons.Length > 0 ? buttons[^1].Item2 : null,
        };
    }

    IEnumerable<Row> FileRows(GitRepository repository, string group, List<Change> changes, params (string, Action)[] buttons)
    {
        if (changes.Count == 0) yield break;
        yield return Header(group, changes.Count.ToString(), buttons);
        if (_collapsed.Contains(group)) yield break;
        foreach (var change in changes) yield return FileRow(repository, group, change);
    }

    Row FileRow(GitRepository repository, string group, Change change)
    {
        var path = change.Path;
        void OpenFile() => _workbench.OpenFile(repository.Absolute(path), preview: true);
        Action open = group switch
        {
            Conflicts => () => Comparisons.OpenConflict(_workbench, repository, path),
            Staged => () => Comparisons.OpenStaged(_workbench, repository, path),
            _ when change.IsNestedRepository => () => _workbench.Info($"{path} は別のリポジトリです"),
            _ when change.Kind == ChangeKind.Untracked => OpenFile,
            _ => () => Comparisons.OpenUnstaged(_workbench, repository, path),
        };
        Action toggle = group switch
        {
            Conflicts => () => StageResolved(repository, change),
            Staged => () => Unstage(repository, [change]),
            _ => () => Stage(repository, [change]),
        };
        Action? discard = group == Unstaged ? () => Discard(repository, [change]) : null;
        List<MenuItem> menu = [Item(change.Kind == ChangeKind.Untracked ? "開く" : "変更を開く", "Enter", open)];
        if (change.Kind is not (ChangeKind.Deleted or ChangeKind.Untracked)) menu.Add(Item("ファイルを開く", "O", OpenFile));
        menu.Add(Item(group == Staged ? "ステージ解除" : "ステージ", "Space", toggle));
        if (discard is not null) menu.Add(Item("変更を破棄…", "D", discard));
        return ChangeRow(group, path, change, open) with
        {
            Buttons = [(group == Staged ? "-" : "+", toggle)], Toggle = toggle, Discard = discard, OpenFile = OpenFile, Menu = menu,
        };
    }

    /// <summary>A file with its state. The name comes first, because the folder may be cut off.</summary>
    public static Row ChangeRow(string group, string key, Change change, Action open)
    {
        var name = change.Path.TrimEnd('/');
        var slash = name.LastIndexOf('/');
        var folder = slash < 0 ? "" : name[..slash];
        var (letter, color) = change.Kind switch
        {
            ChangeKind.Added => ("A", Palette.Success),
            ChangeKind.Untracked => ("U", Palette.Success),
            ChangeKind.Deleted => ("D", Palette.Danger),
            ChangeKind.Renamed => ("R", Palette.Accent),
            ChangeKind.Copied => ("C", Palette.Accent),
            ChangeKind.TypeChanged => ("T", Palette.Warning),
            ChangeKind.Conflicted => ("!", Palette.Conflict),
            _ => ("M", Palette.Warning),
        };
        return new Row(group, key, change.Path[(slash + 1)..], open)
        {
            Indent = 2, Badge = letter, Color = color, Detail = change.OldPath is { } old ? $"← {old} {folder}" : folder,
        };
    }

    // ---- Actions ----

    static string Describe(IReadOnlyCollection<Change> changes) => changes.Count == 1 ? changes.First().Path : $"{changes.Count} 件";

    void Stage(GitRepository repository, IReadOnlyCollection<Change> changes)
    {
        if (changes.Count > 0) _model.Run($"{Describe(changes)} のステージ", () => repository.StageAsync(changes));
    }

    void Unstage(GitRepository repository, IReadOnlyCollection<Change> changes)
    {
        if (changes.Count > 0) _model.Run($"{Describe(changes)} のステージ解除", () => repository.UnstageAsync(changes));
    }

    /// <summary>Staging tells git that a conflict is solved, so markers left in the file are worth a question.</summary>
    void StageResolved(GitRepository repository, Change change)
    {
        var file = repository.Absolute(change.Path);
        _workbench.Start(() => Task.FromResult(File.Exists(file) && File.ReadLines(file).Any(line => line.StartsWith("<<<<<<< ", StringComparison.Ordinal))), hasMarkers =>
        {
            if (hasMarkers) _workbench.Choose($"{change.Path} には競合の印 (<<<<<<<) が残っています。解決済みとしてステージしますか？", ("ステージ", () => Stage(repository, [change])));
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
        if (nested.Length > 0) _workbench.Info($"{nested[0].Path} は別のリポジトリなので削除しません");
        if (changes.Count == 0) return;
        var untracked = changes.Where(c => c.IsOnlyOnDisk).ToArray();
        var question = (changes.Count, untracked.Length) switch
        {
            (1, 1) => $"{Describe(changes)} は未追跡のファイルです。破棄するとファイルが削除され、元に戻せません。",
            (1, 0) => $"{Describe(changes)} の変更を破棄しますか？ 元に戻せません。",
            (_, 0) => $"{changes.Count} 件のファイルの変更を破棄しますか？ 元に戻せません。",
            _ => $"{changes.Count} 件のファイルの変更を破棄しますか？ 元に戻せません。未追跡の {untracked.Length} 件はファイルが削除されます。",
        };
        _workbench.Choose(question, (untracked.Length == changes.Count ? "削除" : "破棄", () => _model.Run($"{Describe(changes)} の変更の破棄", () => repository.DiscardAsync(changes), () =>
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
        else if (status.Staged.Count > 0 || status.Unstaged.Count == 0) Run([]);
        else _workbench.Choose($"ステージ済みの変更がありません。{status.Unstaged.Count} 件の変更をすべてステージしてコミットしますか？", ("コミット", () => Run(status.Unstaged)));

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
