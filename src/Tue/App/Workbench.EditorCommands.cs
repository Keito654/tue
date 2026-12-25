using Tue.Editing;

namespace Tue.App;

sealed partial class Workbench
{
    /// <summary>Commands for the text that is edited, with the keys of VS Code.</summary>
    void RegisterEditorCommands()
    {
        void Editor(string id, string title, string? keys, Action<EditorView> run) => Commands.Add(id, title, keys, Scope.Editor, () => { if (ActiveEditor is { } editor) run(editor); });
        bool MatchesCase() => Editors.Active.Find.MatchesCase;

        Editor("multicursor.selectNext", "次の一致を選択に追加", "ctrl+d|cmd+d", e => e.SelectNext(MatchesCase()));
        Editor("multicursor.moveToNext", "選択を次の一致へ移動", "ctrl+k ctrl+d", e => e.SelectNext(MatchesCase(), movesLast: true));
        Editor("multicursor.selectAll", "一致をすべて選択", "ctrl+shift+l|ctrl+f2|shift+cmd+l|ctrl+k l", e => e.SelectAll(MatchesCase()));
        Editor("multicursor.addCursorAbove", "カーソルを上に追加", "ctrl+alt+up|ctrl+shift+up", e => e.AddCarets(-1));
        Editor("multicursor.addCursorBelow", "カーソルを下に追加", "ctrl+alt+down|ctrl+shift+down", e => e.AddCarets(1));
        Editor("multicursor.undoCursor", "カーソルの操作を元に戻す", "ctrl+u|cmd+u", e => e.UndoSelection());
        Editor("editor.splitSelectionToLines", "選択した行の終わりにカーソルを追加", "shift+alt+i", e => e.SplitSelections());
        foreach (var (name, title, rows, cells) in ((string, string, int, int)[])[("Up", "上", -1, 0), ("Down", "下", 1, 0), ("Left", "左", 0, -1), ("Right", "右", 0, 1)])
            Editor($"editor.columnSelect{name}", $"矩形選択を{title}へ広げる", $"ctrl+shift+alt+{name.ToLowerInvariant()}", e => e.ExtendBox(rows, cells));
        Editor("editor.columnSelectPageUp", "矩形選択を1画面上へ広げる", "ctrl+shift+alt+pageup", e => e.ExtendBoxByPage(-1));
        Editor("editor.columnSelectPageDown", "矩形選択を1画面下へ広げる", "ctrl+shift+alt+pagedown", e => e.ExtendBoxByPage(1));
        Commands.Add("search.selectAllMatches", "一致をすべて選択してエディタへ移動", "alt+enter|ctrl+k l", Scope.Find, () => Editors.Active.Find.SelectAll());
    }
}
