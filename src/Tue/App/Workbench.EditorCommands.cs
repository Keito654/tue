using Tue.Editing;
using Tue.Text;

namespace Tue.App;

sealed partial class Workbench
{
    /// <summary>Commands for the text that is edited, with the keys of VS Code.</summary>
    void RegisterEditorCommands()
    {
        void Editor(string id, string title, string? keys, Action<EditorView> run) => Commands.Add(id, title, keys, Scope.Editor, () => { if (ActiveEditor is { } editor) run(editor); });
        void Lines(string id, string title, string? keys, Func<TextBuffer, Selections, EditorView, Selections> edit) => Editor(id, title, keys, e => e.Edit((buffer, selections) => edit(buffer, selections, e)));
        bool MatchesCase() => Editors.Active.Find.MatchesCase;
        void TellUnlessAll(bool isAll)
        {
            if (!isAll) Info($"先頭の {EditorView.MostCarets:N0} 件だけを選びました。すべて変えるには置換{(Commands.ShortcutOf("search.replace") is { } keys ? $" ({keys}) " : "")}を使ってください");
        }

        Editor("multicursor.selectNext", "次の一致を選択に追加", "ctrl+d|cmd+d", e => e.SelectNext(MatchesCase()));
        Editor("multicursor.moveToNext", "選択を次の一致へ移動", "ctrl+k ctrl+d", e => e.SelectNext(MatchesCase(), movesLast: true));
        Editor("multicursor.selectAll", "一致をすべて選択", "ctrl+shift+l|ctrl+f2|shift+cmd+l|ctrl+k a", e => TellUnlessAll(e.SelectAll(MatchesCase())));
        Editor("multicursor.addCursorAbove", "カーソルを上に追加", "ctrl+alt+up|ctrl+shift+up", e => e.AddCarets(-1));
        Editor("multicursor.addCursorBelow", "カーソルを下に追加", "ctrl+alt+down|ctrl+shift+down", e => e.AddCarets(1));
        Editor("multicursor.undoCursor", "カーソルの操作を元に戻す", "pc:ctrl+u|cmd+u|ctrl+k shift+u", e => e.UndoSelection());
        Editor("editor.splitSelectionToLines", "選択した行の終わりにカーソルを追加", "shift+alt+i", e => e.SplitSelections());
        foreach (var (name, title, rows, cells) in ((string, string, int, int)[])[("Up", "上", -1, 0), ("Down", "下", 1, 0), ("Left", "左", 0, -1), ("Right", "右", 0, 1)])
            Editor($"editor.columnSelect{name}", $"矩形選択を{title}へ広げる", $"ctrl+shift+alt+{name.ToLowerInvariant()}", e => e.ExtendBox(rows, cells));
        Editor("editor.columnSelectPageUp", "矩形選択を1画面上へ広げる", "ctrl+shift+alt+pageup", e => e.ExtendBoxByPage(-1));
        Editor("editor.columnSelectPageDown", "矩形選択を1画面下へ広げる", "ctrl+shift+alt+pagedown", e => e.ExtendBoxByPage(1));
        Commands.Add("search.selectAllMatches", "一致をすべて選択してエディタへ移動", "alt+enter|ctrl+k a", Scope.Find, () => TellUnlessAll(Editors.Active.Find.SelectAll()));

        Lines("editor.copyLineUp", "行を上へコピー", "shift+alt+up", (b, s, _) => LineEdits.Copy(b, s, -1));
        Lines("editor.copyLineDown", "行を下へコピー", "shift+alt+down", (b, s, _) => LineEdits.Copy(b, s, 1));
        Lines("editor.insertLineAbove", "上に行を挿入", "ctrl+shift+enter|shift+cmd+enter", (b, s, e) => LineEdits.InsertAbove(b, s, e.Document.Indentation, Settings.Editor.AutoIndent));
        Editor("editor.selectLine", "行を選択", "ctrl+l|cmd+l", e => e.SelectLines());
        Lines("editor.indentLines", "行の字下げを増やす", "ctrl+]|cmd+]", (b, s, e) => LineEdits.Indent(b, s, e.Document.Indentation));
        Lines("editor.outdentLines", "行の字下げを減らす", "ctrl+[|cmd+[", (b, s, e) => LineEdits.Outdent(b, s, e.Document.Indentation));
        Lines("editor.trimTrailingWhitespace", "行末の空白を削除", "ctrl+k ctrl+x", (b, s, _) => LineEdits.TrimTrailingWhitespace(b, s));

        // Ghostty also sends these two for Command with Right and with Backspace.
        Editor("editor.goToLineEnd", "行末へ移動", "mac:ctrl+e", e => e.GoToLineEnd());
        Editor("editor.deleteToLineStart", "行頭まで削除", "mac:ctrl+u|cmd+backspace", e => e.DeleteToLineStart());
        Editor("editor.expandSelection", "選択範囲を広げる", "pc:shift+alt+right|mac:ctrl+shift+right", e => e.Expand(1));
        Editor("editor.shrinkSelection", "選択範囲を狭める", "pc:shift+alt+left|mac:ctrl+shift+left", e => e.Expand(-1));
        Editor("editor.setSelectionAnchor", "選択の起点を設定", "ctrl+k ctrl+b", e => { e.SetMark(); Info("選択の起点を設定しました"); });
        Editor("editor.selectToAnchor", "起点からカーソルまで選択", "ctrl+k ctrl+k", e => { if (!e.SelectFromMark()) Info("選択の起点がありません"); });
        Editor("view.scrollLineUp", "カーソルを動かさずに1行上へスクロール", "ctrl+up", e => e.ScrollRows(-1));
        Editor("view.scrollLineDown", "カーソルを動かさずに1行下へスクロール", "ctrl+down", e => e.ScrollRows(1));
        Editor("view.scrollPageUp", "カーソルを動かさずに1画面上へスクロール", "alt+pageup", e => e.ScrollPages(-1));
        Editor("view.scrollPageDown", "カーソルを動かさずに1画面下へスクロール", "alt+pagedown", e => e.ScrollPages(1));
        Editor("search.findNextSelection", "選択した語で次を検索", "ctrl+f3|cmd+f3|ctrl+k ctrl+g", _ => Editors.Active.Find.StepToSelected(1));
        Editor("search.findPrevSelection", "選択した語で前を検索", "ctrl+shift+f3|shift+cmd+f3|ctrl+k ctrl+shift+g", _ => Editors.Active.Find.StepToSelected(-1));
        void Folds(string id, string title, string keys, Action<FoldSet, IReadOnlyList<string>, IReadOnlyList<int>> change) => Editor(id, title, keys, e => e.ChangeFolds(change));
        void FoldsAt(string id, string title, string keys, Action<FoldSet, IReadOnlyList<string>, int> change) => Folds(id, title, keys, (folds, lines, at) => { foreach (var line in at) change(folds, lines, line); });
        FoldsAt("fold.toggle", "折りたたみの切り替え", "ctrl+k ctrl+l|ctrl+k [", (folds, lines, at) => folds.Toggle(lines, at));
        FoldsAt("fold.close", "折りたたむ", "ctrl+shift+[|alt+cmd+[", (folds, lines, at) => folds.Collapse(lines, at));
        FoldsAt("fold.open", "展開", "ctrl+shift+]|alt+cmd+]", (folds, lines, at) => folds.Expand(lines, at));
        FoldsAt("fold.toggleRecursively", "内側も含めて折りたたみを切り替え", "ctrl+k ctrl+shift+l", (folds, lines, at) => folds.Toggle(lines, at, withInner: true));
        FoldsAt("fold.closeRecursively", "内側も含めて折りたたむ", "ctrl+k ctrl+[", (folds, lines, at) => folds.SetWithInner(lines, at, isCollapsed: true));
        FoldsAt("fold.openRecursively", "内側も含めて展開", "ctrl+k ctrl+]", (folds, lines, at) => folds.SetWithInner(lines, at, isCollapsed: false));
        Folds("fold.collapseAll", "すべて折りたたむ", "ctrl+k ctrl+0|ctrl+k 0", (folds, lines, _) => folds.CollapseAll(lines));
        Folds("fold.expandAll", "すべて展開", "ctrl+k ctrl+j|ctrl+k 9", (folds, _, _) => folds.ExpandAll());
        for (var depth = 1; depth <= 7; depth++)
        {
            var level = depth;
            Folds($"fold.level{level}", $"{level} 段目を折りたたむ", $"ctrl+k ctrl+{level}|ctrl+k {level}", (folds, lines, at) => folds.CollapseDepth(lines, level, at));
        }

        Commands.Add("editor.goToLastEdit", "最後に編集した場所へ移動", "ctrl+k ctrl+q", Scope.App, GoToLastEdit);
    }

    /// <summary>The path, or the title of a file without one, and where the caret was after the edit.</summary>
    (string File, Position At)? _lastEdit;

    static string NameOf(Document document) => document.Path ?? document.Title;

    void GoToLastEdit()
    {
        if (_lastEdit is not var (file, at)) { Info("まだ編集していません"); return; }
        bool Shows(Tab? tab) => tab?.Editor?.Document is { IsReadOnly: false } document && NameOf(document) == file;
        Visit();
        if (Shows(ActiveTab)) { }
        else if (Editors.Groups.FirstOrDefault(group => group.Tabs.Any(Shows)) is { } group)
        {
            Editors.Active = group;
            OpenTab(group.Tabs.First(Shows));
        }
        else if (!File.Exists(file)) { Info("最後に編集したファイルは閉じられています"); return; }
        else if (OpenFile(file) is null) return;
        ActiveEditor!.GoTo(at);
        Editors.FocusActive();
        Visit(isJump: true);
    }
}
