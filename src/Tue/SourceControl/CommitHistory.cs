using Tue.App;
using Tue.Editing;
using Tue.Git;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.SourceControl;

sealed class CommitHistory(Workbench workbench, FileRows fileRows, Action changed)
{
    const int PageSize = 50;
    const string Group = "";

    readonly HashSet<string> _open = [];
    readonly Dictionary<string, List<Change>> _files = [];
    int _wanted = PageSize;
    (GitRepository Repository, string Head, int Count) _requested;
    List<Commit> _commits = [];

    public List<Row> Rows(GitRepository repository, string? head)
    {
        if (head is null) return [Text("empty", "まだコミットがありません", 0)];
        Load((repository, head, _wanted));
        if (_commits.Count == 0) return [Text("loading", "読み込み中…", 0)];
        var rows = new List<Row>();
        foreach (var commit in _commits)
        {
            void Fold() => Toggle(repository, commit);
            var isOpen = _open.Contains(commit.Id);
            rows.Add(new(Group, commit.Id, commit.Subject.Length > 0 ? commit.Subject : "(メッセージなし)")
            {
                OpenTab = focus => ShowPatch(repository, commit, null, focus),
                Badge = Icons.Commit, Color = Palette.Text, Detail = commit.ShortId, IsUnfolded = isOpen, Fold = Fold, Toggle = Fold,
            });
            if (!isOpen) continue;
            if (!_files.TryGetValue(commit.Id, out var files)) rows.Add(Text(commit.Id + ":loading", "読み込み中…", 1));
            // A merge usually changes nothing that its first parent does not have.
            else if (files.Count == 0) rows.Add(Text(commit.Id + ":empty", "変わったファイルはありません", 1));
            else rows.AddRange(fileRows.Of(Group, commit.Id + ":", files, file => FileRows.Of(Group, $"{commit.Id}:{file.Path}", file, focus => ShowPatch(repository, commit, file, focus))));
        }
        if (_commits.Count == _wanted) rows.Add(new(Group, "more", "さらに読み込む…", () => { _wanted += PageSize; changed(); }) { Badge = "↓", IsMuted = true });
        return rows;

        static Row Text(string key, string text, int depth) => new(Group, key, text) { Depth = depth, IsMuted = true };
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

    void ShowPatch(GitRepository repository, Commit commit, Change? file, bool focus)
        => workbench.Start(() => repository.PatchAsync(commit, file), found => workbench.OpenTab(PatchTab.Create(workbench, commit, file, found.Message, found.Patch), focus));
}

/// <summary>What stands above the commits: a title and the branch.</summary>
sealed class HistoryHeading(Func<string> branch) : Visual
{
    protected override SizeHints MeasureCore(in LayoutConstraints constraints) => SizeHints.Fixed(new Size(constraints.MaxWidth, 2));

    protected override void RenderOverride(CellBuffer buffer)
    {
        buffer.Write(Bounds.X, Bounds.Y, CellText.Fit("コミットの履歴", Bounds.Width), Palette.PanelBase | TextStyle.Bold);
        buffer.Write(Bounds.X, Bounds.Y + 1, CellText.Fit($"{Icons.Branch} {branch()}", Bounds.Width), Palette.PanelBase.WithForeground(Palette.Muted));
    }
}
