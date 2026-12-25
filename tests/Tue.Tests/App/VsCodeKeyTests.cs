using Tue.App;

namespace Tue.Tests.App;

/// <summary>Compares the default keys with those of VS Code. A new command needs a row in <see cref="Same"/>, and a reason for every key that differs.</summary>
[TestClass]
public class VsCodeKeyTests
{
    /// <summary>The commands of VS Code, and what does the same here.</summary>
    static readonly (string VsCode, string Tue)[] Same =
    [
        ("workbench.action.files.newUntitledFile", "file.new"),
        ("workbench.action.files.openFolder", "workspace.openFolder"),
        ("workbench.action.files.openFileFolder", "workspace.openFolder"),
        ("workbench.action.files.save", "file.save"),
        ("workbench.action.files.saveAs", "file.saveAs"),
        ("workbench.action.openSettings", "settings.open"),
        ("workbench.action.selectTheme", "theme.switch"),
        ("workbench.action.openGlobalKeybindings", "view.keybindings"),
        ("workbench.action.quit", "editor.quit"),
        ("workbench.action.showCommands", "command.palette"),
        ("undo", "editor.undo"),
        ("redo", "editor.redo"),
        ("editor.action.clipboardCutAction", "editor.cut"),
        ("editor.action.clipboardCopyAction", "editor.copy"),
        ("editor.action.clipboardPasteAction", "editor.paste"),
        ("actions.find", "search.find"),
        ("editor.action.startFindReplaceAction", "search.replace"),
        ("editor.action.smartSelect.expand", "editor.expandSelection"),
        ("editor.action.smartSelect.shrink", "editor.shrinkSelection"),
        ("editor.action.setSelectionAnchor", "editor.setSelectionAnchor"),
        ("editor.action.selectFromAnchorToCursor", "editor.selectToAnchor"),
        ("workbench.action.navigateToLastEditLocation", "editor.goToLastEdit"),
        ("scrollLineUp", "view.scrollLineUp"),
        ("scrollLineDown", "view.scrollLineDown"),
        ("scrollPageUp", "view.scrollPageUp"),
        ("scrollPageDown", "view.scrollPageDown"),
        ("editor.action.nextSelectionMatchFindAction", "search.findNextSelection"),
        ("editor.action.previousSelectionMatchFindAction", "search.findPrevSelection"),
        ("editor.action.nextMatchFindAction", "search.findNext"),
        ("editor.action.previousMatchFindAction", "search.findPrev"),
        ("toggleFindCaseSensitive", "search.toggleCase"),
        ("toggleFindRegex", "search.toggleRegex"),
        ("editor.action.replaceOne", "search.replaceOne"),
        ("editor.action.replaceAll", "search.replaceAll"),
        ("workbench.action.gotoLine", "editor.goToLine"),
        ("editor.action.selectAll", "editor.selectAll"),
        ("editor.action.commentLine", "editor.toggleComment"),
        ("editor.action.blockComment", "editor.toggleBlockComment"),
        ("editor.action.addCommentLine", "editor.addLineComment"),
        ("editor.action.removeCommentLine", "editor.removeLineComment"),
        ("editor.action.moveLinesUpAction", "editor.moveLineUp"),
        ("editor.action.moveLinesDownAction", "editor.moveLineDown"),
        ("editor.action.deleteLines", "editor.deleteLine"),
        ("editor.action.insertLineAfter", "editor.insertLineBelow"),
        ("editor.action.copyLinesUpAction", "editor.copyLineUp"),
        ("editor.action.copyLinesDownAction", "editor.copyLineDown"),
        ("editor.action.insertLineBefore", "editor.insertLineAbove"),
        ("expandLineSelection", "editor.selectLine"),
        ("editor.action.indentLines", "editor.indentLines"),
        ("editor.action.outdentLines", "editor.outdentLines"),
        ("editor.action.trimTrailingWhitespace", "editor.trimTrailingWhitespace"),
        ("editor.action.joinLines", "editor.joinLines"),
        ("editor.action.jumpToBracket", "editor.goToMatchingBracket"),
        ("editor.action.addSelectionToNextFindMatch", "multicursor.selectNext"),
        ("editor.action.moveSelectionToNextFindMatch", "multicursor.moveToNext"),
        ("editor.action.selectHighlights", "multicursor.selectAll"),
        ("editor.action.changeAll", "multicursor.selectAll"),
        ("editor.action.insertCursorAbove", "multicursor.addCursorAbove"),
        ("editor.action.insertCursorBelow", "multicursor.addCursorBelow"),
        ("cursorUndo", "multicursor.undoCursor"),
        ("cursorLineEnd", "editor.goToLineEnd"),
        ("deleteAllLeft", "editor.deleteToLineStart"),
        ("editor.action.insertCursorAtEndOfEachLineSelected", "editor.splitSelectionToLines"),
        ("editor.action.selectAllMatches", "search.selectAllMatches"),
        ("cursorColumnSelectUp", "editor.columnSelectUp"),
        ("cursorColumnSelectDown", "editor.columnSelectDown"),
        ("cursorColumnSelectLeft", "editor.columnSelectLeft"),
        ("cursorColumnSelectRight", "editor.columnSelectRight"),
        ("cursorColumnSelectPageUp", "editor.columnSelectPageUp"),
        ("cursorColumnSelectPageDown", "editor.columnSelectPageDown"),
        ("editor.toggleFold", "fold.toggle"),
        ("editor.fold", "fold.close"),
        ("editor.unfold", "fold.open"),
        ("editor.toggleFoldRecursively", "fold.toggleRecursively"),
        ("editor.foldRecursively", "fold.closeRecursively"),
        ("editor.unfoldRecursively", "fold.openRecursively"),
        ("editor.foldLevel1", "fold.level1"),
        ("editor.foldLevel2", "fold.level2"),
        ("editor.foldLevel3", "fold.level3"),
        ("editor.foldLevel4", "fold.level4"),
        ("editor.foldLevel5", "fold.level5"),
        ("editor.foldLevel6", "fold.level6"),
        ("editor.foldLevel7", "fold.level7"),
        ("editor.foldAll", "fold.collapseAll"),
        ("editor.unfoldAll", "fold.expandAll"),
        ("editor.action.toggleWordWrap", "options.toggleWordWrap"),
        ("workbench.action.toggleSidebarVisibility", "sidebar.toggle"),
        ("workbench.action.focusSideBar", "sidebar.focus"),
        ("workbench.action.nextEditor", "tab.next"),
        ("workbench.action.nextEditorInGroup", "tab.next"),
        ("workbench.action.previousEditor", "tab.prev"),
        ("workbench.action.previousEditorInGroup", "tab.prev"),
        ("workbench.action.keepEditor", "tab.pin"),
        ("workbench.action.closeActiveEditor", "tab.close"),
        ("workbench.action.splitEditor", "tab.splitRight"),
        ("workbench.action.splitEditorDown", "tab.splitDown"),
        ("workbench.action.quickOpen", "file.quickOpen"),
        ("workbench.action.showAllEditors", "file.quickOpen"),
        ("workbench.action.navigateForward", "editor.navigateForward"),
        ("saveAll", "file.saveAll"),
        ("workbench.action.files.copyPathOfActiveFile", "file.copyAbsolutePath"),
        ("copyFilePath", "file.copyAbsolutePath"),
        ("copyRelativeFilePath", "file.copyRelativePath"),
        ("revealFileInOS", "file.revealInFileManager"),
        ("workbench.action.reopenClosedEditor", "tab.reopenClosed"),
        ("workbench.action.quickOpenPreviousRecentlyUsedEditorInGroup", "tab.nextRecent"),
        ("workbench.action.quickOpenLeastRecentlyUsedEditorInGroup", "tab.prevRecent"),
        .. Enumerable.Range(1, 9).Select(i => ($"workbench.action.openEditorAtIndex{i}", $"tab.goTo{i}")),
        ("workbench.action.lastEditorInGroup", "tab.goToLast"),
        ("workbench.action.focusFirstEditorGroup", "focus.group1"),
        ("workbench.action.focusSecondEditorGroup", "focus.group2"),
        ("workbench.action.focusThirdEditorGroup", "focus.group3"),
        ("workbench.action.focusFourthEditorGroup", "focus.group4"),
        ("workbench.action.focusFifthEditorGroup", "focus.group5"),
        ("workbench.action.focusSixthEditorGroup", "focus.group6"),
        ("workbench.action.focusSeventhEditorGroup", "focus.group7"),
        ("workbench.action.focusEighthEditorGroup", "focus.group8"),
        ("workbench.action.moveEditorLeftInGroup", "tab.moveLeft"),
        ("workbench.action.moveEditorRightInGroup", "tab.moveRight"),
        ("workbench.action.moveEditorToNextGroup", "tab.moveToNextGroup"),
        ("workbench.action.moveEditorToPreviousGroup", "tab.moveToPrevGroup"),
        ("workbench.action.moveEditorToFirstGroup", "tab.moveToFirstGroup"),
        ("workbench.action.moveEditorToLastGroup", "tab.moveToLastGroup"),
        ("workbench.action.closeGroup", "tab.close"),
        ("workbench.action.closeOtherEditors", "tab.closeOthers"),
        ("workbench.action.closeUnmodifiedEditors", "tab.closeAllSaved"),
        ("workbench.action.closeEditorsInGroup", "tab.closeGroup"),
        ("workbench.action.closeAllEditors", "tab.closeAll"),
        ("workbench.action.closeAllGroups", "tab.closeAll"),
        ("workbench.action.evenEditorWidths", "editor.equalizeGroups"),
        ("workbench.action.toggleMaximizeEditorGroup", "editor.maximizeGroup"),
        ("editor.action.showContextMenu", "view.contextMenu"),
        ("workbench.action.togglePanel", "panel.toggle"),
        ("workbench.action.focusNextPart", "focus.nextGroup"),
        ("workbench.action.focusPreviousPart", "focus.prevGroup"),
        ("workbench.action.focusLeftGroup", "focus.editorLeft"),
        ("workbench.action.focusRightGroup", "focus.editorRight"),
        ("workbench.action.focusAboveGroup", "focus.editorUp"),
        ("workbench.action.focusBelowGroup", "focus.editorDown"),
        ("workbench.view.explorer", "sidebar.explorer"),
        ("explorer.openToSide", "explorer.openToSide"),
        ("filesExplorer.cut", "explorer.cut"),
        ("filesExplorer.copy", "explorer.copy"),
        ("filesExplorer.paste", "explorer.paste"),
        ("renameFile", "explorer.rename"),
        ("moveFileToTrash", "explorer.delete"),
        ("deleteFile", "explorer.deletePermanently"),
        ("revealFileInOS", "explorer.reveal"),
        ("copyFilePath", "explorer.copyAbsolutePath"),
        ("copyRelativeFilePath", "explorer.copyRelativePath"),
        ("workbench.view.search", "sidebar.search"),
        ("workbench.action.replaceInFiles", "sidebar.searchReplace"),
        ("toggleSearchCaseSensitive", "sidebar.searchToggleCase"),
        ("toggleSearchRegex", "sidebar.searchToggleRegex"),
        ("workbench.action.search.toggleQueryDetails", "sidebar.searchToggleFilters"),
        ("search.action.replaceAll", "sidebar.searchReplaceAll"),
        ("search.action.focusNextSearchResult", "sidebar.searchNext"),
        ("search.action.focusPreviousSearchResult", "sidebar.searchPrev"),
        ("workbench.view.scm", "sidebar.changes"),
        ("workbench.action.editor.nextChange", "changes.nextHunk"),
        ("workbench.action.editor.previousChange", "changes.prevHunk"),
        ("workbench.action.compareEditor.nextChange", "diff.nextHunk"),
        ("workbench.action.compareEditor.previousChange", "diff.prevHunk"),
        ("workbench.action.terminal.toggleTerminal", "terminal.toggle"),
        ("workbench.action.terminal.new", "terminal.new"),
        ("workbench.action.terminal.focusNext", "terminal.next"),
        ("workbench.action.terminal.focusPrevious", "terminal.prev"),
        ("workbench.action.terminal.copySelection", "terminal.copy"),
        ("workbench.action.terminal.paste", "terminal.paste"),
        ("markdown.togglePreview", "markdown.preview"),
        ("markdown.showPreviewToSide", "markdown.previewRight"),
        ("editor.action.showHover", "editor.hover"),
        ("editor.action.revealDefinition", "editor.goToDefinition"),
        ("editor.action.goToImplementation", "editor.goToImplementation"),
        ("editor.action.goToReferences", "editor.findReferences"),
        ("references-view.findReferences", "editor.findReferences"),
        ("workbench.action.navigateBack", "editor.navigateBack"),
        ("editor.action.rename", "editor.rename"),
        ("editor.action.formatDocument", "editor.formatDocument"),
        ("workbench.actions.view.problems", "problems.show"),
        ("editor.action.marker.nextInFiles", "problems.next"),
        ("editor.action.marker.next", "problems.next"),
        ("editor.action.marker.prevInFiles", "problems.prev"),
        ("editor.action.marker.prev", "problems.prev"),
        ("editor.action.triggerSuggest", "editor.autocomplete"),
    ];

    /// <summary>Keys of these commands in VS Code that do not work here.</summary>
    static readonly (string Tue, string Key, string Why)[] Missing =
    [
        ("editor.goToDefinition", "ctrl+f12", "ブラウザー版だけのキー。デスクトップ版では実装へ移動する"),
        ("editor.columnSelectUp", "shift+up", "Shift+Up をいつも矩形選択にする設定がない"),
        ("editor.columnSelectDown", "shift+down", "Shift+Up と同じ"),
        ("editor.columnSelectLeft", "shift+left", "Shift+Up と同じ"),
        ("editor.columnSelectRight", "shift+right", "Shift+Up と同じ"),
        ("editor.columnSelectPageUp", "shift+pageup", "Shift+Up と同じ"),
        ("editor.columnSelectPageDown", "shift+pagedown", "Shift+Up と同じ"),
        ("multicursor.addCursorAbove", "shift+alt+up", "Linux だけのキー。Windows と macOS では行のコピーになる"),
        ("multicursor.addCursorBelow", "shift+alt+down", "Shift+Alt+Up と同じ"),
        ("editor.copyLineUp", "ctrl+shift+alt+up", "Linux だけのキー。Windows では矩形選択になる"),
        ("editor.copyLineDown", "ctrl+shift+alt+down", "Ctrl+Shift+Alt+Up と同じ"),
        ("view.scrollLineUp", "ctrl+pageup", "macOS だけのキー。ほかの OS と同じ、前のタブへの移動に使う"),
        ("view.scrollLineDown", "ctrl+pagedown", "macOS だけのキー。ほかの OS と同じ、次のタブへの移動に使う"),
        ("editor.joinLines", "ctrl+j", "macOS だけのキー。Windows の下のパネルの切り替えと重なる"),
        ("explorer.rename", "enter", "macOS だけのキー。どの OS でも Enter はファイルを開く"),
        ("explorer.deletePermanently", "delete", "ゴミ箱がないときのキー。explorer.delete が、explorer.useTrash が false なら完全に削除する"),
        ("explorer.deletePermanently", "cmd+backspace", "Delete と同じ"),
        ("search.findNext", "enter", "検索欄が自分で受け取る"),
        ("search.findPrev", "shift+enter", "検索欄が自分で受け取る"),
        ("search.replaceOne", "enter", "置換欄が自分で受け取る"),
        ("tab.moveLeft", "cmd+k shift+cmd+left", "ライブラリが Cmd と矢印キーの組み合わせを捨てる"),
        ("tab.moveRight", "cmd+k shift+cmd+right", "tab.moveLeft と同じ"),
        ("tab.next", "cmd+k alt+cmd+right", "tab.moveLeft と同じ"),
        ("tab.prev", "cmd+k alt+cmd+left", "tab.moveLeft と同じ"),
        ("terminal.paste", "ctrl+v", "terminal.ctrlVPastes に従って、ターミナルが自分で受け取る"),
    ];

    /// <summary>Keys that do something else in VS Code.</summary>
    static readonly (string Tue, string Key, string Why)[] Different =
    [
        ("editor.insertLineBelow", "ctrl+enter", "macOS の VS Code では一覧の項目を横に開くキー。エディタの中では何もしない"),
        ("search.replace", "ctrl+r", "最近使ったフォルダの一覧がない。Ctrl+H が届かない端末で使う ttt のキー"),
        ("terminal.toggle", "ctrl+t", "シンボルの検索がない。Ctrl+` が届かない端末で使う ttt のキー"),
        ("explorer.rename", "f2", "macOS の VS Code では Enter。ほかの OS と同じキーにした"),
        ("diff.nextHunk", "f7", "VS Code も差分の中では F7 で次の変更へ移る。ほかの場所では語の強調がない"),
        ("diff.prevHunk", "shift+f7", "F7 と同じ"),
        ("terminal.next", "alt+pagedown", "ターミナルの中だけ。VS Code のキーはエディタの中だけ"),
        ("terminal.prev", "alt+pageup", "Alt+PageDown と同じ"),
        ("diff.open", "ctrl+k d", "保存した内容との比較がない。ttt のキー"),
        ("editor.goToMatchingBracket", "ctrl+k m", "言語の変更がない。Ctrl+Shift+\\ が届かない端末で使う ttt のキー"),
        ("editor.sortLinesAsc", "ctrl+k o", "ウィンドウは1つしかない。ttt のキー"),
        ("focus.editorLeft", "ctrl+k left", "グループの並べ替えがない。Ctrl+K Ctrl+Left と同じ働きの ttt のキー"),
        ("focus.editorRight", "ctrl+k right", "Ctrl+K Left と同じ"),
        ("focus.editorUp", "ctrl+k up", "Ctrl+K Left と同じ"),
        ("focus.editorDown", "ctrl+k down", "Ctrl+K Left と同じ"),
        ("sidebar.explorer", "ctrl+k e", "開いているエディタの一覧がない。Ctrl+Shift+E が届かない端末で使う ttt のキー"),
        ("sidebar.search", "ctrl+k f", "フォルダを閉じる操作がない。Ctrl+Shift+F が届かない端末で使う ttt のキー"),
        ("sidebar.searchReplace", "ctrl+k r", "Ctrl+Shift+H が届かない端末で使う ttt のキー。ファイルマネージャーは Shift+Alt+R で開く"),
        // VS Code moves the caret with Ctrl on macOS, as Emacs does. Command does there what Ctrl does here, but most terminals keep Command to themselves.
        .. from entry in ((string Tue, string Key, string VsCode)[])
           [
               ("editor.selectAll", "ctrl+a", "行頭へ移動する"),
               ("editor.toggleBlockComment", "ctrl+shift+a", "行頭まで選択する"),
               ("sidebar.toggle", "ctrl+b", "1文字左へ移動する"),
               ("multicursor.selectNext", "ctrl+d", "1文字削除する"),
               ("sidebar.explorer", "ctrl+shift+e", "行末まで選択する"),
               ("search.find", "ctrl+f", "1文字右へ移動する"),
               ("search.replace", "ctrl+h", "前の1文字を削除する"),
               ("panel.toggle", "ctrl+j", "行を結合する"),
               ("problems.show", "ctrl+shift+m", "Tab キーの働きを変える"),
               ("file.new", "ctrl+n", "下の行へ移動する"),
               ("workspace.openFolder", "ctrl+o", "カーソルの後ろで改行する"),
               ("file.quickOpen", "ctrl+p", "上の行へ移動する"),
               ("editor.quit", "ctrl+q", "表示を選ぶ"),
               ("tab.close", "ctrl+w", "ウィンドウを切り替える"),
               ("tab.next", "ctrl+pagedown", "1行下へスクロールする"),
               ("tab.prev", "ctrl+pageup", "1行上へスクロールする"),
               ("terminal.next", "ctrl+pagedown", "1行下へスクロールする"),
               ("terminal.prev", "ctrl+pageup", "1行上へスクロールする"),
               ("tab.moveToNextGroup", "ctrl+alt+right", "単語の一部だけ右へ移動する"),
               ("tab.moveToPrevGroup", "ctrl+alt+left", "単語の一部だけ左へ移動する"),
               ("editor.columnSelectLeft", "ctrl+shift+alt+left", "単語の一部だけ左へ選択を広げる"),
               ("editor.columnSelectRight", "ctrl+shift+alt+right", "単語の一部だけ右へ選択を広げる"),
           ]
           select (entry.Tue, entry.Key, $"macOS の VS Code では{entry.VsCode}。Cmd が届かない端末でも使えるよう、どの OS でも同じ働きにした"),
        ("sidebar.changes", "ctrl+k c", "クリップボードとの比較がない。Ctrl+Shift+G が届かない端末で使う ttt のキー"),
    ];

    /// <summary>Commands whose keys do not all arrive, and that have no other key for that terminal.</summary>
    static readonly (string Tue, KeyEncoding Terminal, string Why)[] OutOfReach =
    [
        ("explorer.openToSide", KeyEncoding.Vt, "エクスプローラーのメニューにある"),
        ("explorer.copyRelativePath", KeyEncoding.Vt, "エクスプローラーのメニューにある"),
        ("explorer.copyRelativePath", KeyEncoding.Windows, "エクスプローラーのメニューにある"),
        .. from terminal in Enum.GetValues<KeyEncoding>() select ("editor.deleteToLineStart", terminal, "macOS だけのキー。Shift+Home と Delete で同じことができる"),
        ("editor.insertLineBelow", KeyEncoding.Vt, "VS Code のキーだけ。End と Enter で同じことができる"),
        ("editor.insertLineAbove", KeyEncoding.Vt, "Ctrl+Enter と同じ符号で届く。Up、End、Enter で同じことができる"),
        ("editor.insertLineAbove", KeyEncoding.Windows, "Vt と同じ"),
        ("editor.outdentLines", KeyEncoding.Vt, "Esc と同じ符号で届く。Shift+Tab で同じことができる"),
        ("editor.outdentLines", KeyEncoding.Windows, "Vt と同じ"),
        ("fold.close", KeyEncoding.Vt, "Esc と同じ符号で届く。Ctrl+K Ctrl+L で切り替える"),
        ("fold.close", KeyEncoding.Windows, "Vt と同じ"),
        ("fold.open", KeyEncoding.Vt, "Ctrl+] と同じ符号で届く。Ctrl+K Ctrl+L で切り替える"),
        ("fold.open", KeyEncoding.Windows, "Vt と同じ"),
        ("fold.toggleRecursively", KeyEncoding.Vt, "Ctrl+K Ctrl+L と同じ符号で届く。Ctrl+K 1 などで段ごとに折りたたむ"),
        ("fold.toggleRecursively", KeyEncoding.Windows, "Vt と同じ"),
        ("fold.closeRecursively", KeyEncoding.Vt, "Ctrl+K Esc と同じ符号で届く。Ctrl+K 1 などで段ごとに折りたたむ"),
        ("fold.closeRecursively", KeyEncoding.Windows, "Vt と同じ"),
        ("search.replaceOne", KeyEncoding.Vt, "置換欄の Enter と同じ"),
        ("search.replaceOne", KeyEncoding.Windows, "置換欄の Enter と同じ"),
        .. from i in Enumerable.Range(1, 8) from terminal in (KeyEncoding[])[KeyEncoding.Vt, KeyEncoding.Windows] select ($"focus.group{i}", terminal, "Ctrl+K と矢印キーで移れる"),
        ("tab.moveToFirstGroup", KeyEncoding.Vt, "Ctrl+Alt+Left と Ctrl+Alt+Right で順に移せる"),
        ("tab.moveToFirstGroup", KeyEncoding.Windows, "Ctrl+Alt+Left と Ctrl+Alt+Right で順に移せる"),
        ("tab.moveToLastGroup", KeyEncoding.Vt, "Ctrl+Alt+Left と Ctrl+Alt+Right で順に移せる"),
        ("tab.moveToLastGroup", KeyEncoding.Windows, "Ctrl+Alt+Left と Ctrl+Alt+Right で順に移せる"),
        ("file.copyRelativePath", KeyEncoding.Vt, "タブのメニューにある"),
        ("file.copyRelativePath", KeyEncoding.Windows, "タブのメニューにある"),
        ("sidebar.focus", KeyEncoding.Vt, "F6 や Ctrl+K E で移れる"),
        ("sidebar.focus", KeyEncoding.Windows, "F6 や Ctrl+K E で移れる"),
        ("sidebar.searchToggleFilters", KeyEncoding.Vt, "欄の下の「‹」か、パネルの ⋮ メニューで開く"),
        ("sidebar.searchToggleFilters", KeyEncoding.Windows, "欄の下の「‹」か、パネルの ⋮ メニューで開く"),
        ("sidebar.searchNext", KeyEncoding.Kitty, "結果の一覧で Down と Enter を使う"),
        ("terminal.copy", KeyEncoding.Vt, "選択中の Ctrl+C と同じ"),
        ("terminal.copy", KeyEncoding.Windows, "選択中の Ctrl+C と同じ"),
        ("terminal.paste", KeyEncoding.Vt, "Ctrl+V と同じ"),
        ("terminal.paste", KeyEncoding.Windows, "Ctrl+V と同じ"),
    ];

    readonly record struct Key(Shortcut Shortcut, string Systems, string Command);

    /// <summary>The field of the command palette has keys that work nowhere else.</summary>
    static bool IsForItsField(string command) => command.StartsWith("quickInput.", StringComparison.Ordinal);

    static readonly Lazy<Key[]> VsCode = new(() =>
    [
        .. from line in File.ReadLines(Path.Combine(ReferenceTests.Repository, "tests", "Tue.Tests", "App", "VsCodeKeys.tsv"))
           where !line.StartsWith('#')
           let parts = line.Split('\t')
           from command in parts[2].Split(' ')
           select new Key(Shortcut.Parse(parts[0]), parts[1], command),
    ]);

    static bool IsOn(string systems, bool isMac) => isMac ? systems.Contains('m') : systems.Contains('w') || systems.Contains('l');

    // XenoAtom.Terminal loses the Command key together with arrows and function keys.
    static bool NeverArrives(Stroke stroke) => stroke is { Cmd: true, Key: not ([_] or "enter" or "tab" or "space" or "escape" or "backspace") };

    static void AssertExactly(IEnumerable<string> expected, IEnumerable<string> found, string what)
    {
        var (listed, actual) = (expected.ToHashSet(), found.ToHashSet());
        Assert.IsTrue(listed.SetEquals(actual), $"{what}\nNot listed:\n{string.Join('\n', actual.Except(listed).Order())}\nListed for nothing:\n{string.Join('\n', listed.Except(actual).Order())}");
    }

    [TestMethod]
    public void Every_command_has_the_keys_of_VS_Code()
    {
        var missing = new List<string>();
        foreach (var isMac in (bool[])[false, true])
        {
            var commands = ReferenceTests.CommandsOf(isMac);
            foreach (var (vsCode, tue) in Same)
            {
                Assert.IsTrue(VsCode.Value.Any(key => key.Command == vsCode), $"VS Code has no key for {vsCode}.");
                missing.AddRange(from key in VsCode.Value
                                 where key.Command == vsCode && IsOn(key.Systems, isMac) && !NeverArrives(key.Shortcut.First)
                                 where !commands[tue].DefaultKeys.Contains(key.Shortcut)
                                 select $"{tue}: {key.Shortcut}");
            }
        }
        AssertExactly(Missing.Select(entry => $"{entry.Tue}: {entry.Key}"), missing, "Keys of VS Code that tue does not have");
    }

    [TestMethod]
    public void No_key_means_something_else_in_VS_Code_without_a_reason()
    {
        var same = Same.ToLookup(entry => entry.Tue, entry => entry.VsCode);
        var different = new List<string>();
        foreach (var isMac in (bool[])[false, true])
            different.AddRange(from command in ReferenceTests.CommandsOf(isMac).All
                               from keys in command.DefaultKeys
                               // On macOS two keys begin with Command in VS Code. They are the ones of the other systems.
                               where !isMac || keys.Second is null
                               let others = VsCode.Value.Where(key => key.Shortcut == keys && IsOn(key.Systems, isMac) && !IsForItsField(key.Command)).Select(key => key.Command).ToArray()
                               where others.Length > 0 && !others.Intersect(same[command.Id]).Any()
                               select $"{command.Id}: {keys}");
        AssertExactly(Different.Select(entry => $"{entry.Tue}: {entry.Key}"), different, "Keys that VS Code uses for something else");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void No_two_commands_want_the_same_key(bool isMac)
    {
        var commands = ReferenceTests.CommandsOf(isMac);
        var clashes = from command in commands.All
                      from keys in command.DefaultKeys
                      from rival in commands.RivalsOf(command.Id, keys)
                      // The smaller place wins, and so does a command that only sometimes wants its key. Two keys in a row can never follow one that runs a command.
                      where rival.When is null == command.When is null && (rival.Scope == command.Scope || rival.Keys.Any(other => other.First == keys.First && other.Second is null != keys.Second is null))
                      select $"{keys}: {command.Id}, {rival.Id}";
        Assert.IsEmpty(clashes.ToArray());
    }

    [TestMethod]
    public void Every_command_with_keys_has_one_that_arrives()
    {
        var unreachable = from command in ReferenceTests.CommandsOf(isMac: false).All
                          from terminal in (KeyEncoding[])[KeyEncoding.Vt, KeyEncoding.Kitty, KeyEncoding.Windows]
                          where command.DefaultKeys.Count > 0 && !command.DefaultKeys.Any(keys => keys.IsSentBy(terminal))
                          select $"{command.Id}: {terminal}";
        AssertExactly(OutOfReach.Select(entry => $"{entry.Tue}: {entry.Terminal}"), unreachable, "Commands without a key");
    }
}
