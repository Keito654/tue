using CsTtt.Git;

namespace CsTtt.Files;

/// <summary>What git says about a file. A folder shows the highest value of what it contains.</summary>
public enum FileState { Unchanged, Ignored, Added, Modified, Conflicted }

/// <summary>The states of the files below one folder, by path relative to that folder.</summary>
public sealed class GitStatus
{
    readonly Dictionary<string, FileState> _states = [];
    /// <summary>Folders that git reports as a whole instead of listing their files.</summary>
    readonly HashSet<string> _whole = [];

    /// <summary>The folder with the index and HEAD, or null outside of git.</summary>
    public string? GitFolder { get; private init; }

    /// <summary>Asks git. Outside of a working tree, or without git, nothing has a state.</summary>
    public static async Task<GitStatus> ReadAsync(string folder)
    {
        try
        {
            var place = await Cli.RunAsync("git", folder, ["rev-parse", "--absolute-git-dir", "--show-prefix"]).ConfigureAwait(false);
            if (!place.Ok || place.Text.Split('\n') is not [var git, var prefix, ..]) return new();
            var status = new GitStatus { GitFolder = git };
            var result = await Cli.RunAsync("git", folder, ["status", "--porcelain=v2", "-z", "--ignored", "--", "."]).ConfigureAwait(false);
            if (result.Ok) status.Add(RepositoryStatus.Parse(result.Text), prefix);
            return status;
        }
        catch (IOException) { return new(); }
    }

    void Add(RepositoryStatus status, string prefix)
    {
        prefix = FileNames.Compose(prefix);
        // A new file stays a new file when it is edited after staging.
        var added = status.Staged.Concat(status.Unstaged).Where(c => c.Kind is ChangeKind.Added or ChangeKind.Untracked).Select(c => c.Path).ToHashSet();
        foreach (var path in status.Ignored) AddPath(path, FileState.Ignored);
        foreach (var change in status.Staged.Concat(status.Unstaged)) AddPath(change.Path, added.Contains(change.Path) ? FileState.Added : FileState.Modified);
        foreach (var change in status.Conflicts) AddPath(change.Path, FileState.Conflicted);

        void AddPath(string path, FileState state)
        {
            path = FileNames.Compose(path);
            // The whole root lies in a folder that git ignores or does not know.
            if (path.EndsWith('/') && prefix.StartsWith(path, StringComparison.Ordinal)) path = "";
            else if (path.StartsWith(prefix, StringComparison.Ordinal)) path = path[prefix.Length..];
            else return;
            if (path.EndsWith('/') || path.Length == 0) _whole.Add(path = path.TrimEnd('/'));
            Mark(path, state);
        }
    }

    void Mark(string path, FileState state)
    {
        while (true)
        {
            if (state > _states.GetValueOrDefault(path)) _states[path] = state;
            if (path.Length == 0 || state == FileState.Ignored) return;
            path = Above(path);
        }
    }

    static string Above(string path) => path[..Math.Max(0, path.LastIndexOf('/'))];

    public FileState Of(string relativePath)
    {
        if (_states.Count == 0) return FileState.Unchanged;
        var path = FileNames.Compose(relativePath);
        if (_states.TryGetValue(path, out var state)) return state;
        while (path.Length > 0)
        {
            path = Above(path);
            if (_whole.Contains(path)) return _states[path];
        }
        return FileState.Unchanged;
    }
}
