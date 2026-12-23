using CsTtt.App;
using CsTtt.Git;

namespace CsTtt.SourceControl;

/// <summary>The commits at the end of the changes panel. A commit opens to its files, and a file opens its patch.</summary>
sealed class CommitHistory(Workbench workbench, Action changed)
{
    const int PageSize = 10;

    readonly HashSet<string> _open = [];
    /// <summary>Files of the commits that were opened. A commit never changes, so they stay valid.</summary>
    readonly Dictionary<string, List<Change>> _files = [];
    int _wanted = PageSize;
    (GitRepository Repository, string Head, int Count) _requested;
    List<Commit> _commits = [];

    /// <summary>The rows to show now. Anything missing is read in the background, and <c>changed</c> runs when it has arrived.</summary>
    public IEnumerable<Row> Rows(string group, GitRepository repository, string? head)
    {
        if (head is null) return [Text("empty", "まだコミットがありません")];
        Load((repository, head, _wanted));
        var rows = new List<Row>();
        foreach (var commit in _commits)
        {
            var isOpen = _open.Contains(commit.Id);
            void ShowAll() => ShowPatch(repository, commit, null);
            rows.Add(new Row(group, commit.Id, commit.Subject.Length > 0 ? commit.Subject : "(メッセージなし)", () => Toggle(repository, commit)) { Indent = 2, Badge = isOpen ? "⌄" : "›", OpenFile = ShowAll });
            if (!isOpen) continue;
            rows.Add(new Row(group, commit.Id + ":all", commit.ShortId, ShowAll) { Indent = 4, Color = Palette.Accent, Detail = $"{commit.Author}, {RelativeTime.Describe(commit.Time, DateTimeOffset.Now)}" });
            if (!_files.TryGetValue(commit.Id, out var files)) rows.Add(Text(commit.Id + ":loading", "読み込み中…"));
            else foreach (var file in files) rows.Add(ChangesPanel.ChangeRow(group, $"{commit.Id}:{file.Path}", file, () => ShowPatch(repository, commit, file)) with { Indent = 4 });
        }
        if (_commits.Count == _wanted) rows.Add(new Row(group, "more", "さらに読み込む…", () => { _wanted += PageSize; changed(); }) { Indent = 2, Color = Palette.Accent });
        return rows;

        Row Text(string key, string text) => new(group, key, "") { Indent = 2, Detail = text };
    }

    void Load((GitRepository Repository, string Head, int Count) request)
    {
        if (request == _requested) return;
        if (request.Repository != _requested.Repository) (_commits, request.Count, _wanted) = ([], PageSize, PageSize);
        _requested = request;
        workbench.Start(() => request.Repository.LogAsync(request.Head, request.Count), commits =>
        {
            if (request != _requested) return;
            _commits = commits;
            changed();
        });
    }

    void Toggle(GitRepository repository, Commit commit)
    {
        if (!_open.Remove(commit.Id)) _open.Add(commit.Id);
        changed();
        if (_open.Contains(commit.Id) && !_files.ContainsKey(commit.Id))
            workbench.Start(() => repository.FilesOfAsync(commit), files => { _files[commit.Id] = files; changed(); });
    }

    void ShowPatch(GitRepository repository, Commit commit, Change? file)
        => workbench.Start(() => repository.PatchAsync(commit, file), patch => workbench.OpenTab(PatchTab.Create(workbench, commit, file, patch)));
}
