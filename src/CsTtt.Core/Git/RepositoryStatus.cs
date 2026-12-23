using System.Globalization;

namespace CsTtt.Git;

public enum ChangeKind { Modified, Added, Deleted, Renamed, Copied, TypeChanged, Untracked, Conflicted }

/// <param name="Path">Relative to the repository. A trailing "/" marks another repository inside this one.</param>
/// <param name="OldPath">Where a renamed or copied file came from.</param>
public sealed record Change(string Path, ChangeKind Kind, string? OldPath = null)
{
    public bool IsSubmodule { get; init; }
    public bool IsNestedRepository => IsSubmodule || Path.EndsWith('/');
    /// <summary>For an unstaged change: git has no copy of the contents, not even in the index.</summary>
    public bool IsOnlyOnDisk => Kind is ChangeKind.Untracked or ChangeKind.Added;

    public static ChangeKind KindOf(char letter) => letter switch
    {
        'A' => ChangeKind.Added, 'D' => ChangeKind.Deleted, 'R' => ChangeKind.Renamed, 'C' => ChangeKind.Copied, 'T' => ChangeKind.TypeChanged, _ => ChangeKind.Modified,
    };
}

public sealed class RepositoryStatus
{
    /// <summary>The text this was read from. Equal texts mean that nothing changed, staged contents included.</summary>
    public required string Output { get; init; }
    /// <summary>Null while no branch is checked out.</summary>
    public string? Branch { get; private set; }
    /// <summary>Id of the last commit, null before the first one.</summary>
    public string? Head { get; private set; }
    public string? Upstream { get; private set; }
    public int Ahead { get; private set; }
    public int Behind { get; private set; }
    public List<Change> Conflicts { get; } = [];
    public List<Change> Staged { get; } = [];
    /// <summary>Changes that are not staged, untracked files included.</summary>
    public List<Change> Unstaged { get; } = [];
    /// <summary>Paths that git ignores, only when they were asked for.</summary>
    public List<string> Ignored { get; } = [];

    /// <param name="output">Output of "git status --porcelain=v2 --branch -z".</param>
    public static RepositoryStatus Parse(string output)
    {
        var status = new RepositoryStatus { Output = output };
        var records = output.Split('\0');
        for (var i = 0; i < records.Length; i++)
        {
            var record = records[i];
            switch (record)
            {
                case ['#', ..]: status.ReadHeader(record.Split(' ', 3)); break;
                case ['1', ..]: status.ReadChange(record, PathAfter(record, 8), null); break;
                case ['2', ..]: status.ReadChange(record, PathAfter(record, 9), records[++i]); break;
                case ['u', ..]: status.Conflicts.Add(new(PathAfter(record, 10), ChangeKind.Conflicted)); break;
                case ['?', ..]: status.Unstaged.Add(new(PathAfter(record, 1), ChangeKind.Untracked)); break;
                case ['!', ..]: status.Ignored.Add(PathAfter(record, 1)); break;
            }
        }
        return status;
    }

    void ReadHeader(string[] parts)
    {
        switch (parts)
        {
            case [_, "branch.oid", not "(initial)" and var id]: Head = id; break;
            case [_, "branch.head", not "(detached)" and var name]: Branch = name; break;
            case [_, "branch.upstream", var name]: Upstream = name; break;
            case [_, "branch.ab", var counts]:
                var signed = counts.Split(' ');
                (Ahead, Behind) = (int.Parse(signed[0], CultureInfo.InvariantCulture), -int.Parse(signed[1], CultureInfo.InvariantCulture));
                break;
        }
    }

    void ReadChange(string record, string path, string? oldPath)
    {
        var (staged, unstaged, isSubmodule) = (record[2], record[3], record[5] == 'S');
        if (staged != '.') Staged.Add(new(path, Change.KindOf(staged), staged is 'R' or 'C' ? oldPath : null) { IsSubmodule = isSubmodule });
        // Seen after "git add --intent-to-add". The two halves are staged and discarded in different ways.
        if (unstaged == 'R') Unstaged.Add(new(oldPath!, ChangeKind.Deleted));
        if (unstaged != '.') Unstaged.Add(new(path, unstaged is 'R' or 'C' ? ChangeKind.Added : Change.KindOf(unstaged)) { IsSubmodule = isSubmodule });
    }

    /// <summary>The path is the last field and may contain spaces itself.</summary>
    static string PathAfter(string record, int fields)
    {
        var at = 0;
        for (var i = 0; i < fields; i++) at = record.IndexOf(' ', at) + 1;
        return record[at..];
    }
}
