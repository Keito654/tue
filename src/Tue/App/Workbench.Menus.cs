namespace Tue.App;

sealed partial class Workbench
{
    public void AddMenu(string title, string mnemonic, params string?[] ids)
    {
        var menu = _menus.Find(m => m.Title == title);
        if (menu.Ids is null) _menus.Add(menu = (title, mnemonic, []));
        else menu.Ids.Add(null);
        menu.Ids.AddRange(ids);
        if (menu.Ids.Count > ids.Length) return;
        var index = _menus.Count - 1;
        Commands.Add($"menu.{mnemonic}", title, $"alt+{mnemonic}", Scope.App, () => _menuBar.OpenMenu(index));
    }

    void RegisterMenus()
    {
        AddMenu("ファイル(F)", "f", "file.new", "workspace.openFolder", null, "file.save", "file.saveAs", "file.encoding", null, "tab.close", "editor.quit");
        AddMenu("編集(E)", "e", "editor.undo", "editor.redo", null, "editor.cut", "editor.copy", "editor.paste", null, "search.find", "search.replace", "editor.goToLine", null, "editor.toggleComment", "editor.toggleBlockComment", "editor.moveLineUp", "editor.moveLineDown", "editor.deleteLine", "editor.insertLineBelow", "editor.joinLines", "editor.sortLinesAsc");
        AddMenu("選択(S)", "s", "editor.selectAll", "editor.goToMatchingBracket");
        AddMenu("表示(V)", "v", "command.palette", null, "sidebar.toggle", "tab.splitRight", "tab.splitDown", "focus.nextGroup", null, "fold.toggle", "fold.collapseAll", "fold.expandAll", "options.toggleWordWrap");
        AddMenu("オプション(O)", "o", "settings.open", "view.keybindings");
    }
}
