using Tue.App;
using Tue.Editing;
using Tue.Files;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.Explorer;

sealed class ExplorerPanel : IPanel
{
    readonly Workbench _workbench;
    readonly RowList _list;
    readonly InputBox _filter;
    readonly VStack _filterRow;
    FileTree _tree;
    GitStatus _status = new();
    /// <summary>What was copied or cut here. It is not in the clipboard of the system, because terminals only pass on text.</summary>
    (string Path, bool IsCut)? _held;
    int _seen;
    bool _isAskingGit;
    bool _askGitAgain;
    string? _revealed;

    public ExplorerPanel(Workbench workbench)
    {
        _workbench = workbench;
        _tree = NewTree();
        _filter = new InputBox("名前で絞り込み") { HasPrompt = true, Actions = [new(() => Icons.Close, CloseFilter)] };
        _list = new RowList
        {
            Scope = Scope.Explorer, Count = () => _tree.Rows.Count, Draw = Draw, Pressed = OnPressed, DoubleClicked = OnDoubleClicked, Key = OnKey, Typed = OnTyped, Placeholder = () => "一致するファイルはありません",
            ShowsSelection = () => _list!.HasFocus || _filter.HasFocus, IsMarked = row => _tree.Rows[row] is { IsFolder: false } file && file.Path == ActivePath,
        };
        _filter.Intercept = OnFilterKey;
        _filter.Edited += ApplyFilter;
        _filterRow = new VStack(_filter, new Divider()) { IsVisible = false };
        View = new DockLayout(_filterRow, _list, null);
        _list.Select(0);
        workbench.RootChanged += () =>
        {
            (_tree, _status) = (NewTree(), new());
            CloseFilter();
            _list.Select(0);
            if (IsShown) AskGit();
        };
        workbench.SettingsChanged += () => Change(() => _tree.InvalidateRows());
        workbench.FilesChanged += () => { if (IsShown) OnShown(); };
        workbench.Tick += OnTick;
        workbench.ActiveEditorChanged += () => { _list.Redraw(); FollowActiveFile(); };
    }

    public string Id => "explorer";
    /// <remarks>Short, so that the changes have room next to it.</remarks>
    public string Title => "ファイル";
    public Icon? Icon => Icons.PanelExplorer;
    public Visual View { get; }
    public Visual FocusTarget => _filterRow.IsVisible ? _filter : _list;
    public IEnumerable<MenuItem> Menu
    {
        get
        {
            var node = Current ?? _tree.Root;
            return
            [
                _workbench.Commands.Entry("sidebar.search"), MenuItem.Separator(),
                Item("explorer.newFile", () => NewFile(node)), Item("explorer.newFolder", () => NewFolder(node)), Item("explorer.refresh", Reload, "R"), MenuItem.Separator(),
                Item("explorer.collapseAll", CollapseAll), Item("explorer.find", OpenFilter, "/"), _workbench.Commands.Entry("explorer.revealActiveFile"),
            ];
        }
    }

    bool IsShown => _workbench.Sidebar.IsVisible && _workbench.Sidebar.Current == this;
    string? ActivePath => _workbench.ActiveTab?.Document?.Path;
    FileNode? Current => _list.Selected >= 0 && _list.Selected < _tree.Rows.Count ? _tree.Rows[_list.Selected] : null;

    FileTree NewTree() => new(_workbench.Root)
    {
        IsHidden = node => !_workbench.Settings.Explorer.ShowHidden && node.Name.StartsWith('.')
            || !_workbench.Settings.Explorer.ShowGitIgnored && _status.Of(node.RelativePath) == FileState.Ignored,
        JoinsFolders = () => _workbench.Settings.Explorer.CompactFolders,
    };

    void Change(Action change)
    {
        var selected = Current;
        change();
        Reselect(selected);
    }

    void Reselect(FileNode? node) => _list.Select(node is not null && _tree.RowOf(node) is >= 0 and var row ? row : _list.Selected, reveal: false);

    public void OnShown()
    {
        Refresh();
        FollowActiveFile();
        AskGit();
    }

    bool Refresh(bool all = false)
    {
        var selected = Current;
        if (!_tree.Refresh(all)) return false;
        Reselect(selected);
        return true;
    }

    public void Reload()
    {
        Refresh(all: true);
        AskGit();
    }

    void OnTick()
    {
        if (!IsShown) return;
        var seen = new HashCode();
        if (_status.GitFolder is { } git)
        {
            seen.Add(File.GetLastWriteTimeUtc(Path.Combine(git, "index")));
            seen.Add(File.GetLastWriteTimeUtc(Path.Combine(git, "HEAD")));
        }
        var (start, count) = _list.Visible.GetOffsetAndLength(_tree.Rows.Count);
        foreach (var node in _tree.Rows.Skip(start).Take(count)) seen.Add(File.GetLastWriteTimeUtc(node.Path));
        if (Refresh() | _seen != (_seen = seen.ToHashCode())) AskGit();
    }

    void AskGit()
    {
        _askGitAgain = _isAskingGit;
        if (_isAskingGit) return;
        _isAskingGit = true;
        var root = _workbench.Root;
        _workbench.Start(() => GitStatus.ReadAsync(root), status =>
        {
            _isAskingGit = false;
            if (root == _workbench.Root) Change(() => { _status = status; _tree.InvalidateRows(); });
            if (_askGitAgain) AskGit();
        });
    }

    void Draw(CellBuffer buffer, int row, Rectangle area, Style style)
    {
        var node = _tree.Rows[row];
        var x = area.X + IndentOf(node, area.Width);
        if (node.IsFolder) buffer.Write(x, area.Y, node.IsExpanded || _tree.Filter.Length > 0 ? Icons.ChevronDown : Icons.ChevronRight, style);
        x = area.X + LabelStart(node, area.Width);
        var color = ColorOf(node);
        if (IconOf(node) is { } icon) buffer.Write(x - 2, area.Y, icon.Glyph, Palette.Tint(style, color == Palette.Muted ? color : icon.Color));
        var label = CellText.Fit(string.Join('/', _tree.FoldersOf(node).Select(each => each.Label)), area.Right - x);
        buffer.Write(x, area.Y, label, Palette.Tint(style, color));
        if (node.Error is not { } error) return;
        x += 1 + CellText.Width(label, 4);
        buffer.Write(x, area.Y, CellText.Fit(error, area.Right - x), Palette.Tint(style, Palette.Danger));
    }

    bool HasFolderIcons => _workbench.Settings.Explorer.FolderIcons;

    FileIcon? IconOf(FileNode node) => !node.IsFolder ? Icons.OfFile(node.Name) : HasFolderIcons && node.Parent is not null ? Icons.OfFolder(node.Name, node.IsExpanded) : null;

    int IndentOf(FileNode node, int width) => Math.Min(_tree.DepthOf(node) * 2, width / 2);

    /// <summary>Files begin below the arrows of the folders beside them. With icons on both, the icons stand below each other.</summary>
    int LabelStart(FileNode node, int width)
        => IndentOf(node, width) + (node.IsFolder || (HasFolderIcons && Icons.OfFile(node.Name) is not null) ? 2 : 0) + (IconOf(node) is null ? 0 : 2);

    Tone ColorOf(FileNode node)
    {
        var state = _status.Of(node.RelativePath);
        if (state == FileState.Ignored || node.Name is ".git" or ".jj" || _held == (node.Path, true)) return Palette.Muted;
        var settings = _workbench.Settings.Explorer;
        return settings.GitStatusColors ? Palette.Of(state, settings.DimStagedGitColors) : Palette.Text;
    }

    /// <summary>The folder at a cell of a row, which can hold several.</summary>
    FileNode NodeAt(FileNode row, int x)
    {
        var end = LabelStart(row, _list.RowWidth);
        var folders = _tree.FoldersOf(row);
        // Before the first one there is the arrow, which belongs to the whole row.
        if (x < end) return row;
        foreach (var folder in folders)
        {
            end += CellText.Width(folder.Label, 4) + 1;
            if (x < end) return folder;
        }
        return row;
    }

    bool OnKey(KeyEventArgs e)
    {
        if (e.Key == TerminalKey.Escape && _filterRow.IsVisible) { CloseFilter(); return true; }
        if (e.Key == TerminalKey.Escape && _held is { IsCut: true }) { Hold(null); return true; }
        if (Current is not { } node) return false;
        switch (e.Key)
        {
            case TerminalKey.Left: Leave(node); return true;
            case TerminalKey.Right: Enter(node); return true;
            case TerminalKey.Enter when e.Modifiers.HasFlag(TerminalModifiers.Shift): ShowMenu(node); return true;
            case TerminalKey.Enter: Open(node); return true;
            default: return false;
        }
    }

    void OnTyped(string text)
    {
        switch (text)
        {
            // A Japanese IME that is on types one of the other two with the same key.
            case "/" or "／" or "・": OpenFilter(); break;
            case "r" or "R": Reload(); break;
            case "k": _list.Move(TerminalKey.Up); break;
            case "j": _list.Move(TerminalKey.Down); break;
            case "h" when Current is { } node: Leave(node); break;
            case "l" when Current is { } node: Enter(node); break;
            case " " when Current is { IsFolder: false } file: _workbench.OpenFile(file.Path, preview: true, focus: false); break;
            case " " when Current is { } folder: Open(folder); break;
            // Many terminals do not report Shift+Enter, and the menu has the only way to rename or delete by key.
            case "m" or "M" when Current is { } node: ShowMenu(node); break;
        }
    }

    void ShowMenu(FileNode node)
        => ContextMenu.Show(_list, MenuOf(node), _list.Bounds.X + 4, _list.Bounds.Y + _list.Selected - _list.Visible.Start.Value + 1);

    void Leave(FileNode node)
    {
        if (node is { IsFolder: true, IsExpanded: true } && _tree.Filter.Length == 0) Toggle(node);
        else if (_tree.FoldersOf(node)[0].Parent is { } parent) _list.Select(_tree.RowOf(parent));
    }

    void Enter(FileNode node)
    {
        if (!node.IsFolder) return;
        if (!node.IsExpanded) Toggle(node);
        else if (_list.Selected + 1 < _tree.Rows.Count && _tree.Rows[_list.Selected + 1].Parent == node) _list.Move(TerminalKey.Down);
    }

    void Toggle(FileNode folder)
    {
        Change(() => { if (folder.IsExpanded) _tree.Collapse(folder); else _tree.Expand(folder); });
        if (folder is { IsExpanded: true, Error: { } error }) _workbench.Error($"{folder.Label}: {error}");
    }

    void Open(FileNode node)
    {
        if (!node.IsFolder) _workbench.OpenFile(node.Path);
        else if (_tree.Filter.Length == 0) Toggle(node);
        else
        {
            CloseFilter();
            Change(() => _tree.Expand(node));
        }
    }

    void OnPressed(int row, PointerEventArgs e)
    {
        var node = row < 0 ? _tree.Root : _tree.Rows[row];
        if (e.Button == TerminalMouseButton.Right) ContextMenu.Show(_list, MenuOf(row < 0 ? node : NodeAt(node, e.LocalX)), e.UiX, e.UiY);
        else if (e.Button != TerminalMouseButton.Left || row < 0) return;
        else if (node.IsFolder) Toggle(node);
        else _workbench.OpenFile(node.Path, preview: true, focus: _workbench.Settings.Editor.FocusOnOpen);
    }

    void OnDoubleClicked(int row, PointerEventArgs e)
    {
        if (_tree.Rows[row] is { IsFolder: false } file) Open(file);
    }

    public void OpenFilter()
    {
        _filterRow.IsVisible = true;
        _workbench.Focus(_filter);
        _filter.SelectAll();
    }

    void CloseFilter()
    {
        if (_filter.HasFocus) _workbench.Focus(_list);
        _filterRow.IsVisible = false;
        _filter.SetText("");
        Change(() => _tree.Filter = "");
        _list.Select(_list.Selected);
    }

    void ApplyFilter()
    {
        Change(() => _tree.Filter = _filter.Value);
        if (_filter.Value.Length > 0 && Current is { } node && !_tree.IsMatch(node)) SelectMatch(0, 1);
    }

    void SelectMatch(int row, int step)
    {
        for (; row >= 0 && row < _tree.Rows.Count; row += step)
            if (_tree.IsMatch(_tree.Rows[row])) { _list.Select(row); return; }
    }

    bool OnFilterKey(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case TerminalKey.Escape: CloseFilter(); return true;
            case TerminalKey.Up: SelectMatch(_list.Selected - 1, -1); return true;
            case TerminalKey.Down: SelectMatch(_list.Selected + 1, 1); return true;
            case TerminalKey.Tab: _workbench.Focus(_list); return true;
            case TerminalKey.Enter: if (Current is { } node) Open(node); return true;
            default: return _list.Move(e.Key);
        }
    }

    MenuItem Item(string id, Action run, string? shortcut = null, bool isEnabled = true)
        => new(_workbench.Commands[id].Title, run) { Shortcut = shortcut ?? _workbench.Commands.ShortcutOf(id) ?? "", IsEnabled = isEnabled };

    static FileNode FolderOf(FileNode node) => node.IsFolder ? node : node.Parent!;

    IEnumerable<MenuItem> MenuOf(FileNode node)
    {
        var folder = FolderOf(node);
        yield return new("開く", () => Open(node));
        yield return Item("explorer.openToSide", () => OpenToSide(node), isEnabled: !node.IsFolder);
        yield return MenuItem.Separator();
        yield return Item("explorer.newFile", () => NewFile(folder));
        yield return Item("explorer.newFolder", () => NewFolder(folder));
        yield return MenuItem.Separator();
        yield return Item("explorer.cut", () => Cut(node), isEnabled: node.Parent is not null);
        yield return Item("explorer.copy", () => Copy(node), isEnabled: node.Parent is not null);
        yield return Item("explorer.paste", () => Paste(node), isEnabled: _held is { } held && (!held.IsCut || !FileNames.IsSameOrUnder(folder.Path, held.Path) && !FileNames.IsSame(folder.Path, Path.GetDirectoryName(held.Path)!)));
        yield return MenuItem.Separator();
        yield return Item("explorer.copyAbsolutePath", () => CopyPath(node));
        yield return Item("explorer.copyRelativePath", () => CopyRelativePath(node));
        yield return MenuItem.Separator();
        yield return Item("explorer.reveal", () => ShowInFileManager(node));
        yield return MenuItem.Separator();
        if (node.Parent is not null)
        {
            yield return Item("explorer.rename", () => Rename(node));
            yield return Item("explorer.duplicate", () => Duplicate(node));
            yield return Item("explorer.delete", () => Delete(node));
            yield return MenuItem.Separator();
        }
        yield return Item("explorer.find", OpenFilter, "/");
        yield return Item("explorer.refresh", Reload, "R");
        yield return Item("explorer.collapseAll", CollapseAll);
        yield return _workbench.Commands.Entry("explorer.revealActiveFile");
    }

    /// <summary>Commands work on the selected row. A menu that was opened with the mouse can be about another folder of it.</summary>
    public Action OnCurrent(Action<FileNode> run) => () => { if (Current is { } node) run(node); };

    public void OpenToSide(FileNode node)
    {
        if (!node.IsFolder && _workbench.TurnToSide()) _workbench.OpenFile(node.Path);
    }

    public void NewFile(FileNode node) => Ask($"{FolderOf(node).Label} に新しいファイルを作成", "", name =>
    {
        var path = Path.Combine(FolderOf(node).Path, name);
        FileOperations.CreateFile(path);
        _workbench.NotifyFilesChanged();
        Reveal(path);
        _workbench.OpenFile(path);
    });

    public void NewFolder(FileNode node) => Ask($"{FolderOf(node).Label} に新しいフォルダを作成", "", name =>
    {
        var path = Path.Combine(FolderOf(node).Path, name);
        FileOperations.CreateFolder(path);
        _workbench.NotifyFilesChanged();
        Reveal(path);
    });

    public void Rename(FileNode node)
    {
        if (node.Parent is not { } parent) return;
        Ask($"{node.Label} の名前を変更", node.Label, name =>
        {
            if (name == node.Label) return;
            var (from, to) = (node.Path, Path.TrimEndingDirectorySeparator(Path.GetFullPath(name, parent.Path)));
            if (FileNames.IsSame(from, to) && FileNames.Compose(Path.GetFileName(to)) == node.Label) return;
            FileOperations.Rename(from, to);
            if (Path.GetDirectoryName(to) is { } dir && FileNames.IsSame(dir, parent.Path)) _tree.Rename(node, Path.GetFileName(to));
            _workbench.OnPathRenamed(from, to);
            Reveal(to);
        });
    }

    public void Duplicate(FileNode node)
    {
        if (node.Parent is { } parent) CopyInto(node.Path, parent.Path);
    }

    void CopyInto(string path, string folder) => _workbench.Start(() => Task.FromResult(FileOperations.CopyInto(path, folder)), copy =>
    {
        _workbench.NotifyFilesChanged();
        Reveal(copy);
        _workbench.Info($"{Path.GetFileName(copy)} を作成しました");
    });

    public void Copy(FileNode node)
    {
        if (node.Parent is null) return;
        Hold((node.Path, false));
        _workbench.Info($"コピーしました: {node.Label}");
    }

    public void Cut(FileNode node)
    {
        if (node.Parent is null) return;
        Hold((node.Path, true));
        _workbench.Info($"切り取りました: {node.Label}");
    }

    void Hold((string Path, bool IsCut)? held)
    {
        _held = held;
        _list.Redraw();
    }

    public void Paste(FileNode node)
    {
        if (_held is not var (path, isCut)) { _workbench.Info("貼り付けるファイルがありません。先にエクスプローラーでコピーするか切り取ってください"); return; }
        // On the copied folder itself, the copy lands next to it, as in VS Code.
        var folder = node.Parent is { } parent && (!node.IsFolder || FileNames.IsSame(node.Path, path)) ? parent : node;
        if (isCut) _workbench.Post(() => Move(path, folder));
        else CopyInto(path, folder.Path);
    }

    public void ShowInFileManager(FileNode node) => _workbench.Start(async () => { await FileManager.OpenAsync(node.Path).ConfigureAwait(false); return true; }, _ => { });
    public void CopyPath(FileNode node) => CopyText(node.Path);
    public void CopyRelativePath(FileNode node) => CopyText(node.Parent is null ? "." : node.RelativePath.Replace('/', Path.DirectorySeparatorChar));
    public void CollapseAll() => Change(_tree.CollapseAll);

    void Move(string from, FileNode folder)
    {
        var to = Path.Combine(folder.Path, Path.GetFileName(from));
        if (!FileNames.IsSame(from, to))
        {
            FileOperations.Rename(from, to);
            _workbench.OnPathRenamed(from, to);
            Reveal(to);
            _workbench.Info($"{Path.GetFileName(to)} を {folder.Label} に移動しました");
        }
        Hold(null);
    }

    void CopyText(string path)
    {
        _workbench.Copy(path);
        _workbench.Info($"コピーしました: {path}");
    }

    void Ask(string title, string initial, Action<string> then) => _workbench.Prompt(title, initial, answer =>
    {
        try { then(answer); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { _workbench.Error(e.Message); }
    });

    public void Delete(FileNode node) => Delete(node, _workbench.Settings.Explorer.UseTrash);
    public void DeletePermanently(FileNode node) => Delete(node, toTrash: false);

    void Delete(FileNode node, bool toTrash)
    {
        if (node.Parent is null) return;
        var path = node.Path;
        if (toTrash)
            _workbench.Choose($"{node.Label} をゴミ箱に移しますか？", ("ゴミ箱に移す(M)", () => Delete("ゴミ箱に移せません", "ゴミ箱に移しました", () => FileOperations.TrashAsync(path))));
        else
            _workbench.Choose($"{node.Label} を完全に削除しますか？ この操作は元に戻せません。", ("完全に削除(D)", () => Delete("削除できません", "削除しました", () => Task.Run(() => FileOperations.Delete(path)))));

        void Delete(string failure, string success, Func<Task> delete) => _workbench.Start(async () =>
        {
            try { await delete().ConfigureAwait(false); return null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; }
        }, error =>
        {
            if (error is null) _workbench.OnPathDeleted(path); else _workbench.NotifyFilesChanged();
            if (error is null) _workbench.Info($"{node.Label} を{success}"); else _workbench.Error($"{node.Label} を{failure}: {error}");
        });
    }

    bool Reveal(string path)
    {
        if (_filterRow.IsVisible) CloseFilter();
        FileNode? node = null;
        Change(() => node = _tree.Reveal(path));
        if (node is null || !_tree.Shows(node)) return false;
        _list.Select(_tree.RowOf(node));
        return true;
    }

    /// <summary>Selects the file in the editor once each time another one comes there, so that the selection stays free to move.</summary>
    void FollowActiveFile()
    {
        if (!_workbench.Settings.Explorer.AutoReveal || !IsShown || _filterRow.IsVisible || ActivePath == _revealed) return;
        _revealed = ActivePath;
        if (_workbench.ActiveTab?.Document is { IsReadOnly: false, Path: { } path }) Reveal(path);
    }

    public void RevealActiveFile()
    {
        if (_workbench.ActiveTab?.Document is not { IsReadOnly: false, Path: { } path }) { _workbench.Info("ファイルが開かれていません"); return; }
        _workbench.ShowSidebar(true);
        _workbench.Sidebar.Show(this);
        if (!Reveal(path)) _workbench.Info("このファイルはエクスプローラーに表示されていません");
    }
}
