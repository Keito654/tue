using Tue.Files;
using Tue.Settings;

namespace Tue.App;

/// <summary>The field of Ctrl+O. Below it are the folders that its path leads to, and those that were opened before.</summary>
static class FolderPicker
{
    static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    public static void Show(Workbench workbench)
    {
        var (root, start) = (workbench.Root, WithSeparator(workbench.Root));
        var recent = workbench.OpenedFolders.Concat(RecentFile.Load(RecentFile.PathBeside(workbench.SettingsPath)).RecentFolders).Distinct().Where(path => path != root && Directory.Exists(path)).ToArray();
        (string Path, string[] Names)? listed = null;
        new Picker(workbench, text => [.. Find(text.Trim() is { Length: > 0 } typed ? typed : start).DistinctBy(folder => folder.Path).Select(folder => folder.Row)])
        {
            Title = "フォルダを開く (Tab で中のフォルダへ)", Placeholder = "フォルダかファイルのパス", Text = start, SelectsText = true, Width = 72,
        }.Show();

        IEnumerable<(string Path, ListRow Row)> Find(string text)
        {
            // No path has this character, and .NET throws when it comes with a paste.
            if (text.Contains('\0')) return [];
            var nameAt = text.LastIndexOfAny(Separators) + 1;
            var (typedFolder, name) = (text[..nameAt], text[nameAt..]);
            var (folder, typed) = (FullPath(typedFolder), Path.TrimEndingDirectorySeparator(FullPath(text)));
            var rows = new List<(string, ListRow)>();
            if (text == start) rows.AddRange(recent.Select(Recent));
            else if (Directory.Exists(typed)) rows.Add(Row($"{LastNameOf(typed)} を開く", typed, WithSeparator(text), typed));
            else if (File.Exists(typed)) rows.Add(Row($"{name} を開く", typed, null, typed));
            if (name.Length == 0 && Path.GetDirectoryName(typed) is { } above) rows.Add(Row("..", above, WithSeparator(above), above));
            var wanted = FileNames.Fold(name);
            rows.AddRange(from each in NamesIn(folder)
                          let folded = FileNames.Fold(each)
                          where folded.Contains(wanted, StringComparison.Ordinal)
                          // Hidden folders are rarely the ones.
                          orderby !folded.StartsWith(wanted, StringComparison.Ordinal), each[0] == '.', folded
                          select Row(each, Path.Combine(folder, each), WithSeparator(typedFolder + each)));
            if (text != start) rows.AddRange(recent.Where(path => FileNames.Fold(path).Contains(FileNames.Fold(text), StringComparison.Ordinal)).Select(Recent));
            return rows;
        }

        (string, ListRow) Recent(string path) => Row(LastNameOf(path), path, WithSeparator(path), path, "  最近");

        (string, ListRow) Row(string label, string path, string? completion, string detail = "", string note = "")
            => (path, new((FileNames.Compose(label), Palette.Text)) { Detail = FileNames.Compose(detail), Right = [(note, Palette.Muted)], Completion = completion, Open = () => workbench.OpenPath(path) });

        string FullPath(string text) => Path.GetFullPath(FileNames.ExpandHome(text), root);

        string[] NamesIn(string folder)
        {
            if (listed is not var (path, names) || path != folder)
            {
                try { names = [.. Directory.EnumerateDirectories(folder).Select(each => Path.GetFileName(each))]; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { names = []; }
                listed = (folder, names);
            }
            return names;
        }
    }

    static string LastNameOf(string path) => Path.GetFileName(path) is { Length: > 0 } name ? name : path;
    static string WithSeparator(string path) => Path.EndsInDirectorySeparator(path) ? path : path + Path.DirectorySeparatorChar;
}
