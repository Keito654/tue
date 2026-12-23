using System.IO.Enumeration;

namespace CsTtt.Files;

/// <summary>A file or folder in the tree. A folder has no children until it is opened for the first time.</summary>
public sealed class FileNode
{
    internal FileNode(FileNode? parent, string name, bool isFolder)
        => (Parent, Name, IsFolder, Depth) = (parent, name, isFolder, parent is null ? 0 : parent.Depth + 1);

    public FileNode? Parent { get; }
    /// <summary>The name in its folder. The root has its full path here.</summary>
    public string Name { get; internal set; }
    public bool IsFolder { get; }
    public int Depth { get; }
    public bool IsExpanded { get; internal set; }
    /// <summary>Why the folder could not be read, or null.</summary>
    public string? Error { get; internal set; }
    internal List<FileNode>? Children { get; set; }
    /// <summary>Time of the last change that <see cref="Children"/> includes.</summary>
    internal DateTime Stamp { get; set; }

    public string Path => Parent is null ? Name : System.IO.Path.Combine(Parent.Path, Name);
    /// <summary>The path from the root, with "/". Empty for the root.</summary>
    public string RelativePath => Parent is null ? "" : Parent.Parent is null ? Name : $"{Parent.RelativePath}/{Name}";
    /// <summary>The name to show. Terminals do not all join separate voicing marks, so this has them joined.</summary>
    public string Label => FileNames.Compose(Parent is null && System.IO.Path.GetFileName(Name) is { Length: > 0 } last ? last : Name);
}

/// <summary>The folders that were opened below one root, and the rows they make. Folders are read when they are opened.</summary>
public sealed class FileTree
{
    static readonly EnumerationOptions All = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    List<FileNode>? _rows;
    string _filter = "";

    public FileTree(string root)
    {
        Root = new FileNode(null, root, isFolder: true);
        Expand(Root);
    }

    public FileNode Root { get; }

    /// <summary>Says which nodes to leave out. Call <see cref="InvalidateRows"/> when its answers change.</summary>
    public Func<FileNode, bool> IsHidden { get; init; } = _ => false;

    /// <summary>Shows only names that contain this text, with the folders above them. Searches what was read so far.</summary>
    public string Filter
    {
        get => _filter;
        set => (_filter, _rows) = (FileNames.Fold(value), null);
    }

    public bool IsMatch(FileNode node) => node != Root && FileNames.Fold(node.Name).Contains(_filter, StringComparison.Ordinal);

    /// <summary>The visible nodes from top to bottom.</summary>
    public IReadOnlyList<FileNode> Rows => CurrentRows;

    List<FileNode> CurrentRows
    {
        get
        {
            if (_rows is not null) return _rows;
            _rows = [];
            if (_filter.Length > 0) AddMatching(Root); else AddExpanded(Root);
            return _rows;
        }
    }

    public void InvalidateRows() => _rows = null;

    void AddExpanded(FileNode node)
    {
        _rows!.Add(node);
        if (!node.IsExpanded) return;
        foreach (var child in node.Children!) if (!IsHidden(child)) AddExpanded(child);
    }

    bool AddMatching(FileNode node)
    {
        var at = _rows!.Count;
        _rows.Add(node);
        var found = IsMatch(node);
        foreach (var child in node.Children ?? []) if (!IsHidden(child)) found |= AddMatching(child);
        if (!found) _rows.RemoveAt(at);
        return found;
    }

    /// <summary>The row of a node, or of the closest folder above it that is visible. -1 when the node is gone.</summary>
    public int RowOf(FileNode node)
    {
        if (!Exists(node)) return -1;
        for (var at = node; at is not null; at = at.Parent) if (CurrentRows.IndexOf(at) is >= 0 and var row) return row;
        return -1;
    }

    static bool Exists(FileNode node) => node.Parent is not { } parent || parent.Children!.Contains(node) && Exists(parent);

    public void Expand(FileNode folder)
    {
        if (!folder.IsFolder) return;
        // A new permission does not change the time of the folder.
        if (folder.Children is null || folder.Error is not null || StampOf(folder) != folder.Stamp) Read(folder);
        folder.IsExpanded = true;
        _rows = null;
    }

    public void Collapse(FileNode folder)
    {
        folder.IsExpanded = false;
        _rows = null;
    }

    /// <summary>Reads folders again when something was added to or removed from them. What was open stays open.</summary>
    /// <param name="all">Reads every folder that was read before, also when it looks unchanged.</param>
    /// <returns>True when there was a difference.</returns>
    public bool Refresh(bool all = false)
    {
        if (!Refresh(Root, all)) return false;
        _rows = null;
        return true;
    }

    static bool Refresh(FileNode folder, bool all)
    {
        var changed = (all || StampOf(folder) != folder.Stamp) && Read(folder);
        foreach (var child in folder.Children!) if (child.Children is not null) changed |= Refresh(child, all);
        return changed;
    }

    /// <summary>Keeps a renamed folder open. Call after renaming and before <see cref="Refresh(bool)"/>.</summary>
    public void Rename(FileNode node, string name)
    {
        if (node.Parent is not null) node.Name = name;
    }

    /// <summary>Opens the folders above a path and returns its node, or null when the tree has no such file.</summary>
    public FileNode? Reveal(string path)
    {
        var names = Path.GetRelativePath(Root.Name, path).Split(Path.DirectorySeparatorChar);
        var node = Root;
        foreach (var name in names)
        {
            if (!node.IsFolder) return null;
            Expand(node);
            var child = Find(node, name);
            if (child is null) { Read(node); child = Find(node, name); }
            if (child is null) return null;
            node = child;
        }
        return node;

        static FileNode? Find(FileNode folder, string name) => folder.Children!.Find(c => c.Name == name) ?? folder.Children.Find(c => FileNames.Compose(c.Name) == FileNames.Compose(name));
    }

    static DateTime StampOf(FileNode folder)
    {
        try { return Directory.GetLastWriteTimeUtc(folder.Path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return DateTime.UnixEpoch; }
    }

    /// <returns>True when the folder has other files than last time.</returns>
    static bool Read(FileNode folder)
    {
        var (children, error) = (folder.Children, folder.Error);
        var known = new Dictionary<(string, bool), FileNode>();
        foreach (var child in folder.Children ?? []) known[(child.Name, child.IsFolder)] = child;
        // Taken before reading, so a change during the read is seen next time. File systems count time in steps
        // of up to two seconds, so a folder that changed just now may change again without a new time.
        var stamp = StampOf(folder);
        folder.Stamp = DateTime.UtcNow - stamp < TimeSpan.FromSeconds(2) ? default : stamp;
        try
        {
            var entries = new FileSystemEnumerable<(string Name, bool IsFolder)>(folder.Path, (ref FileSystemEntry e) => (e.FileName.ToString(), e.IsDirectory), All);
            folder.Children = [.. entries.Where(e => e.Name != ".git").OrderBy(e => !e.IsFolder).ThenBy(e => e.Name, StringComparer.Ordinal)
                .Select(e => known.GetValueOrDefault(e) ?? new FileNode(folder, e.Name, e.IsFolder))];
            folder.Error = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            folder.Children = [];
            folder.Error = e switch
            {
                UnauthorizedAccessException => "開く権限がありません",
                DirectoryNotFoundException => "フォルダがありません",
                _ => e.Message,
            };
        }
        return error != folder.Error || children is null || !folder.Children.SequenceEqual(children);
    }
}
