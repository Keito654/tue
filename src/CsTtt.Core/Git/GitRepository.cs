namespace CsTtt.Git;

/// <summary>One git working tree. Paths given to git are relative to <see cref="Root"/> and use "/".</summary>
public sealed class GitRepository(string root)
{
    public string Root { get; } = root;

    /// <summary>The working tree that contains a folder, or null outside of git.</summary>
    public static async Task<GitRepository?> FindAsync(string folder, CancellationToken cancel = default)
    {
        var result = await Cli.RunAsync("git", folder, ["rev-parse", "--show-toplevel"], cancel: cancel).ConfigureAwait(false);
        return result.Ok ? new(Path.GetFullPath(result.Text.TrimEnd('\n', '\r'))) : null;
    }

    public Task<CliResult> RunAsync(string[] args, string? input = null, CancellationToken cancel = default) => Cli.RunAsync("git", Root, args, input, cancel);

    /// <summary>Like <see cref="RunAsync"/>, but fails with git's own message.</summary>
    /// <exception cref="IOException">Git reported an error.</exception>
    public async Task<CliResult> CheckAsync(string[] args, string? input = null, CancellationToken cancel = default)
    {
        var result = await RunAsync(args, input, cancel).ConfigureAwait(false);
        return result.Ok ? result : throw new IOException(result.Message);
    }

    /// <summary>Reads a stored version. <paramref name="revision"/> is a commit, "" for the index, or ":1", ":2", ":3" for the sides of a conflict. Null when it has no such file.</summary>
    public async Task<byte[]?> ReadAsync(string revision, string path, CancellationToken cancel = default)
    {
        var result = await RunAsync(["cat-file", "blob", $"{revision}:{path}"], cancel: cancel).ConfigureAwait(false);
        return result.Ok ? result.Output : null;
    }

    public string Absolute(string path) => Path.GetFullPath(path, Root);
    public string Relative(string absolute) => Path.GetRelativePath(Root, absolute).Replace('\\', '/');
}
