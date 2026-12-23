using CsTtt.Text;

namespace CsTtt.Git;

/// <summary>One git working tree. Paths given to git are relative to <see cref="Root"/> and use "/".</summary>
public sealed partial class GitRepository(string root)
{
    public string Root { get; } = root;

    string GitFolder { get; init; } = Path.Combine(root, ".git");
    /// <summary>Where git keeps the branches. Differs from <see cref="GitFolder"/> in a linked worktree.</summary>
    string CommonFolder { get; init; } = Path.Combine(root, ".git");

    /// <summary>The working tree that contains a folder, or null outside of git.</summary>
    /// <exception cref="IOException">Git is not installed, or refuses to trust the folder.</exception>
    public static async Task<GitRepository?> FindAsync(string folder, CancellationToken cancel = default)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var result = await Cli.RunAsync("git", folder, ["rev-parse", "--show-toplevel", "--show-prefix", "--git-dir", "--git-common-dir"], cancel: cancel).ConfigureAwait(false);
        if (!result.Ok) return result.Error.Contains("safe.directory") ? throw new IOException(result.Message) : null;
        var lines = result.Text.Split('\n');
        return new(RootAbove(folder, lines[1]) ?? Path.GetFullPath(lines[0]))
        {
            GitFolder = Path.GetFullPath(lines[2], folder),
            CommonFolder = Path.GetFullPath(lines[3], folder),
        };
    }

    /// <summary>Git reports the root with links resolved. Keeping the way the user came in gives a file the same path everywhere in the editor.</summary>
    static string? RootAbove(string folder, string prefix)
    {
        if (prefix.Length == 0) return folder;
        var inside = "/" + prefix.TrimEnd('/');
        return folder.Length > inside.Length && folder.Replace(Path.DirectorySeparatorChar, '/').EndsWith(inside, StringComparison.Ordinal) ? folder[..^inside.Length] : null;
    }

    public Task<CliResult> RunAsync(string[] args, string? input = null, CancellationToken cancel = default) => Cli.RunAsync("git", Root, args, input, cancel);

    /// <summary>Like <see cref="RunAsync"/>, but fails with git's own message.</summary>
    /// <exception cref="IOException">Git reported an error.</exception>
    public async Task<CliResult> CheckAsync(string[] args, string? input = null, CancellationToken cancel = default)
    {
        var result = await RunAsync(args, input, cancel).ConfigureAwait(false);
        // Some commands explain a failure on standard output, such as the files in conflict after a pull.
        return result.Ok ? result : throw new IOException($"{result.Error.Trim()}\n{result.Text.Trim()}".Trim());
    }

    public const string Index = ":0";

    /// <summary>True while a merge waits to be committed, even one that changes no file.</summary>
    public bool IsMerging => File.Exists(Path.Combine(GitFolder, "MERGE_HEAD"));

    /// <summary>Reads a stored version. <paramref name="revision"/> is a commit, <see cref="Index"/>, or ":1", ":2", ":3" for the sides of a conflict. Null when it has no such file.</summary>
    public async Task<byte[]?> ReadAsync(string revision, string path, CancellationToken cancel = default)
    {
        var result = await RunAsync(["cat-file", "blob", $"{revision}:{path}"], cancel: cancel).ConfigureAwait(false);
        return result.Ok ? result.Output : null;
    }

    public string Absolute(string path) => Path.GetFullPath(path, Root);
    public string Relative(string absolute) => Path.GetRelativePath(Root, absolute).Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>A cheap value that changes when anything, such as a terminal, stages, commits, fetches or switches branches.</summary>
    public string LocalStamp() => string.Join(' ', new[] { "HEAD", "index", "logs/HEAD", "FETCH_HEAD" }.Select(name => FileStamp.Of(Path.Combine(GitFolder, name))));

    /// <summary>The same for the last known state of the upstream branch, which a push moves.</summary>
    public string UpstreamStamp(string? upstream) => upstream is null ? "" : $" {FileStamp.Of(Path.Combine(CommonFolder, "refs/remotes", upstream))}";
}
