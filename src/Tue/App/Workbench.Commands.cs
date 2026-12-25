using Tue.Editing;
using Tue.Text;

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

    void RegisterCommands()
    {
        void App(string id, string title, string? keys, Action run) => Commands.Add(id, title, keys, Scope.App, run);
        void Global(string id, string title, string? keys, Action run) => Commands.Add(id, title, keys, Scope.Global, run);
        void Editor(string id, string title, string? keys, Action<EditorView> run) => Commands.Add(id, title, keys, Scope.Editor, () => { if (ActiveEditor is { } editor) run(editor); });
        void InEditor(string id, string title, string? keys, Action<EditorView> run) => Commands.Add(id, title, keys, Scope.App, () => { if (ActiveEditor is { } editor) run(editor); });

        App("file.new", "新しいファイル", "ctrl+n|cmd+n", () => OpenTab(new FileTab(Document.Untitled(Settings, Post), () => Settings.Editor)));
        App("file.save", "保存", "ctrl+s|cmd+s", () => { if (ActiveTab?.Document is { } document) Save(document); });
        App("file.saveAs", "名前を付けて保存…", "ctrl+shift+s|shift+cmd+s|ctrl+k shift+s", () => { if (ActiveTab?.Document is { IsReadOnly: false } document) SaveAs(document); });
        App("file.encoding", "文字コード…", null, ChangeEncoding);
        App("settings.open", "設定", "ctrl+,|cmd+,|ctrl+k ,", OpenSettings);
        App("view.keybindings", "キーの設定", "ctrl+k ctrl+s|ctrl+k y", OpenKeybindings);
        Global("editor.quit", "終了", "ctrl+q|cmd+q", Quit);
        App("workspace.openFolder", "フォルダを開く…", "ctrl+k ctrl+o|ctrl+o|cmd+o", () => Prompt("フォルダを開く", Root, OpenFolder));
        App("command.palette", "コマンドパレット", "ctrl+shift+p|f1|shift+cmd+p|ctrl+p", ShowCommandPalette);

        Editor("editor.undo", "元に戻す", "ctrl+z|cmd+z", e => e.Undo());
        Editor("editor.redo", "やり直し", "ctrl+y|ctrl+shift+z|shift+cmd+z", e => e.Redo());
        Editor("editor.cut", "切り取り", "ctrl+x|shift+delete|cmd+x", e => { Copy(e.TextToCopy); if (!e.Document.IsReadOnly) e.DeleteCopied(); });
        Editor("editor.copy", "コピー", "ctrl+c|ctrl+insert|cmd+c", e => Copy(e.TextToCopy));
        Editor("editor.paste", "貼り付け", "ctrl+v|shift+insert|cmd+v", e => e.Paste(Copied));
        InEditor("search.find", "検索", "ctrl+f|cmd+f", _ => Editors.Active.Find.Open(replace: false));
        InEditor("search.replace", "置換", "ctrl+h|alt+cmd+f|ctrl+r", _ => Editors.Active.Find.Open(replace: true));
        InEditor("search.findNext", "次を検索", "f3|cmd+g|ctrl+k g", _ => Editors.Active.Find.Step(1));
        InEditor("search.findPrev", "前を検索", "shift+f3|shift+cmd+g|ctrl+k shift+g", _ => Editors.Active.Find.Step(-1));
        void InFind(string id, string title, string keys, Action<FindBar> run) => Commands.Add(id, title, keys, Scope.Find, () => run(Editors.Active.Find));
        InFind("search.toggleCase", "大文字と小文字を区別する", "alt+c|alt+cmd+c", find => find.ToggleCase());
        InFind("search.toggleRegex", "正規表現を使う", "alt+r|alt+cmd+r", find => find.ToggleRegex());
        InFind("search.replaceOne", "1件を置換", "ctrl+shift+1|shift+cmd+1", find => find.ReplaceOne());
        InFind("search.replaceAll", "すべて置換", "ctrl+alt+enter|cmd+enter|alt+cmd+enter|alt+a", find => find.ReplaceAll());
        InEditor("editor.goToLine", "行へ移動…", "ctrl+g", e => Prompt("行へ移動 (行[:列])", "", text =>
        {
            var parts = text.Split(':');
            if (int.TryParse(parts[0], out var line)) e.GoToCharacter(line - 1, parts.Length > 1 && int.TryParse(parts[1], out var column) ? column - 1 : 0);
            else Error("行番号を入力してください");
        }));

        Editor("editor.selectAll", "すべて選択", "ctrl+a|cmd+a", e => e.SelectAll());
        Editor("editor.toggleComment", "行コメントの切り替え", "ctrl+/|cmd+/|ctrl+shift+/", e => e.Comment(CommentChange.Toggle));
        Editor("editor.toggleBlockComment", "ブロックコメントの切り替え", "shift+alt+a|ctrl+shift+a", e => e.ToggleBlockComment());
        Editor("editor.addLineComment", "行コメントの追加", "ctrl+k ctrl+c", e => e.Comment(CommentChange.Add));
        Editor("editor.removeLineComment", "行コメントの削除", "ctrl+k ctrl+u", e => e.Comment(CommentChange.Remove));
        Editor("editor.moveLineUp", "行を上へ移動", "alt+up", e => e.Edit((b, s) => LineEdits.Move(b, s, -1)));
        Editor("editor.moveLineDown", "行を下へ移動", "alt+down", e => e.Edit((b, s) => LineEdits.Move(b, s, 1)));
        Editor("editor.deleteLine", "行を削除", "ctrl+shift+k|shift+cmd+k|ctrl+k k", e => e.Edit(LineEdits.Delete));
        Editor("editor.insertLineBelow", "下に行を挿入", "ctrl+enter|cmd+enter", e => e.Edit(LineEdits.InsertBelow));
        Editor("editor.joinLines", "行を結合", "ctrl+k j", e => e.Edit(LineEdits.Join));
        Editor("editor.sortLinesAsc", "行を並べ替え", "ctrl+k o", e => e.Edit(LineEdits.Sort));
        Editor("editor.goToMatchingBracket", "対応する括弧へ移動", "ctrl+shift+\\|shift+cmd+\\|ctrl+k m", e => { if (LineEdits.MatchBracket(e.Document.Buffer, e.Caret) is var (_, other)) e.GoTo(other); });

        Editor("fold.toggle", "折りたたみの切り替え", "ctrl+k ctrl+l|ctrl+k [", e => e.ToggleFold(e.Caret.Line));
        Editor("fold.collapseAll", "すべて折りたたむ", "ctrl+k ctrl+0|ctrl+k 0", e => e.FoldAll());
        Editor("fold.expandAll", "すべて展開", "ctrl+k ctrl+j|ctrl+k 9", e => e.UnfoldAll());
        App("options.toggleWordWrap", "右端での折り返しの切り替え", "alt+z", () =>
        {
            Settings = Settings with { Editor = Settings.Editor with { WordWrap = !Settings.Editor.WordWrap } };
            foreach (var tab in Editors.Tabs) tab.Editor?.RefreshRows();
        });

        Global("sidebar.toggle", "サイドバーの切り替え", "ctrl+b|cmd+b", () => ShowSidebar(!Sidebar.IsVisible));
        App("sidebar.focus", "サイドバーへ移動", "pc:ctrl+0|cmd+0", () => { if (Sidebar.Current is { } panel) ShowPanel(panel); });
        App("tab.next", "次のタブ", "ctrl+pagedown|shift+cmd+]|alt+.", () => StepTab(1));
        App("tab.prev", "前のタブ", "ctrl+pageup|shift+cmd+[|alt+,", () => StepTab(-1));
        App("tab.pin", "タブを固定", "ctrl+k enter", () => { if (ActiveTab is { } tab) { tab.IsPreview = false; Editors.Active.Redraw(); } });
        App("tab.close", "タブを閉じる", "ctrl+w|ctrl+f4|cmd+w", () => { if (ActiveTab is { } tab) Close(Editors.Active, tab); else { Editors.Collapse(Editors.Active); Editors.FocusActive(); } });
        RegisterTabs();
        App("tab.splitRight", "右に分割", "ctrl+\\|cmd+\\", () => SplitActive(sideBySide: true));
        App("tab.splitDown", "下に分割", "ctrl+k ctrl+\\", () => SplitActive(sideBySide: false));
        Global("panel.toggle", "下のパネルの切り替え", "ctrl+j|cmd+j|ctrl+k b", () => ShowBottomPanel(!IsBottomPanelVisible));
        App("view.contextMenu", "メニューを表示", "shift+f10", ShowMenuOfFocus);
        Global("focus.nextGroup", "次の領域へ移動", "f6", () => FocusNextArea(1));
        Global("focus.prevGroup", "前の領域へ移動", "shift+f6", () => FocusNextArea(-1));
        foreach (var (name, title, dx, dy) in ((string, string, int, int)[])[("left", "左", -1, 0), ("right", "右", 1, 0), ("up", "上", 0, -1), ("down", "下", 0, 1)])
            App($"focus.editor{char.ToUpperInvariant(name[0])}{name[1..]}", $"{title}のペインへ移動", $"ctrl+k ctrl+{name}|ctrl+k {name}", () =>
            {
                if (Editors.Neighbor(dx, dy) is not { } group) return;
                Editors.Active = group;
                Editors.FocusActive();
            });

        AddMenu("ファイル(F)", "f", "file.new", "workspace.openFolder", null, "file.save", "file.saveAs", "file.encoding", null, "tab.close", "editor.quit");
        AddMenu("編集(E)", "e", "editor.undo", "editor.redo", null, "editor.cut", "editor.copy", "editor.paste", null, "search.find", "search.replace", "editor.goToLine", null, "editor.toggleComment", "editor.toggleBlockComment", "editor.moveLineUp", "editor.moveLineDown", "editor.deleteLine", "editor.insertLineBelow", "editor.joinLines", "editor.sortLinesAsc");
        AddMenu("選択(S)", "s", "editor.selectAll", "editor.goToMatchingBracket");
        AddMenu("表示(V)", "v", "command.palette", null, "sidebar.toggle", "tab.splitRight", "tab.splitDown", "focus.nextGroup", null, "fold.toggle", "fold.collapseAll", "fold.expandAll", "options.toggleWordWrap");
        AddMenu("オプション(O)", "o", "settings.open", "view.keybindings");

        AddStatus(new(() => ActiveEditor is { } e ? DescribeLanguage(e.Document) : "", () => LanguageClicked?.Invoke()), left: false);
        AddStatus(new(() => ActiveEditor?.Document.Format is { } f ? f.NewLineName : ""), left: false);
        AddStatus(new(() => ActiveEditor?.Document.Format.EncodingName ?? "", ChangeEncoding), left: false);
        AddStatus(new(() => ActiveEditor?.Document.Indentation is { } i ? i.UseTabs ? "Tabs" : $"Spaces: {i.Size}" : ""), left: false);
        AddStatus(new(() => ActiveEditor is { } e ? $"Ln {e.Caret.Line + 1}, Col {CharacterOf(e) + 1}" : "", () => Commands["editor.goToLine"].Run()), left: false);
    }

    void ShowCommandPalette() => new Picker(this, Picker.Among(
        [.. from command in Commands.Available
            where command.Id != "command.palette" && !command.Id.StartsWith("menu.", StringComparison.Ordinal)
            select new ListRow((command.Title, Palette.Text), ($"  {command.Id}", Palette.Muted))
            {
                Right = [(Commands.ShortcutOf(command.Id) ?? "", Palette.Muted)],
                Open = command.Run,
            }], start: ">")) { Text = "> ", Placeholder = "名前、ID、キーで絞り込み" }.Show();

    static int CharacterOf(EditorView editor)
    {
        var line = editor.Document.Buffer[editor.Caret.Line];
        var count = 0;
        for (var at = 0; at < editor.Caret.Column; at = CellText.Next(line, at)) count++;
        return count;
    }

    public void StepTab(int step)
    {
        var group = Editors.Active;
        if (group.Tabs.Count == 0) return;
        group.Select((group.Selected + step + group.Tabs.Count) % group.Tabs.Count);
        Editors.FocusActive();
    }

    public void Copy(string text) => Clipboard.Copy(_app, text);
    public string Copied => Clipboard.Text(_app);
}
