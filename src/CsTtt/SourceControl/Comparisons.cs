using System.Text;
using CsTtt.App;
using CsTtt.Editing;
using CsTtt.Git;
using CsTtt.PullRequests;

namespace CsTtt.SourceControl;

/// <summary>Opens the screens that compare or merge versions of a file. Paths are relative to the repository.</summary>
static class Comparisons
{
    public static void Register(Workbench workbench)
    {
        void Add(string id, string title, string? keys, Action run) => workbench.Commands.Add(id, title, keys, Scope.App, run);

        Add("diff.open", "このファイルの差分を開く", "ctrl+k d", () => OpenActive(workbench));
        Add("diff.nextHunk", "次の変更・競合へ", "f7", () => Step(workbench, workbench.ActiveTab, 1));
        Add("diff.prevHunk", "前の変更・競合へ", "shift+f7", () => Step(workbench, workbench.ActiveTab, -1));
        Add("diff.toggleUnified", "左右に並べる / 上下に重ねる", null, () => (workbench.ActiveTab as DiffTab)?.ToggleUnified());
        Add("diff.toggleContext", "変更箇所のみ / ファイル全体", null, () => (workbench.ActiveTab as DiffTab)?.ToggleContext());
        MergeTab.Register(workbench);
        PullRequestPanel.Register(workbench);
        workbench.AddMenu("差分(D)", "d", "diff.open", "diff.nextHunk", "diff.prevHunk", null, "diff.toggleUnified", "diff.toggleContext",
            null, "merge.incoming", "merge.current", "merge.swap", "merge.neither", "merge.manual", "merge.reset", "merge.complete", null, "pr.openDiff");
    }

    /// <summary>Compares the file of the active tab with the staged version, or opens its conflicts.</summary>
    static void OpenActive(Workbench workbench)
    {
        // A file of a pull request has no place on this computer.
        if (workbench.ActiveTab?.Document?.Path is not { } file || !Path.IsPathRooted(file)) return;
        workbench.Start(async () =>
        {
            var repository = await GitRepository.FindAsync(Path.GetDirectoryName(file)!).ConfigureAwait(false) ?? throw new IOException("git のリポジトリではありません");
            var path = repository.Relative(file);
            var conflicts = await repository.CheckAsync(["--literal-pathspecs", "ls-files", "-u", "--", path]).ConfigureAwait(false);
            return (repository, path, HasConflict: conflicts.Output.Length > 0);
        }, found =>
        {
            if (found.HasConflict) OpenConflict(workbench, found.repository, found.path);
            else OpenUnstaged(workbench, found.repository, found.path);
        });
    }

    /// <summary>The staged version beside the working file, which stays editable.</summary>
    public static void OpenUnstaged(Workbench workbench, GitRepository repository, string path)
    {
        var file = repository.Absolute(path);
        Open(workbench, new($"diff:unstaged:{file}", $"{Path.GetFileName(file)} (差分)", file, "ステージ", "作業ツリー", () => ReadUnstaged(repository, path)));
    }

    /// <summary>The last commit beside the staged version.</summary>
    public static void OpenStaged(Workbench workbench, GitRepository repository, string path)
    {
        var file = repository.Absolute(path);
        Open(workbench, new($"diff:staged:{file}", $"{Path.GetFileName(file)} (ステージ済み)", file, "HEAD", "ステージ", () => ReadStaged(repository, path)));
    }

    static void Open(Workbench workbench, Comparison comparison) => workbench.OpenTab(new DiffTab(workbench, comparison) { IsPreview = true });

    static async Task<Versions> ReadUnstaged(GitRepository repository, string path)
    {
        // During a conflict the index has no plain version. The current side is the closest one.
        var old = await repository.ReadAsync("", path).ConfigureAwait(false) ?? await repository.ReadAsync(":2", path).ConfigureAwait(false);
        var file = new FileInfo(repository.Absolute(path));
        if (file.LinkTarget is { } target) return new(old, Encoding.UTF8.GetBytes(target)) { Note = "シンボリックリンク" };
        if (Directory.Exists(file.FullName)) return new(null, null) { Problem = "フォルダまたはサブモジュールのため、中身を比べられません。" };
        return file.Exists ? new(old, await File.ReadAllBytesAsync(file.FullName).ConfigureAwait(false)) { IsWorkingFile = true } : new(old, null);
    }

    static async Task<Versions> ReadStaged(GitRepository repository, string path)
    {
        var @new = await repository.ReadAsync("", path).ConfigureAwait(false);
        if (await repository.ReadAsync("HEAD", path).ConfigureAwait(false) is { } old) return new(old, @new);
        // Entries are "R100", the old path and the new path.
        var renames = await repository.RunAsync(["diff", "--cached", "-M", "--diff-filter=R", "--name-status", "-z"]).ConfigureAwait(false);
        var parts = renames.Ok ? renames.Text.Split('\0') : [];
        for (var i = 0; i + 2 < parts.Length; i += 3)
            if (parts[i + 2] == path) return new(await repository.ReadAsync("HEAD", parts[i + 1]).ConfigureAwait(false), @new) { Note = $"{parts[i + 1]} から名前を変更" };
        return new(null, @new);
    }

    /// <summary>Goes to the next (+1) or previous (-1) change of a diff, a merge or a file with change marks.</summary>
    public static void Step(Workbench workbench, Tab? tab, int direction)
    {
        if (tab is IHasChanges changes ? changes.Step(direction) : tab?.Editor is { } editor && StepMarks(editor, direction)) return;
        workbench.Info(direction > 0 ? "これより下に変更はありません" : "これより上に変更はありません");
    }

    static bool StepMarks(EditorView editor, int direction)
    {
        var marks = editor.Document.Marks;
        bool Starts(int line) => marks[line] != LineMark.None && (line == 0 || marks[line - 1] == LineMark.None);
        for (var line = editor.Caret.Line + direction; line >= 0 && line < marks.Count; line += direction)
            if (Starts(line)) { editor.GoTo(new(line, 0)); return true; }
        return false;
    }

    /// <summary>Incoming, current and result of a file with merge conflicts.</summary>
    public static void OpenConflict(Workbench workbench, GitRepository repository, string path)
    {
        // The merge works on the file on disk and would not see text that is only in the editor.
        if (workbench.FindDocument(repository.Absolute(path)) is { IsDirty: true } edited)
            workbench.Choose($"{edited.Title} に保存していない変更があります。競合の画面は保存した内容から始めます。", ("保存して開く", () => workbench.Save(edited, () => OpenConflict(workbench, repository, path))));
        else workbench.Start(() => Conflict.ReadAsync(repository, path), conflict => workbench.OpenTab(conflict.Open(workbench)));
    }

    /// <summary>Opens "https://github.com/owner/repo/pull/1". Returns false for anything else.</summary>
    public static bool TryOpenPullRequest(Workbench workbench, string target)
    {
        if (PullRequestAddress.Parse(target) is not { } address) return false;
        PullRequestPanel.Open(workbench, address);
        return true;
    }
}
