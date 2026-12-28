using Tue.Git;

namespace Tue.Files;

/// <summary>What git says about a file. A folder shows the highest value of what it contains.</summary>
public enum FileState { Unchanged, Ignored, StagedAdded, Added, StagedDeleted, Deleted, StagedModified, Modified, Conflicted }

/// <summary>The states of the files below one folder, by path relative to that folder.</summary>
public sealed class GitStatus
{
    static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    readonly Dictionary<string, FileState> _states = new(PathComparer);
    readonly HashSet<string> _whole = new(PathComparer);

    /// <summary>The folder with the index and HEAD, or null outside of git.</summary>
    public string? GitFolder { get; private init; }
    internal string? Prefix { get; private init; }

    /// <summary>Asks git. Outside of a working tree, or without git, nothing has a state.</summary>
    public static async Task<GitStatus> ReadAsync(string folder, GitStatus? previous = null)
    {
        try
        {
            string git, prefix;
            if (previous is { GitFolder: { } knownGit, Prefix: { } knownPrefix } && Directory.Exists(knownGit) && (knownPrefix.Length == 0 || !Path.Exists(Path.Combine(folder, ".git"))))
                (git, prefix) = (knownGit, knownPrefix);
            else
            {
                var place = await Cli.RunAsync("git", folder, ["rev-parse", "--absolute-git-dir", "--show-prefix"]).ConfigureAwait(false);
                if (!place.Ok || place.Text.Split('\n') is not [var g, var p, ..]) return new();
                (git, prefix) = (g.TrimEnd('\r'), p.TrimEnd('\r'));
            }
            var status = new GitStatus { GitFolder = git, Prefix = prefix };
            var result = await Cli.RunAsync("git", folder, ["status", "--porcelain=v2", "-z", "--ignored", "--", "."]).ConfigureAwait(false);
            if (result.Ok) status.Add(RepositoryStatus.Parse(result.Text), prefix);
            else if (previous is not null) return await ReadAsync(folder).ConfigureAwait(false);
            return status;
        }
        catch (IOException) { return new(); }
    }

    void Add(RepositoryStatus status, string prefix)
    {
        prefix = FileNames.Compose(prefix);
        foreach (var path in status.Ignored) AddPath(path, FileState.Ignored);
        // A new file stays one when it changes after it was staged.
        var added = status.Staged.Where(change => change.Kind == ChangeKind.Added).Select(change => change.Path).ToHashSet(PathComparer);
        foreach (var change in status.Staged) AddPath(change.Path, StateOf(change.Kind, isStaged: true));
        foreach (var change in status.Unstaged) AddPath(change.Path, StateOf(added.Contains(change.Path) ? ChangeKind.Added : change.Kind, isStaged: false));
        foreach (var change in status.Conflicts) AddPath(change.Path, FileState.Conflicted);

        void AddPath(string path, FileState state)
        {
            path = FileNames.Compose(path);
            // The whole root lies in a folder that git ignores or does not know.
            if (path.EndsWith('/') && prefix.StartsWith(path, PathComparison)) path = "";
            else if (path.StartsWith(prefix, PathComparison)) path = path[prefix.Length..];
            else return;
            if (path.EndsWith('/') || path.Length == 0) _whole.Add(path = path.TrimEnd('/'));
            Mark(path, state);
        }
    }

    public static FileState StateOf(ChangeKind kind, bool isStaged) => kind switch
    {
        ChangeKind.Conflicted => FileState.Conflicted,
        ChangeKind.Added or ChangeKind.Untracked or ChangeKind.Renamed or ChangeKind.Copied => isStaged ? FileState.StagedAdded : FileState.Added,
        ChangeKind.Deleted => isStaged ? FileState.StagedDeleted : FileState.Deleted,
        _ => isStaged ? FileState.StagedModified : FileState.Modified,
    };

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
