using System.Text;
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
            var result = await Cli.RunAsync("git", folder, ["status", "--porcelain=v1", "-z", "--ignored", "--", "."]).ConfigureAwait(false);
            if (result.Ok) status.Add(result.Text, prefix);
            return status;
        }
        catch (IOException) { return new(); }
    }

    void Add(string porcelain, string prefix)
    {
        prefix = FileNames.Compose(prefix);
        var entries = porcelain.Split('\0');
        for (var i = 0; i < entries.Length; i++)
        {
            if (entries[i].Length < 4) continue;
            var (code, path) = (entries[i][..2], FileNames.Compose(entries[i][3..]));
            // A rename or copy is followed by the old path.
            if (code.AsSpan().ContainsAny('R', 'C')) i++;
            // The whole root lies in a folder that git ignores or does not know.
            if (path.EndsWith('/') && prefix.StartsWith(path, StringComparison.Ordinal)) path = "";
            else if (path.StartsWith(prefix, StringComparison.Ordinal)) path = path[prefix.Length..];
            else continue;
            if (path.EndsWith('/') || path.Length == 0) _whole.Add(path = path.TrimEnd('/'));
            Mark(path, code switch
            {
                "!!" => FileState.Ignored,
                "??" => FileState.Added,
                "DD" or "AA" or ['U', _] or [_, 'U'] => FileState.Conflicted,
                ['A', _] or [_, 'A'] => FileState.Added,
                _ => FileState.Modified,
            });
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
