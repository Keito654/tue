using CsTtt.App;
using CsTtt.Git;

namespace CsTtt.SourceControl;

/// <summary>Git: the changes panel, the marks beside changed lines, and the status bar entries.</summary>
static class SourceControlFeature
{
    public static void Register(Workbench workbench)
    {
        Comparisons.Register(workbench);
        var model = new RepositoryModel(workbench);
        var panel = new ChangesPanel(workbench, model);
        var marks = new ChangeMarks(workbench, model);
        var blame = new BlameStatus(workbench, model, marks);
        workbench.Sidebar.Add(panel);
        workbench.AddStatus(new(() => model.Ready?.Status is { } status ? DescribeBranch(status) : "", () => workbench.ShowPanel(panel)), left: true);
        workbench.AddStatus(new(() => model.Progress), left: true);
        workbench.AddStatus(new(() => blame.Text, IsFlexible: true), left: false);
        model.Changed += workbench.RedrawStatus;

        void Add(string id, string title, string? keys, Action run) => workbench.Commands.Add(id, title, keys, Scope.App, run);
        void AddRemote(string name, Func<GitRepository, Task> work, string done) => Add($"git.{name}", name, null, () =>
        {
            if (model.Ready is { Repository: var repository }) model.Run(name, () => work(repository), () => workbench.Info(done));
        });
        Add("sidebar.changes", "変更", "ctrl+k c", () => workbench.ShowPanel(panel));
        Add("changes.refresh", "更新", null, model.Refresh);
        AddRemote("pull", r => r.PullAsync(), "pull しました");
        AddRemote("push", r => r.PushAsync(), "push しました");
        AddRemote("sync", r => r.SyncAsync(), "pull と push をしました");
        AddRemote("fetch", r => r.FetchAsync(), "fetch しました");
        Add("git.newBranch", "新しいブランチ…", null, () =>
        {
            if (model.Ready is not { Repository: var repository }) return;
            workbench.Prompt("新しいブランチの名前", "", name => model.Run($"ブランチ {name} の作成", () => repository.CreateBranchAsync(name), () => workbench.Info($"ブランチ {name} に切り替えました")));
        });
        Add("changes.nextHunk", "次の変更へ移動", "alt+f5", () => marks.Step(1));
        Add("changes.prevHunk", "前の変更へ移動", "shift+alt+f5", () => marks.Step(-1));
        workbench.AddMenu("選択(S)", "s", "changes.nextHunk", "changes.prevHunk");
        workbench.AddMenu("表示(V)", "v", "sidebar.changes");
    }

    static string DescribeBranch(RepositoryStatus status)
        => (status.Branch ?? $"({status.Head?[..7]})") + (status.Ahead > 0 ? $" ↑{status.Ahead}" : "") + (status.Behind > 0 ? $" ↓{status.Behind}" : "");
}
