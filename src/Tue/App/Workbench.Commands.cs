using Tue.Editing;
using Tue.Settings;
using Tue.Text;

namespace Tue.App;

sealed partial class Workbench
{
    void RegisterCommands()
    {
        void App(string id, string title, string? keys, Action run) => Commands.Add(id, title, keys, Scope.App, run);
        void Global(string id, string title, string? keys, Action run) => Commands.Add(id, title, keys, Scope.Global, run);
        void Editor(string id, string title, string? keys, Action<EditorView> run) => Commands.Add(id, title, keys, Scope.Editor, () => { if (ActiveEditor is { } editor) run(editor); });
        void InEditor(string id, string title, string? keys, Action<EditorView> run) => Commands.Add(id, title, keys, Scope.App, () => { if (ActiveEditor is { } editor) run(editor); });

        App("file.new", "新しいファイル", "ctrl+n|cmd+n", () => OpenTab(new FileTab(Followed(Document.Untitled(Settings, Post)), () => Settings.Editor)));
        App("file.save", "保存", "ctrl+s|cmd+s", () => { if (ActiveTab?.Document is { } document) Save(document); else (ActiveTab as SettingsTab)?.Apply(); });
        App("file.saveAs", "名前を付けて保存…", "ctrl+shift+s|shift+cmd+s|ctrl+k shift+s", () => { if (ActiveTab?.Document is { IsReadOnly: false } document) SaveAs(document); });
        App("file.encoding", "文字コード…", null, ChangeEncoding);
        Global("editor.quit", "終了", "ctrl+q|cmd+q", Quit);
        RegisterNavigation();

        Editor("editor.undo", "元に戻す", "ctrl+z|cmd+z", e => e.Undo());
        Editor("editor.redo", "やり直し", "ctrl+y|ctrl+shift+z|shift+cmd+z", e => e.Redo());
        Editor("editor.cut", "切り取り", "ctrl+x|shift+delete|cmd+x", e => { Copy(e.Copied); e.Edit(LineEdits.Cut); });
        Editor("editor.copy", "コピー", "ctrl+c|ctrl+insert|cmd+c", e => Copy(e.Copied));
        Editor("editor.paste", "貼り付け", "ctrl+v|shift+insert|cmd+v", e => e.Paste(Copied));
        InEditor("search.find", "検索", "ctrl+f|cmd+f", _ => Editors.Active.Find.Open(replace: false));
        InEditor("search.replace", "置換", "ctrl+h|alt+cmd+f|ctrl+r", _ => Editors.Active.Find.Open(replace: true));
        InEditor("search.findNext", "次を検索", "f3|cmd+g|ctrl+k g", _ => Editors.Active.Find.Step(1));
        InEditor("search.findPrev", "前を検索", "shift+f3|shift+cmd+g|ctrl+k shift+g", _ => Editors.Active.Find.Step(-1));
        void InFind(string id, string title, string keys, Action<FindBar> run) => Commands.Add(id, title, keys, Scope.Find, () => run(Editors.Active.Find));
        InFind("search.toggleCase", "大文字と小文字を区別する", "alt+c|alt+cmd+c", find => find.ToggleCase());
        InFind("search.toggleWholeWord", "単語単位で検索する", "alt+w|alt+cmd+w", find => find.ToggleWholeWord());
        InFind("search.toggleRegex", "正規表現を使う", "alt+r|alt+cmd+r", find => find.ToggleRegex());
        InFind("search.replaceOne", "1件を置換", "ctrl+shift+1|shift+cmd+1", find => find.ReplaceOne());
        InFind("search.replaceAll", "すべて置換", "ctrl+alt+enter|cmd+enter|alt+cmd+enter|alt+a", find => find.ReplaceAll());

        Editor("editor.selectAll", "すべて選択", "ctrl+a|cmd+a", e => e.SelectAll());
        Editor("editor.toggleComment", "行コメントの切り替え", "ctrl+/|cmd+/|ctrl+shift+/", e => e.Comment(CommentChange.Toggle));
        Editor("editor.toggleBlockComment", "ブロックコメントの切り替え", "shift+alt+a|ctrl+shift+a", e => e.ToggleBlockComment());
        Editor("editor.addLineComment", "行コメントの追加", "ctrl+k ctrl+c", e => e.Comment(CommentChange.Add));
        Editor("editor.removeLineComment", "行コメントの削除", "ctrl+k ctrl+u", e => e.Comment(CommentChange.Remove));
        Editor("editor.moveLineUp", "行を上へ移動", "alt+up", e => e.Edit((b, s) => LineEdits.Move(b, s, -1)));
        Editor("editor.moveLineDown", "行を下へ移動", "alt+down", e => e.Edit((b, s) => LineEdits.Move(b, s, 1, e.LastLine)));
        Editor("editor.deleteLine", "行を削除", "ctrl+shift+k|shift+cmd+k|ctrl+k k", e => e.Edit(LineEdits.Delete));
        Editor("editor.insertLineBelow", "下に行を挿入", "ctrl+enter|cmd+enter", e => e.Edit((b, s) => LineEdits.InsertBelow(b, s, e.Document.Indentation, Settings.Editor.AutoIndent)));
        Editor("editor.joinLines", "行を結合", "ctrl+k j", e => e.Edit((b, s) => LineEdits.Join(b, s, e.LastLine)));
        Editor("editor.sortLinesAsc", "行を並べ替え", "ctrl+k o", e => e.Edit(LineEdits.Sort));
        Editor("editor.goToMatchingBracket", "対応する括弧へ移動", "ctrl+shift+\\|shift+cmd+\\|ctrl+k m", e => e.GoToBrackets());

        RegisterEditorCommands();
        Editor("view.scrollUp", "上へスクロール", null, e => e.ScrollBy(-1));
        Editor("view.scrollDown", "下へスクロール", null, e => e.ScrollBy(1));
        App("options.toggleWordWrap", "右端での折り返しの切り替え", "alt+z", () =>
        {
            var language = Settings.Editor.OwnerOfWordWrap(ActiveEditor?.Document.LanguageId);
            var isOn = Settings.Editor.WordWrapIn(language).IsOn;
            _wordWrap[language ?? ""] = (_wordWrap.TryGetValue(language ?? "", out var at) ? at.Saved : isOn, !isOn);
            Settings = Settings with { Editor = Settings.Editor.WithWordWrap(language, !isOn) };
            foreach (var tab in Editors.Tabs) tab.Editor?.RefreshRows();
        });

        Global("sidebar.toggle", "サイドバーの切り替え", "ctrl+b|cmd+b", () => ShowSidebar(!Sidebar.IsVisible));
        App("sidebar.focus", "サイドバーへ移動", "pc:ctrl+0|cmd+0", () => { if (Sidebar.Current is { } panel) ShowPanel(panel); });
        App("tab.next", "次のタブ", "ctrl+pagedown|shift+cmd+]|alt+.|ctrl+k ctrl+pagedown", () => StepTab(1));
        App("tab.prev", "前のタブ", "ctrl+pageup|shift+cmd+[|alt+,|ctrl+k ctrl+pageup", () => StepTab(-1));
        App("tab.pin", "タブを開いたままにする", "ctrl+k enter", () => { if (ActiveTab is { } tab) { tab.IsPreview = false; Editors.Active.Redraw(); } });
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

        RegisterMenus();

        AddStatus(new(() => ActiveEditor is { } e ? DescribeLanguage(e.Document) : "", () => LanguageClicked?.Invoke()), left: false);
        AddStatus(new(() => ActiveEditor?.Document.Format is { } f ? f.NewLineName : ""), left: false);
        AddStatus(new(() => ActiveEditor?.Document.Format.EncodingName ?? "", ChangeEncoding), left: false);
        AddStatus(new(() => ActiveEditor?.Document.Indentation is { } i ? i.UseTabs ? $"Tab Size: {i.Size}" : $"Spaces: {i.Size}" : ""), left: false);
        AddStatus(new(() => ActiveEditor is { } e ? $"Ln {e.VisibleCaret.Line + 1}, Col {CharacterOf(e) + 1}{(e.Selections.Count > 1 ? $" ({e.Selections.Count} カーソル)" : "")}" : "", () => Commands["editor.goToLine"].Run()), left: false);
    }

    static int CharacterOf(EditorView editor)
    {
        var caret = editor.VisibleCaret;
        var line = editor.Document.Buffer[caret.Line];
        var count = 0;
        for (var at = 0; at < caret.Column; at = CellText.Next(line, at)) count++;
        return count;
    }

    public void StepTab(int step)
    {
        var group = Editors.Active;
        if (group.Tabs.Count == 0) return;
        group.Select((group.Selected + step + group.Tabs.Count) % group.Tabs.Count);
        Editors.FocusActive();
    }

    public void Copy(CopiedText text) => Clipboard.Copy(_app, text);
    public string Copied => Clipboard.Text(_app);
}
