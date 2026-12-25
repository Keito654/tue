using System.Text;
using Tue.App;
using Tue.Editing;
using Tue.Git;
using Tue.PullRequests;

namespace Tue.SourceControl;

static class Comparisons
{
    public static void Register(Workbench workbench)
    {
        void Add(string id, string title, string? keys, Action run) => workbench.Commands.Add(id, title, keys, Scope.App, run);

        Add("diff.open", "このファイルの差分を開く", null, () => OpenActive(workbench));
        Add("diff.compareWithSaved", "保存した内容と比較", "ctrl+k d", () => CompareWithSaved(workbench));
        void AddStep(string id, string title, string keys, int direction) => workbench.Commands.Add(id, title, keys, Scope.App, () => Step(workbench, workbench.ActiveTab, direction), when: () => workbench.ActiveTab is IHasChanges);
        AddStep("diff.nextHunk", "差分の次の変更・競合へ", "alt+f5|f7", 1);
        AddStep("diff.prevHunk", "差分の前の変更・競合へ", "shift+alt+f5|shift+f7", -1);
        Add("diff.toggleUnified", "左右に並べる / 上下に重ねる", null, () => (workbench.ActiveTab as DiffTab)?.ToggleUnified());
        Add("diff.toggleContext", "変更箇所のみ / ファイル全体", null, () => (workbench.ActiveTab as DiffTab)?.ToggleContext());
        MergeTab.Register(workbench);
        PullRequestPanel.Register(workbench);
    }

    static void OpenActive(Workbench workbench)
    {
        if (workbench.ActiveTab?.Document?.Path is not { } file || !Path.IsPathRooted(file)) return;
        workbench.Start(async () =>
        {
            var folder = GitRepository.FindRootDirectory(file) ?? Path.GetDirectoryName(file)!;
            var repository = await GitRepository.FindAsync(folder).ConfigureAwait(false) ?? throw new IOException("git のリポジトリではありません");
            var path = repository.Relative(file);
            if (OperatingSystem.IsWindows()) path = await repository.ResolveTrackedPathAsync(path).ConfigureAwait(false) ?? path;
            var conflicts = await repository.CheckAsync(["--literal-pathspecs", "ls-files", "-u", "--", path]).ConfigureAwait(false);
            return (repository, path, HasConflict: conflicts.Output.Length > 0);
        }, found =>
        {
            if (found.HasConflict) OpenConflict(workbench, found.repository, found.path);
            else OpenUnstaged(workbench, found.repository, found.path);
        });
    }

    static void CompareWithSaved(Workbench workbench)
    {
        if (workbench.ActiveTab?.Document is not { IsReadOnly: false, Storage: null } document) return;
        if (document.Path is not { } file) { workbench.Info("まだ保存していないファイルなので、比べるものがありません"); return; }
        Open(workbench, new($"diff:saved:{file}", $"{Path.GetFileName(file)} (保存した内容と比較)", file, "保存した内容", "編集中の内容", async () =>
        {
            var saved = File.Exists(file) ? await File.ReadAllBytesAsync(file).ConfigureAwait(false) : null;
            return new(saved, saved ?? []) { IsWorkingFile = true };
        }), focus: true);
    }

    public static void OpenUnstaged(Workbench workbench, GitRepository repository, string path, bool focus = true)
    {
        var file = repository.Absolute(path);
        Open(workbench, new($"diff:unstaged:{file}", $"{Path.GetFileName(file)} (差分)", file, "ステージ", "作業ツリー", () => ReadUnstaged(repository, path)), focus);
    }

    public static void OpenStaged(Workbench workbench, GitRepository repository, string path, bool focus = true)
    {
        var file = repository.Absolute(path);
        Open(workbench, new($"diff:staged:{file}", $"{Path.GetFileName(file)} (ステージ済み)", file, "HEAD", "ステージ", () => ReadStaged(repository, path)), focus);
    }

    static void Open(Workbench workbench, Comparison comparison, bool focus) => workbench.OpenTab(new DiffTab(workbench, comparison) { IsPreview = true }, focus);

    static async Task<Versions> ReadUnstaged(GitRepository repository, string path)
    {
        // During a conflict the index has no plain version. The current side is the closest one.
        var old = await Versions.ReadForDiskAsync(repository, GitRepository.Index, path).ConfigureAwait(false) ?? await Versions.ReadForDiskAsync(repository, ":2", path).ConfigureAwait(false);
        var file = new FileInfo(repository.Absolute(path));
        if (file.LinkTarget is { } target) return new(old, Encoding.UTF8.GetBytes(target)) { Note = "シンボリックリンク" };
        if (Directory.Exists(file.FullName)) return new(null, null) { Problem = "フォルダまたはサブモジュールのため、中身を比べられません。" };
        return file.Exists ? new(old, await File.ReadAllBytesAsync(file.FullName).ConfigureAwait(false)) { IsWorkingFile = true } : new(old, null);
    }

    static async Task<Versions> ReadStaged(GitRepository repository, string path)
    {
        var @new = await repository.ReadAsync(GitRepository.Index, path).ConfigureAwait(false);
        if (await repository.ReadAsync("HEAD", path).ConfigureAwait(false) is { } old) return new(old, @new);
        // Entries are "R100", the old path and the new path.
        var renames = await repository.RunAsync(["diff", "--cached", "-M", "--diff-filter=R", "--name-status", "-z"]).ConfigureAwait(false);
        var parts = renames.Ok ? renames.Text.Split('\0') : [];
        for (var i = 0; i + 2 < parts.Length; i += 3)
            if (parts[i + 2] == path) return new(await repository.ReadAsync("HEAD", parts[i + 1]).ConfigureAwait(false), @new) { Note = $"{parts[i + 1]} から名前を変更" };
        return new(null, @new);
    }

    public static void Step(Workbench workbench, Tab? tab, int direction)
    {
        if (tab is IHasChanges changes && !changes.Step(direction)) workbench.Info(direction > 0 ? "これより下に変更はありません" : "これより上に変更はありません");
    }

    public static void OpenConflict(Workbench workbench, GitRepository repository, string path, bool focus = true)
    {
        if (workbench.FindDocument(repository.Absolute(path)) is { IsDirty: true } edited)
            workbench.Choose($"{edited.Title} に保存していない変更があります。競合の画面は保存した内容から始めます。", ("保存して開く(S)", () => workbench.Save(edited, () => OpenConflict(workbench, repository, path))));
        else workbench.Start(() => Conflict.ReadAsync(repository, path), conflict => workbench.OpenTab(conflict.Open(workbench), focus));
    }

    public static bool TryOpenPullRequest(Workbench workbench, string target)
    {
        if (PullRequestAddress.Parse(target) is not { } address) return false;
        PullRequestPanel.Open(workbench, address);
        return true;
    }
}
