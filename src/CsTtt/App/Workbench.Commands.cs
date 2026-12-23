using CsTtt.Editing;
using CsTtt.Text;

namespace CsTtt.App;

sealed partial class Workbench
{
    /// <summary>Adds commands to a menu, after a separator when the menu has entries. Null adds a separator.</summary>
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

        App("file.new", "新しいファイル", "ctrl+n", () => OpenTab(new FileTab(Document.Untitled(Settings, Post), () => Settings.Editor)));
        App("workspace.openFolder", "フォルダを開く…", "ctrl+o", () => Prompt("フォルダを開く", Root, OpenFolder));
        App("file.save", "保存", "ctrl+s", () => { if (ActiveTab?.Document is { } document) Save(document); });
        App("file.saveAs", "名前を付けて保存…", "ctrl+k s", () => { if (ActiveTab?.Document is { IsReadOnly: false } document) SaveAs(document); });
        App("settings.open", "設定", "ctrl+k ,", OpenSettings);
        Global("editor.quit", "終了", "ctrl+q", Quit);

        Editor("editor.undo", "元に戻す", "ctrl+z", e => e.Undo());
        Editor("editor.redo", "やり直し", "ctrl+y", e => e.Redo());
        Editor("editor.cut", "切り取り", "ctrl+x", e => { Copy(e.TextToCopy); if (!e.Document.IsReadOnly) e.DeleteCopied(); });
        Editor("editor.copy", "コピー", "ctrl+c", e => Copy(e.TextToCopy));
        Editor("editor.paste", "貼り付け", "ctrl+v", e => e.Paste(Copied));
        InEditor("search.find", "検索", "ctrl+f", _ => Editors.Active.Find.Open(replace: false));
        InEditor("search.replace", "置換", "ctrl+r", _ => Editors.Active.Find.Open(replace: true));
        InEditor("search.findNext", "次を検索", "f3", _ => Editors.Active.Find.Step(1));
        InEditor("search.findPrev", "前を検索", "shift+f3", _ => Editors.Active.Find.Step(-1));
        InEditor("editor.goToLine", "行へ移動…", "ctrl+g", e => Prompt("行へ移動 (行[:列])", "", text =>
        {
            var parts = text.Split(':');
            if (int.TryParse(parts[0], out var line)) e.GoTo(new(line - 1, parts.Length > 1 && int.TryParse(parts[1], out var column) ? column - 1 : 0));
            else Error("行番号を入力してください");
        }));

        Editor("editor.selectAll", "すべて選択", "ctrl+a", e => e.SelectAll());
        Editor("editor.toggleComment", "行コメントの切り替え", "ctrl+/", e => e.ToggleComment());
        Editor("editor.moveLineUp", "行を上へ移動", "alt+up", e => e.Edit((b, s) => LineEdits.Move(b, s, -1)));
        Editor("editor.moveLineDown", "行を下へ移動", "alt+down", e => e.Edit((b, s) => LineEdits.Move(b, s, 1)));
        Editor("editor.deleteLine", "行を削除", "ctrl+k k", e => e.Edit(LineEdits.Delete));
        Editor("editor.insertLineBelow", "下に行を挿入", "ctrl+enter", e => e.Edit(LineEdits.InsertBelow));
        Editor("editor.joinLines", "行を結合", "ctrl+k j", e => e.Edit(LineEdits.Join));
        Editor("editor.sortLinesAsc", "行を並べ替え", "ctrl+k o", e => e.Edit(LineEdits.Sort));
        Editor("editor.goToMatchingBracket", "対応する括弧へ移動", "ctrl+k m", e => { if (LineEdits.MatchBracket(e.Document.Buffer, e.Caret) is var (_, other)) e.GoTo(other); });

        Editor("fold.toggle", "折りたたみの切り替え", "ctrl+k [", e => e.ToggleFold(e.Caret.Line));
        Editor("fold.collapseAll", "すべて折りたたむ", "ctrl+k 0", e => e.FoldAll());
        Editor("fold.expandAll", "すべて展開", "ctrl+k 9", e => e.UnfoldAll());

        Global("sidebar.toggle", "サイドバーの切り替え", "ctrl+b", () => ShowSidebar(!Sidebar.IsVisible));
        App("sidebar.focus", "サイドバーへ移動", "ctrl+0", () => { if (Sidebar.Current is { } panel) ShowPanel(panel); });
        App("tab.next", "次のタブ", "alt+.", () => StepTab(1));
        App("tab.prev", "前のタブ", "alt+,", () => StepTab(-1));
        App("tab.pin", "タブを固定", "ctrl+k enter", () => { if (ActiveTab is { } tab) { tab.IsPreview = false; Editors.Active.Redraw(); } });
        App("tab.close", "タブを閉じる", "ctrl+w", () => { if (ActiveTab is { } tab) Close(Editors.Active, tab); });
        App("tab.splitRight", "右に分割", null, () => SplitActive(sideBySide: true));
        App("tab.splitDown", "下に分割", null, () => SplitActive(sideBySide: false));
        Global("focus.nextGroup", "次の領域へ移動", "f6", () => FocusNextArea(1));
        Global("focus.prevGroup", "前の領域へ移動", "shift+f6", () => FocusNextArea(-1));
        foreach (var (name, title, dx, dy) in ((string, string, int, int)[])[("left", "左", -1, 0), ("right", "右", 1, 0), ("up", "上", 0, -1), ("down", "下", 0, 1)])
            App($"focus.editor{char.ToUpperInvariant(name[0])}{name[1..]}", $"{title}のペインへ移動", $"ctrl+k {name}", () =>
            {
                if (Editors.Neighbor(dx, dy) is not { } group) return;
                Editors.Active = group;
                Editors.FocusActive();
            });

        AddMenu("ファイル(F)", "f", "file.new", "workspace.openFolder", null, "file.save", "file.saveAs", null, "tab.close", "editor.quit");
        AddMenu("編集(E)", "e", "editor.undo", "editor.redo", null, "editor.cut", "editor.copy", "editor.paste", null, "search.find", "search.replace", "editor.goToLine", null, "editor.toggleComment", "editor.moveLineUp", "editor.moveLineDown", "editor.deleteLine", "editor.insertLineBelow", "editor.joinLines", "editor.sortLinesAsc");
        AddMenu("選択(S)", "s", "editor.selectAll", "editor.goToMatchingBracket");
        AddMenu("表示(V)", "v", "sidebar.toggle", "tab.splitRight", "tab.splitDown", "focus.nextGroup", null, "fold.toggle", "fold.collapseAll", "fold.expandAll");
        AddMenu("オプション(O)", "o", "settings.open");

        AddStatus(new(() => ActiveEditor?.Document.Highlighter.LanguageName ?? ""), left: false);
        AddStatus(new(() => ActiveEditor?.Document.Format is { } f ? f.NewLineName : ""), left: false);
        AddStatus(new(() => ActiveEditor?.Document.Format is { } f ? f.HasBom ? "UTF-8 BOM" : "UTF-8" : ""), left: false);
        AddStatus(new(() => ActiveEditor?.Document.Indentation is { } i ? i.UseTabs ? "Tabs" : $"Spaces: {i.Size}" : ""), left: false);
        AddStatus(new(() => ActiveEditor is { } e ? $"Ln {e.Caret.Line + 1}, Col {CharacterOf(e) + 1}" : "", () => Commands["editor.goToLine"].Execute(View)), left: false);
    }

    /// <summary>Counts what a reader sees as characters, so 𠮟 and が written with a combining mark are one each.</summary>
    static int CharacterOf(EditorView editor)
    {
        var line = editor.Document.Buffer[editor.Caret.Line];
        var count = 0;
        for (var at = 0; at < editor.Caret.Column; at = CellText.Next(line, at)) count++;
        return count;
    }

    void StepTab(int step)
    {
        var group = Editors.Active;
        if (group.Tabs.Count == 0) return;
        group.Select((group.Selected + step + group.Tabs.Count) % group.Tabs.Count);
        Editors.FocusActive();
    }

    // ---- Clipboard ----

    /// <summary>Copies to the system clipboard. The text is also kept here, for systems without one such as a bare SSH session.</summary>
    public void Copy(string text)
    {
        _copied = text;
        try { _app?.Terminal.Clipboard.TrySetText(text); }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    public string Copied
    {
        get
        {
            try { return _app?.Terminal.Clipboard.TryGetText(out var text) == true && text is { Length: > 0 } ? text.ReplaceLineEndings("\n") : _copied; }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { return _copied; }
        }
    }
}
