using System.Globalization;
using System.Text;
using Tue.Files;

namespace Tue.Git;

public sealed record Commit(string Id, string ShortId, string Author, DateTimeOffset Time, string Subject);

public sealed partial class GitRepository
{
    public async Task<RepositoryStatus> StatusAsync(CancellationToken cancel = default)
        => RepositoryStatus.Parse((await CheckAsync(["status", "--porcelain=v2", "--branch", "--untracked-files=all", "-z"], cancel: cancel).ConfigureAwait(false)).Text);

    public Task StageAsync(IEnumerable<Change> changes) => ForPathsAsync(["add", "--all"], changes);
    public Task UnstageAsync(IEnumerable<Change> changes) => ForPathsAsync(["reset", "--quiet"], changes);

    /// <summary>Puts the staged version back into the working tree. Files that git has no copy of are deleted.</summary>
    /// <exception cref="IOException">A file is no longer in the state that the user agreed to lose, git would delete another file on the way, or an untracked name leads to a tracked file. That file is as before.</exception>
    public async Task DiscardAsync(IReadOnlyCollection<Change> unstaged)
    {
        if (unstaged.Except((await StatusAsync().ConfigureAwait(false)).Unstaged).FirstOrDefault() is { } outdated) throw new IOException($"{outdated.Path} の状態が変わったため、破棄していません");
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var (deleted, restored) = (unstaged.Where(c => c.IsOnlyOnDisk).Select(c => c.Path).ToHashSet(comparer), unstaged.Where(c => !c.IsOnlyOnDisk).ToArray());
        foreach (var change in restored)
            if (InTheWayOf(change.Path).FirstOrDefault(path => !deleted.Contains(path)) is { } other) throw new IOException($"{change.Path} を元に戻すと {other} が消えるため、破棄していません");
        await ForPathsAsync(["checkout", "--quiet"], restored).ConfigureAwait(false);
        // An intended addition has an empty entry in the index, which must go as well.
        await UnstageAsync(unstaged.Where(c => c.Kind == ChangeKind.Added)).ConfigureAwait(false);
        var tracked = await TrackedAsAsync(deleted).ConfigureAwait(false);
        foreach (var path in deleted.Where(path => !tracked.ContainsKey(path)).Select(Absolute).Where(path => !Directory.Exists(path))) FileOperations.Delete(path);
        if (tracked.FirstOrDefault(pair => unstaged.All(c => c.Path != pair.Value)) is { Key: { } kept, Value: var original }) throw new IOException($"{kept} は Git が管理している {original} と同じファイルのため、消していません");
    }

    /// <summary>Finds untracked paths that are another spelling of a tracked file. On macOS git lists both, when が was committed as か and ゛.</summary>
    async Task<Dictionary<string, string>> TrackedAsAsync(IReadOnlyCollection<string> untracked)
    {
        if (OperatingSystem.IsLinux() || untracked.Count == 0) return [];
        var spellings = untracked.ToLookup(FileNames.Fold);
        var tracked = (await CheckAsync(["ls-files", "--full-name", "-z", ":/"]).ConfigureAwait(false)).Text.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        return tracked.SelectMany(path => spellings[FileNames.Fold(path)].Where(other => other != path && FileNames.IsSame(Absolute(path), Absolute(other))).Select(other => (other, path))).DistinctBy(pair => pair.other).ToDictionary();
    }

    /// <summary>Files that git deletes without a word to put a file back: those in a folder of the same name, or a file with the name of a folder above.</summary>
    IEnumerable<string> InTheWayOf(string path)
    {
        if (new DirectoryInfo(Absolute(path)) is { Exists: true, LinkTarget: null } folder)
            foreach (var file in folder.EnumerateFiles("*", SearchOption.AllDirectories)) yield return Relative(file.FullName);
        for (var end = path.LastIndexOf('/'); end > 0; end = path.LastIndexOf('/', end - 1))
            if (new FileInfo(Absolute(path[..end])) is { Exists: true } or { LinkTarget: not null }) yield return path[..end];
    }

    async Task ForPathsAsync(string[] command, IEnumerable<Change> changes)
    {
        // A rename is two entries for git: the new path, and the removal of the old one.
        var paths = changes.SelectMany(c => c is { Kind: ChangeKind.Renamed, OldPath: { } old } ? [old, c.Path] : new[] { c.Path }).ToArray();
        if (paths.Length > 0) await CheckAsync(["--literal-pathspecs", .. command, "--pathspec-from-file=-", "--pathspec-file-nul"], string.Join('\0', paths)).ConfigureAwait(false);
    }

    public Task CommitAsync(string message) => CheckAsync(["-c", "i18n.commitEncoding=UTF-8", "commit", "--file=-"], message);
    public Task CreateBranchAsync(string name) => CheckAsync(["checkout", "-b", name]);
    public Task FetchAsync() => CheckAsync(["fetch"]);
    public Task PullAsync() => CheckAsync(["pull", "--no-edit"]);

    /// <summary>Pushes the current branch. A branch without an upstream is published first.</summary>
    public async Task PushAsync()
    {
        var status = await StatusAsync().ConfigureAwait(false);
        if (status.Upstream is not null || status.Branch is null) { await CheckAsync(["push"]).ConfigureAwait(false); return; }
        var remotes = (await CheckAsync(["remote"]).ConfigureAwait(false)).Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(r => r.TrimEnd('\r')).Where(r => r.Length > 0).ToArray();
        if (remotes.Length == 0) throw new IOException("リモートがありません。git remote add origin <URL> で登録してください");
        await CheckAsync(["push", "--set-upstream", remotes.Contains("origin") ? "origin" : remotes[0], "HEAD"]).ConfigureAwait(false);
    }

    public async Task SyncAsync()
    {
        if ((await StatusAsync().ConfigureAwait(false)).Upstream is not null) await PullAsync().ConfigureAwait(false);
        await PushAsync().ConfigureAwait(false);
    }

    public async Task<List<Commit>> LogAsync(string head, int count)
    {
        var log = await CheckAsync(["log", "-z", "--no-show-signature", "--encoding=UTF-8", $"--max-count={count}", "--format=%H%x1f%h%x1f%an%x1f%at%x1f%s", head]).ConfigureAwait(false);
        return [.. log.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(record => record.Split('\x1f', 5))
            .Select(f => new Commit(f[0], f[1], f[2], DateTimeOffset.FromUnixTimeSeconds(long.Parse(f[3], CultureInfo.InvariantCulture)), f[4]))];
    }

    // A merge is compared with its first parent, so it shows what it brought into the branch.
    static readonly string[] Show = ["-c", "core.quotepath=false", "--literal-pathspecs", "show", "--no-show-signature", "--no-color", "--no-ext-diff", "--encoding=UTF-8", "--first-parent", "-m", "-M"];

    public async Task<List<Change>> FilesOfAsync(Commit commit)
    {
        var fields = (await CheckAsync([.. Show, "--format=", "--name-status", "-z", commit.Id]).ConfigureAwait(false)).Text.Split('\0');
        var files = new List<Change>();
        for (var i = 0; i + 1 < fields.Length; i += 2)
        {
            var kind = Change.KindOf(fields[i][0]);
            files.Add(kind is ChangeKind.Renamed or ChangeKind.Copied ? new(fields[i + 2], kind, fields[++i]) : new(fields[i + 1], kind));
        }
        return files;
    }

    /// <summary>The whole message of a commit, and what it changed as text. Without a file that covers every file.</summary>
    public async Task<(string Message, string Patch)> PatchAsync(Commit commit, Change? file)
    {
        string[] paths = file switch
        {
            null => [],
            { OldPath: { } old } => ["--", old, file.Path],
            _ => ["--", file.Path],
        };
        var output = (await CheckAsync([.. Show, "--format=%B%x00", commit.Id, .. paths]).ConfigureAwait(false)).Output;
        // A message can have lines that look like those of a patch.
        var end = Array.IndexOf(output, (byte)0);
        return (Encoding.UTF8.GetString(output.AsSpan(..end)).Trim('\n'), PatchText.Decode(output[(end + 1)..]).Trim('\n'));
    }
}
