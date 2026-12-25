using Tue.App;
using Tue.Files;
using Tue.Git;
using XenoAtom.Terminal.UI;

namespace Tue.SourceControl;

/// <summary>Rows for changed files: a list of their paths, or the folders with the files below them.</summary>
sealed class FileRows(Func<bool> isTree, Action changed)
{
    readonly HashSet<(string, string)> _folded = [];

    public bool IsUnfolded(string group, string key) => !_folded.Contains((group, key));

    public void Fold(string group, string key)
    {
        if (!_folded.Remove((group, key))) _folded.Add((group, key));
        changed();
    }

    /// <param name="prefix">Goes before the path in the key of a folder, for groups that show the same folder more than once.</param>
    /// <param name="withActions">Adds to the row of a folder what can be done with its files.</param>
    public IEnumerable<Row> Of(string group, string prefix, IReadOnlyCollection<Change> files, Func<Change, Row> rowOf, Func<Row, IReadOnlyCollection<Change>, Row>? withActions = null)
    {
        return isTree() ? Below(0, 1, files) : files.Select(file => rowOf(file) with { Depth = 1, CutsStart = true });

        IEnumerable<Row> Below(int start, int depth, IReadOnlyCollection<Change> files)
        {
            foreach (var folder in files.Where(file => FolderEnd(file.Path, start) >= 0).GroupBy(file => file.Path[..FolderEnd(file.Path, start)]).OrderBy(folder => folder.Key, StringComparer.Ordinal))
            {
                Change[] inside = [.. folder];
                var (first, end) = (inside[0].Path, folder.Key.Length);
                while (FolderEnd(first, end + 1) is >= 0 and var next && inside.All(file => string.CompareOrdinal(file.Path, 0, first, 0, next + 1) == 0)) end = next;
                var key = $"{prefix}{first[..end]}/";
                void Fold() => this.Fold(group, key);
                var row = new Row(group, key, first[start..end], Fold) { Depth = depth, IsUnfolded = IsUnfolded(group, key), Fold = Fold };
                yield return withActions?.Invoke(row, inside) ?? row;
                if (row.IsUnfolded != true) continue;
                foreach (var below in Below(end + 1, depth + 1, inside)) yield return below;
            }
            foreach (var file in files.Where(file => FolderEnd(file.Path, start) < 0).OrderBy(file => file.Path, StringComparer.Ordinal))
                yield return rowOf(file) with { Depth = depth, Text = file.Path[start..] };
        }
    }

    /// <summary>Where the next folder of a path ends, or -1. A repository inside of this one is listed with a "/" at its end, and is no folder.</summary>
    static int FolderEnd(string path, int start) => path.IndexOf('/', start) is var end && end == path.Length - 1 ? -1 : end;

    public static Row Of(string group, string key, Change change, Action<bool> open) => new(group, key, change.Path)
    {
        OpenTab = open,
        Badge = change.Kind switch
        {
            ChangeKind.Added => "A",
            ChangeKind.Untracked => "U",
            ChangeKind.Deleted => "D",
            ChangeKind.Renamed => "R",
            ChangeKind.Copied => "C",
            ChangeKind.TypeChanged => "T",
            ChangeKind.Conflicted => "!",
            _ => "M",
        },
        Color = Palette.Of(GitStatus.StateOf(change.Kind, isStaged: false), dimsStaged: false),
        Icon = Icons.OfFile(Path.GetFileName(change.Path)),
        Detail = change.OldPath is { } old ? $"← {old}" : "",
    };
}
