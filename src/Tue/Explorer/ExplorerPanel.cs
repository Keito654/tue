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
    readonly InputBox _filter = new("名前で絞り込み");
    readonly DockRow _filterRow;
    FileTree _tree;
    GitStatus _status = new();
    FileNode? _moving;
    int _seen;
    bool _isAskingGit;
    bool _askGitAgain;

    public ExplorerPanel(Workbench workbench)
    {
        _workbench = workbench;
        _tree = NewTree();
        _list = new RowList { Count = () => _tree.Rows.Count, Draw = Draw, Pressed = OnPressed, DoubleClicked = OnDoubleClicked, Key = OnKey, Typed = OnTyped, Placeholder = () => "一致するファイルはありません" };
        _filter.Intercept = OnFilterKey;
        _filter.Edited += ApplyFilter;
        _filterRow = new DockRow(_filter, new Chip("✕", CloseFilter)) { IsVisible = false };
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
    }

    public string Id => "explorer";
    /// <remarks>Short, so that the changes have room next to it.</remarks>
    public string Title => "ファイル";
    public Icon? Icon => Icons.PanelExplorer;
    public Visual View { get; }
    public Visual FocusTarget => _filterRow.IsVisible ? _filter : _list;
    public IEnumerable<MenuItem> Menu => MenuOf(Current ?? _tree.Root);

    bool IsShown => _workbench.Sidebar.IsVisible && _workbench.Sidebar.Current == this;
    FileNode? Current => _list.Selected >= 0 && _list.Selected < _tree.Rows.Count ? _tree.Rows[_list.Selected] : null;

    FileTree NewTree() => new(_workbench.Root)
    {
        IsHidden = node => !_workbench.Settings.Explorer.ShowHidden && node.Name.StartsWith('.')
            || !_workbench.Settings.Explorer.ShowGitIgnored && _status.Of(node.RelativePath) == FileState.Ignored,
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
        AskGit();
    }

    bool Refresh(bool all = false)
    {
        var selected = Current;
        if (!_tree.Refresh(all)) return false;
        Reselect(selected);
        return true;
    }

    void Reload()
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
        var x = area.X + 1 + Math.Min(node.Depth * 2, area.Width / 2);
        if (node.IsFolder) buffer.Write(x, area.Y, node.IsExpanded || _tree.Filter.Length > 0 ? "⌄" : "›", style.WithForeground(Palette.Muted));
        var label = CellText.Fit(node.Label, area.Right - x - 2);
        buffer.Write(x + 2, area.Y, label, style.WithForeground(ColorOf(node)));
        if (node.Error is not { } error) return;
        x += 3 + CellText.Width(label, 4);
        buffer.Write(x, area.Y, CellText.Fit(error, area.Right - x), style.WithForeground(Palette.Danger));
    }

    Color ColorOf(FileNode node) => _status.Of(node.RelativePath) switch
    {
        FileState.Ignored => Palette.Muted,
        _ when !_workbench.Settings.Explorer.GitStatusColors => Palette.Text,
        FileState.Added => Palette.Success,
        FileState.Modified => Palette.Warning,
        FileState.Conflicted => Palette.Conflict,
        _ => Palette.Text,
    };

    bool OnKey(KeyEventArgs e)
    {
        if (e.Key == TerminalKey.Escape && _filterRow.IsVisible) { CloseFilter(); return true; }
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
            case " " when Current is { } node: Open(node); break;
            // Many terminals do not report Shift+Enter, and the menu has the only way to rename or delete by key.
            case "m" or "M" when Current is { } node: ShowMenu(node); break;
        }
    }

    void ShowMenu(FileNode node)
        => ContextMenu.Show(_list, MenuOf(node), _list.Bounds.X + 4, _list.Bounds.Y + _list.Selected - _list.Visible.Start.Value + 1);

    void Leave(FileNode node)
    {
        if (node is { IsFolder: true, IsExpanded: true } && _tree.Filter.Length == 0) Toggle(node);
        else if (node.Parent is { } parent) _list.Select(_tree.RowOf(parent));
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
        if (e.Button == TerminalMouseButton.Right) ContextMenu.Show(_list, MenuOf(node), e.UiX, e.UiY);
        else if (e.Button != TerminalMouseButton.Left || row < 0) return;
        else if (node.IsFolder) Toggle(node);
        else _workbench.OpenFile(node.Path, preview: true, focus: false);
    }

    void OnDoubleClicked(int row, PointerEventArgs e)
    {
        if (_tree.Rows[row] is { IsFolder: false } file) Open(file);
    }

    void OpenFilter()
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

    static MenuItem Item(string name, Action run, string shortcut = "") => new(name, run) { Shortcut = shortcut };

    IEnumerable<MenuItem> MenuOf(FileNode node)
    {
        var folder = node.IsFolder ? node : node.Parent!;
        yield return Item("新しいファイル…", () => Ask($"{folder.Label} に新しいファイルを作成", "", name =>
        {
            var path = Path.Combine(folder.Path, name);
            FileOperations.CreateFile(path);
            _workbench.NotifyFilesChanged();
            Reveal(path);
            _workbench.OpenFile(path);
        }));
        yield return Item("新しいフォルダ…", () => Ask($"{folder.Label} に新しいフォルダを作成", "", name =>
        {
            FileOperations.CreateFolder(Path.Combine(folder.Path, name));
            _workbench.NotifyFilesChanged();
            Reveal(Path.Combine(folder.Path, name));
        }));
        if (_moving is { } moving && _tree.RowOf(moving) >= 0 && folder != moving.Parent && !FileNames.IsSameOrUnder(folder.Path, moving.Path))
            yield return Item($"{CellText.Fit(moving.Label, 30)} をここに移動", () => _workbench.Post(() => Move(moving, folder)));
        if (node.Parent is { } parent)
        {
            yield return MenuItem.Separator();
            yield return Item("名前の変更…", () => Ask($"{node.Label} の名前を変更", node.Label, name =>
            {
                if (name == node.Label) return;
                var (from, to) = (node.Path, Path.TrimEndingDirectorySeparator(Path.GetFullPath(name, parent.Path)));
                if (FileNames.IsSame(from, to) && FileNames.Compose(Path.GetFileName(to)) == node.Label) return;
                FileOperations.Rename(from, to);
                if (Path.GetDirectoryName(to) is { } dir && FileNames.IsSame(dir, parent.Path)) _tree.Rename(node, Path.GetFileName(to));
                _workbench.OnPathRenamed(from, to);
                Reveal(to);
            }));
            yield return Item("移動", () =>
            {
                _moving = node;
                _workbench.Info($"移動先のフォルダのメニューで「ここに移動」を選んでください: {node.Label}");
            });
            yield return Item("複製", () => _workbench.Start(() => Task.FromResult(FileOperations.Duplicate(node.Path)), path =>
            {
                _workbench.NotifyFilesChanged();
                Reveal(path);
                _workbench.Info($"{Path.GetFileName(path)} を作成しました");
            }));
            yield return Item("削除…", () => AskToDelete(node));
        }
        yield return MenuItem.Separator();
        yield return Item("ファイルマネージャーで開く", () => _workbench.Start(async () => { await FileManager.OpenAsync(node.Path).ConfigureAwait(false); return true; }, _ => { }));
        yield return Item("パスをコピー", () => Copy(node.Path));
        yield return Item("相対パスをコピー", () => Copy(node.Parent is null ? "." : node.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
        yield return MenuItem.Separator();
        yield return Item("絞り込み", OpenFilter, "/");
        yield return Item("最新の状態に更新", Reload, "R");
        yield return _workbench.Commands.Entry("explorer.revealActiveFile");
    }

    void Move(FileNode node, FileNode folder)
    {
        var (from, to) = (node.Path, Path.Combine(folder.Path, node.Name));
        FileOperations.Rename(from, to);
        _workbench.OnPathRenamed(from, to);
        Reveal(to);
        _workbench.Info($"{node.Label} を {folder.Label} に移動しました");
    }

    void Copy(string path)
    {
        _workbench.Copy(path);
        _workbench.Info($"コピーしました: {path}");
    }

    void Ask(string title, string initial, Action<string> then) => _workbench.Prompt(title, initial, answer =>
    {
        try { then(answer); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { _workbench.Error(e.Message); }
    });

    void AskToDelete(FileNode node)
    {
        var path = node.Path;
        if (_workbench.Settings.Explorer.UseTrash)
            _workbench.Choose($"{node.Label} をゴミ箱に移しますか？", ("ゴミ箱に移す", () => Delete("ゴミ箱に移せません", "ゴミ箱に移しました", () => FileOperations.TrashAsync(path))));
        else
            _workbench.Choose($"{node.Label} を完全に削除しますか？ この操作は元に戻せません。", ("完全に削除", () => Delete("削除できません", "削除しました", () => Task.Run(() => FileOperations.Delete(path)))));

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
        if (node is null || !_tree.Rows.Contains(node)) return false;
        _list.Select(_tree.RowOf(node));
        return true;
    }

    public void RevealActiveFile()
    {
        if (_workbench.ActiveTab?.Document is not { IsReadOnly: false, Path: { } path }) { _workbench.Info("ファイルが開かれていません"); return; }
        _workbench.ShowSidebar(true);
        _workbench.Sidebar.Show(this);
        if (!Reveal(path)) _workbench.Info("このファイルはエクスプローラーに表示されていません");
    }
}
