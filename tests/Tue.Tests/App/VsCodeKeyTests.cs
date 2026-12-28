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
        ("toggleFindWholeWord", "search.toggleWholeWord"),
        ("editor.action.replaceOne", "search.replaceOne"),
        ("editor.action.replaceAll", "search.replaceAll"),
        ("workbench.action.gotoLine", "editor.goToLine"),
        ("workbench.action.gotoSymbol", "editor.goToSymbol"),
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
        ("workbench.action.toggleZenMode", "view.toggleZenMode"),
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
        ("toggleSearchWholeWord", "sidebar.searchToggleWholeWord"),
        ("workbench.action.search.toggleQueryDetails", "sidebar.searchToggleFilters"),
        ("search.action.replaceAll", "sidebar.searchReplaceAll"),
        ("search.action.focusNextSearchResult", "sidebar.searchNext"),
        ("search.action.focusPreviousSearchResult", "sidebar.searchPrev"),
        ("workbench.view.scm", "sidebar.changes"),
        ("workbench.files.action.compareWithSaved", "diff.compareWithSaved"),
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
        ("editor.action.revealDefinitionAside", "editor.openDefinitionToSide"),
        ("editor.action.goToImplementation", "editor.goToImplementation"),
        ("editor.action.goToReferences", "editor.findReferences"),
        ("references-view.findReferences", "editor.findReferences"),
        ("workbench.action.navigateBack", "editor.navigateBack"),
        ("editor.action.rename", "editor.rename"),
        ("editor.action.formatDocument", "editor.formatDocument"),
        ("editor.action.formatSelection", "editor.formatSelection"),
        ("editor.action.quickFix", "editor.codeActions"),
        ("editor.action.triggerParameterHints", "editor.signatureHelp"),
        ("workbench.actions.view.problems", "panel.problems"),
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
        ("search.replace", "ctrl+r", "最近使ったフォルダは Ctrl+O の一覧に出る。Ctrl+H が届かない端末で使う ttt のキー"),
        ("terminal.toggle", "ctrl+t", "シンボルの検索がない。Ctrl+` が届かない端末で使う ttt のキー"),
        ("explorer.rename", "f2", "macOS の VS Code では Enter。ほかの OS と同じキーにした"),
        ("diff.nextHunk", "f7", "VS Code も差分の中では F7 で次の変更へ移る。ほかの場所では語の強調がない"),
        ("diff.prevHunk", "shift+f7", "F7 と同じ"),
        ("terminal.next", "alt+pagedown", "ターミナルの中だけ。VS Code のキーはエディタの中だけ"),
        ("terminal.prev", "alt+pageup", "Alt+PageDown と同じ"),
        ("editor.goToSymbol", "ctrl+k shift+o", "左右の差分の片側を閉じる操作がない。Ctrl+Shift+O が届かない端末で使う"),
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
               ("panel.problems", "ctrl+shift+m", "Tab キーの働きを変える"),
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
        ("markdown.toggleBold", "ctrl+b", "Markdown ファイルのエディタ内だけ。VS Code の Markdown All in One に合わせた。それ以外ではサイドバーを切り替える"),
        ("markdown.toggleBold", "cmd+b", "Ctrl+B と同じ"),
        ("markdown.toggleItalic", "ctrl+i", "Markdown ファイルのエディタ内だけ。VS Code の Markdown All in One に合わせた。補完は Ctrl+Space や Ctrl+K Space を使う"),
        ("markdown.toggleItalic", "cmd+i", "Ctrl+I と同じ"),
        ("markdown.toggleTaskList", "alt+c", "Markdown ファイルのエディタ内だけ。VS Code の Markdown All in One に合わせた。検索欄では大文字と小文字の区別になる"),
        ("markdown.headingUp", "ctrl+shift+]", "Markdown ファイルのエディタ内だけ。VS Code の Markdown All in One に合わせた。それ以外では折りたたみの展開になる"),
        ("markdown.headingUp", "alt+cmd+]", "Ctrl+Shift+] と同じ"),
        ("markdown.headingDown", "ctrl+shift+[", "Markdown ファイルのエディタ内だけ。VS Code の Markdown All in One に合わせた。それ以外では折りたたみになる"),
        ("markdown.headingDown", "alt+cmd+[", "Ctrl+Shift+[ と同じ"),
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

    /// <summary>What people do with a key in VS Code and cannot do with that key here: the key, the commands, what they do and what to do instead. The reference shows these rows.</summary>
    static readonly (string Keys, string VsCode, string What, string Instead)[] Absent =
    [
        ("Ctrl+T", "workbench.action.showAllSymbols",
            "ワークスペース全体のシンボルを探す", "Ctrl+Shift+O で今のファイルから探す"),
        ("Alt+F12、Ctrl+Shift+F12", "editor.action.peekDefinition editor.action.peekImplementation",
            "定義や実装を本文の中の小さな窓で見る", "Ctrl+K F12 で定義を横に開く"),
        ("Shift+Alt+H", "editor.showCallHierarchy editor.showIncomingCalls editor.showOutgoingCalls editor.showSubtypes editor.showSupertypes references-view.showCallHierarchy",
            "呼び出しや型の階層を見る", "Shift+F12 で参照を探す"),
        ("Ctrl+Shift+R、Shift+Alt+O、Shift+Alt+.", "editor.action.refactor editor.action.organizeImports editor.action.autoFix",
            "リファクタリング、import の整理、自動の修正", "Ctrl+. の一覧から選ぶ。言語サーバーが一覧に入れないものは使えない"),
        ("Ctrl+Shift+F2", "editor.action.linkedEditing",
            "対になるタグを一緒に変える", "F2 で名前を変える"),
        ("F7、Shift+F7", "editor.action.wordHighlight.next editor.action.wordHighlight.prev",
            "強調された同じ語へ移る", "Ctrl+F3 で選んだ語を探す"),
        ("Ctrl+Shift+.、Ctrl+Shift+,", "editor.action.inPlaceReplace.down editor.action.inPlaceReplace.up",
            "数や true などを次の値に替える", "代わりはない"),
        ("Ctrl+Alt+Backspace", "editor.action.removeBrackets",
            "囲んでいる括弧を消す", "代わりはない"),
        ("Insert", "editor.action.toggleOvertypeInsertMode",
            "上書き入力に切り替える", "代わりはない"),
        ("Ctrl+M", "editor.action.toggleTabFocusMode",
            "Tab で次の欄へ移るようにする", "F6 で次の領域へ移る"),
        ("Alt+L、Alt+P", "toggleFindInSelection togglePreserveCase toggleSearchPreserveCase",
            "選択範囲だけの検索、大文字と小文字を保った置換", "代わりはない"),
        ("Ctrl+K Ctrl+/、Ctrl+K Ctrl+8、Ctrl+K Ctrl+9", "editor.foldAllBlockComments editor.foldAllMarkerRegions editor.unfoldAllMarkerRegions",
            "コメントや #region だけを折りたたむ", "字下げの段ごとに折りたたむ"),
        ("Ctrl+K Ctrl+,、Ctrl+K Ctrl+.、Ctrl+K Ctrl+-、Ctrl+K Ctrl+=", "editor.createFoldingRangeFromSelection editor.removeManualFoldingRanges editor.foldAllExcept editor.unfoldAllExcept",
            "選択範囲を折りたたむ、選んだ所以外を折りたたむ", "字下げの段ごとに折りたたむ"),
        ("Ctrl+K Ctrl+R、Ctrl+K Ctrl+Alt+S、Ctrl+K Ctrl+N", "git.revertSelectedRanges git.stageSelectedRanges git.unstageSelectedRanges",
            "選択範囲の変更だけを戻す、ステージする", "ファイルごとに「変更」パネルで行う"),
        ("Alt+F3、Shift+Alt+F3", "editor.action.dirtydiff.next editor.action.dirtydiff.previous",
            "変更を本文の中の小さな窓で見る", "Alt+F5 で次の変更へ移る"),
        ("Ctrl+K C", "workbench.files.action.compareWithClipboard",
            "クリップボードと比較する", "Ctrl+K D で保存した内容と比較する"),
        ("Ctrl+K M", "workbench.action.editor.changeLanguageMode",
            "言語を変える", "ファイルの名前で決まる"),
        ("Ctrl+R", "workbench.action.openRecent",
            "最近使ったフォルダを開く", "Ctrl+O の一覧から選ぶ"),
        ("Ctrl+K F、Ctrl+Shift+N、Ctrl+K O", "workbench.action.closeFolder workbench.action.newWindow workbench.action.copyEditorToNewWindow workbench.action.closeWindow workbench.action.switchWindow workbench.action.terminal.newInNewWindow",
            "フォルダを閉じる、新しいウィンドウを開く", "端末の別のタブで tue を開く"),
        ("Ctrl+K E", "workbench.files.action.focusOpenEditorsView",
            "開いているエディタの一覧", "Ctrl+P に最近開いた順に並ぶ"),
        ("Ctrl+K Shift+Enter", "workbench.action.pinEditor workbench.action.unpinEditor",
            "タブを左端にピン留めする", "代わりはない"),
        ("Ctrl+K Ctrl+Shift+\\、Shift+Alt+0", "workbench.action.splitEditorInGroup workbench.action.joinEditorInGroup workbench.action.toggleEditorGroupLayout",
            "1つのタブの中を分割する、分割の縦と横を入れ替える", "Ctrl+\\ と Ctrl+K Ctrl+\\ で分割する"),
        ("Ctrl+K Left", "workbench.action.moveActiveEditorGroupDown workbench.action.moveActiveEditorGroupLeft workbench.action.moveActiveEditorGroupRight workbench.action.moveActiveEditorGroupUp views.moveViewDown views.moveViewLeft views.moveViewRight views.moveViewUp",
            "グループを並べ替える", "Ctrl+Alt+Right などでタブを移す"),
        ("Shift+Alt+F", "filesExplorer.findInFolder search.action.restrictSearchToFolder",
            "エクスプローラーで選んだフォルダの中を検索する", "検索する条件にフォルダを書く"),
        ("Delete、Ctrl+C、Ctrl+Enter", "search.action.remove search.action.copyMatch search.action.copyPath search.action.openResultToSide",
            "検索結果から外す、コピーする、横に開く", "Enter で開く"),
        ("Ctrl+Shift+L、Alt+Enter", "addCursorsAtSearchResults search.action.openInEditor",
            "検索結果をまとめて編集する", "パネルの置換を使う"),
        ("Ctrl+Shift+5", "workbench.action.terminal.split workbench.action.terminal.splitActiveTab",
            "ターミナルを分割する", "「ターミナルを右に分割して開く」でタブに分ける"),
        ("Ctrl+F", "workbench.action.terminal.focusFind workbench.action.terminal.findNext workbench.action.terminal.findPrevious workbench.action.terminal.hideFind workbench.action.terminal.toggleFindCaseSensitive workbench.action.terminal.toggleFindRegex workbench.action.terminal.toggleFindWholeWord",
            "ターミナルの出力を検索する", "代わりはない。シェルに送る"),
        ("Ctrl+Shift+B、Ctrl+Shift+U、Ctrl+Alt+B", "workbench.action.tasks.build workbench.action.output.toggleOutput workbench.action.toggleAuxiliaryBar",
            "ビルドのタスク、出力のパネル、右のサイドバー", "ターミナルでビルドする"),
        ("Ctrl+=、Ctrl+-、F11", "workbench.action.zoomIn workbench.action.zoomOut workbench.action.toggleFullScreen",
            "文字の大きさ、全画面", "端末の機能を使う"),
    ];

    /// <summary>The other commands of VS Code with keys, and why nobody misses them. A star stands for the rest of the name.</summary>
    static readonly (string Why, string VsCode)[] Unneeded =
    [
        ("入力欄、一覧、メニュー、吹き出しが自分で受け取る", """
            acceptAlternativeSelectedSuggestion acceptRenameInput acceptSelectedCodeAction acceptSelectedSuggestion cancelRenameInput clearFilterCodeActionWidget closeFindWidget
            closeParameterHints closeReferenceSearch closeReplaceInFilesWidget collapseSectionCodeAction expandSectionCodeAction hideCodeActionWidget hideSuggestWidget insertBestCompletion
            insertNextSuggestion insertPrevSuggestion selectNextCodeAction selectNextPageSuggestion selectNextSuggestion selectPrevCodeAction selectPrevPageSuggestion selectPrevSuggestion
            toggleSectionCodeAction editor.action.goToBottomHover editor.action.goToTopHover editor.action.pageDownHover editor.action.pageUpHover editor.action.scrollDownHover
            editor.action.scrollLeftHover editor.action.scrollRightHover editor.action.scrollUpHover list.* quickInput.* explorer.openAndPassFocus filesExplorer.openFilePreserveFocus
            firstCompressedFolder lastCompressedFolder nextCompressedFolder previousCompressedFolder goToNextReference goToPreviousReference references-view.next
            references-view.prev revealReference openReferenceToSide problems.action.* scm.acceptInput scm.clearInput scm.clearValidation scm.forceViewNextCommit scm.forceViewPreviousCommit
            scm.viewNextCommit scm.viewPreviousCommit search.action.cancel search.action.focusQueryEditorWidget search.action.focusSearchFromResults search.action.openResult
            search.action.replace search.action.replaceAllInFile search.action.replaceAllInFolder search.focus.* workbench.action.closeQuickOpen workbench.action.quickInputBack
            workbench.action.quickOpenNavigateNextInEditorPicker workbench.action.quickOpenNavigateNextInFilePicker workbench.action.quickOpenNavigatePreviousInEditorPicker
            workbench.action.quickOpenNavigatePreviousInFilePicker workbench.action.quickOpenSelectNext workbench.action.quickOpenSelectPrevious
            """),
        ("カーソル、選択、文字の入力。Esc は開いているものを1つずつ閉じる", """
            cursorBottom cursorBottomSelect cursorDown cursorDownSelect cursorEnd cursorEndSelect cursorHome cursorHomeSelect cursorLeft cursorLeftSelect cursorPageDown cursorPageDownSelect
            cursorPageUp cursorPageUpSelect cursorRight cursorRightSelect cursorTop cursorTopSelect cursorUp cursorUpSelect cursorWordEndRight cursorWordEndRightSelect cursorWordLeft
            cursorWordLeftSelect deleteLeft deleteRight deleteWordLeft deleteWordRight outdent tab execCopy execCut execPaste cancelSelection removeSecondaryCursors
            editor.action.cancelSelectionAnchor workbench.action.exitZenMode editor.cancelOperation leaveEditorMessage filesExplorer.cancelCut
            """),
        ("macOS だけのキー。Ctrl はどの OS でも同じ働きにした。単語の一部だけの移動と、Cmd だけの操作はない", """
            cursorLineEndSelect cursorLineStart cursorLineStartSelect cursorWordPartLeft cursorWordPartLeftSelect cursorWordPartRight cursorWordPartRightSelect
            deleteAllRight deleteWordPartLeft deleteWordPartRight lineBreakInsert editor.action.transposeLetters actions.findWithSelection
            """),
        ("上の一覧にあるコマンドの別名か、その働きの一部", """
            editor.action.formatDocument.none workbench.action.files.openFile workbench.action.files.openFolderViaWorkspace workbench.action.files.openLocalFile
            workbench.action.files.openLocalFileFolder workbench.action.files.openLocalFolder workbench.action.files.revealActiveFileInWindows workbench.action.files.saveLocalFile
            workbench.action.findInFiles workbench.action.showHover workbench.action.splitEditorLeft
            workbench.action.splitEditorOrthogonal workbench.action.splitEditorRight workbench.action.splitEditorUp editor.action.pasteAsText
            """),
        ("ターミナルのプログラムへ送るか、ターミナルのメニューにある", """
            workbench.action.terminal.acceptSelectedSuggestion workbench.action.terminal.acceptSelectedSuggestionEnter workbench.action.terminal.clear workbench.action.terminal.clearSelection
            workbench.action.terminal.copyAndClearSelection workbench.action.terminal.focus workbench.action.terminal.focusHover workbench.action.terminal.focusNextPane
            workbench.action.terminal.focusPreviousPane workbench.action.terminal.focusTabs workbench.action.terminal.goToRecentDirectory workbench.action.terminal.hideSuggestWidget
            workbench.action.terminal.hideSuggestWidgetAndNavigateHistory workbench.action.terminal.killActiveTab workbench.action.terminal.killEditor workbench.action.terminal.openDetectedLink
            workbench.action.terminal.openNativeConsole workbench.action.terminal.pastePwsh workbench.action.terminal.pasteSelection workbench.action.terminal.renameActiveTab
            workbench.action.terminal.resizePaneDown workbench.action.terminal.resizePaneLeft workbench.action.terminal.resizePaneRight workbench.action.terminal.resizePaneUp
            workbench.action.terminal.runRecentCommand workbench.action.terminal.scrollDown workbench.action.terminal.scrollDownPage workbench.action.terminal.scrollToBottom
            workbench.action.terminal.scrollToNextCommand workbench.action.terminal.scrollToPreviousCommand workbench.action.terminal.scrollToTop workbench.action.terminal.scrollUp
            workbench.action.terminal.scrollUpPage workbench.action.terminal.searchWorkspace workbench.action.terminal.selectAll workbench.action.terminal.selectNextPageSuggestion
            workbench.action.terminal.selectNextSuggestion workbench.action.terminal.selectPrevPageSuggestion workbench.action.terminal.selectPrevSuggestion
            workbench.action.terminal.selectToNextCommand workbench.action.terminal.selectToPreviousCommand workbench.action.terminal.sendSequence workbench.action.terminal.showQuickFixes
            workbench.action.terminal.sizeToContentWidth workbench.action.terminal.suggestToggleDetails workbench.action.terminal.suggestToggleDetailsFocus
            workbench.action.terminal.triggerSuggest terminalSuggestToggleExplainMode workbench.action.tasks.rerunForActiveTerminal
            """),
        ("tue にない画面か、小さな部品のもの", """
            acceptRenameInputWithPreview breakpointWidget.action.acceptInput cancelLinkedEditingInput closeBreakpointWidget closeMarkersNavigation closeQuickDiff commentsClearFilterText
            commentsFocusFilter commentsFocusViewFromFilter decreaseSearchEditorContextLines diffEditor.exitCompareMove editor.action.announceCursorPosition editor.action.defineKeybinding
            editor.action.goToFocusedStickyScrollLine editor.action.hideColorPicker editor.action.hideEmptyEditorHint editor.action.insertColorWithStandaloneColorPicker
            editor.action.nextCommentThreadAction editor.action.nextCommentedRangeAction editor.action.previousCommentThreadAction editor.action.previousCommentedRangeAction
            editor.action.selectEditor editor.action.selectNextStickyScrollLine editor.action.selectPreviousStickyScrollLine editor.action.submitComment editor.action.webvieweditor.findNext
            editor.action.webvieweditor.findPrevious editor.action.webvieweditor.hideFind editor.action.webvieweditor.showFind editor.changeDropType editor.changePasteType
            editor.closeCallHierarchy editor.closeTestPeek editor.closeTypeHierarchy editor.detectLanguage editor.emmet.action.expandAbbreviation editor.gotoNextSymbolFromResult
            editor.gotoNextSymbolFromResult.cancel editor.hideDropWidget editor.hidePasteWidget editor.refocusCallHierarchy editor.refocusTypeHierarchy focusNextRenameSuggestion
            focusPreviousRenameSuggestion focusSuggestion imageCarousel.cancelMarkUp increaseSearchEditorContextLines inlayHints.stopReadingLineWithHint insertSnippet
            jumpToNextSnippetPlaceholder jumpToPrevSnippetPlaceholder leaveSnippet modelRouterForm.keepChanges notification.acceptPrimaryAction notification.clear notification.collapse
            notification.expand notification.toggle notifications.focusFirstToast notifications.focusLastToast notifications.focusNextToast notifications.focusPreviousToast
            notifications.hideList notifications.hideToasts notifications.showList previewSelectedCodeAction remote.tunnel.closeInline remote.tunnel.copyAddressInline remote.tunnel.label
            rerunSearchEditorSearch search.action.searchWithAI search.searchEditor.action.deleteFileResults selectAllSearchEditorMatches sessions.workspaceEditor.hideColors
            showNextParameterHint showPrevParameterHint suggestWidgetCopy toggleExplainMode togglePeekWidgetFocus toggleQuickDiffWidgetFocus toggleSearchEditorCaseSensitive
            toggleSearchEditorContextLines toggleSearchEditorRegex toggleSearchEditorWholeWord toggleSuggestionDetails toggleSuggestionFocus workbench.action.addComment
            workbench.action.closeModalEditor workbench.action.collapseVisibleComments workbench.action.compareEditor.openSide workbench.action.files.saveWithoutFormatting
            workbench.action.hideComment workbench.action.keybindingsReference workbench.action.navigateModalEditorNext workbench.action.navigateModalEditorPrevious
            workbench.action.quickOpenNavigateNextInRecentFilesPicker workbench.action.quickOpenNavigateNextInViewPicker workbench.action.quickOpenNavigatePreviousInRecentFilesPicker
            workbench.action.quickOpenNavigatePreviousInViewPicker workbench.action.quickOpenView workbench.action.remote.showMenu workbench.action.restoreAuxiliaryBar
            workbench.banner.focusBanner workbench.banner.focusNextAction workbench.banner.focusPreviousAction workbench.statusBar.clearFocus workbench.statusBar.focusFirst
            workbench.statusBar.focusLast workbench.statusBar.focusNext workbench.statusBar.focusPrevious
            """),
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
    public void Every_command_of_VS_Code_is_here_or_has_a_reason()
    {
        string[] all = [.. VsCode.Value.Select(key => key.Command).Distinct()], same = [.. Same.Select(entry => entry.VsCode).Distinct()];
        var others = Absent.Select(entry => entry.VsCode).Concat(Unneeded.Select(entry => entry.VsCode)).SelectMany(names => names.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .SelectMany(name => name.EndsWith('*') ? all.Where(command => command.StartsWith(name[..^1], StringComparison.Ordinal)) : [name]).ToArray();
        Assert.IsEmpty(same.Concat(others).GroupBy(name => name).Where(group => group.Count() > 1).Select(group => group.Key).ToArray(), "These are listed twice.");
        AssertExactly(same.Concat(others), all, "Commands with keys in VS Code");
    }

    [TestMethod]
    public void The_reference_tells_which_keys_are_absent()
    {
        foreach (var (keys, commands, _, _) in Absent)
            foreach (var key in keys.Split('、'))
                Assert.IsTrue(VsCode.Value.Any(known => known.Shortcut.Shown == key && commands.Split(' ').Contains(known.Command)), $"VS Code has no key {key} for {commands}.");
        ReferenceTests.AssertHas(Absent.Select(entry => $"| {entry.Keys} | {entry.What} | {entry.Instead} |"));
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
