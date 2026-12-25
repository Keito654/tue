using Tue.App;

namespace Tue.Search;

static class SearchFeature
{
    public static void Register(Workbench workbench)
    {
        var panel = new SearchPanel(workbench);
        workbench.Commands.Add("sidebar.search", "複数ファイルを検索", "ctrl+shift+f|shift+cmd+f|ctrl+k f", Scope.App, () => panel.Open(toggleReplace: false));
        workbench.Commands.Add("sidebar.searchReplace", "複数ファイルを置換", "ctrl+shift+h|shift+cmd+h|ctrl+k r", Scope.App, () => panel.Open(toggleReplace: true));
        workbench.Commands.Add("sidebar.searchNext", "次の検索結果へ移動", "f4", Scope.App, () => panel.Step(1));
        workbench.Commands.Add("sidebar.searchPrev", "前の検索結果へ移動", "shift+f4", Scope.App, () => panel.Step(-1));
        void InPanel(string id, string title, string keys, Action run) => workbench.Commands.Add(id, title, keys, Scope.Search, run);
        InPanel("sidebar.searchToggleCase", "大文字と小文字を区別する", "alt+c|alt+cmd+c", panel.ToggleCase);
        InPanel("sidebar.searchToggleWholeWord", "単語単位で検索する", "alt+w|alt+cmd+w", panel.ToggleWholeWord);
        InPanel("sidebar.searchToggleRegex", "正規表現を使う", "alt+r|alt+cmd+r", panel.ToggleRegex);
        InPanel("sidebar.searchToggleFilters", "検索するファイルの条件", "ctrl+shift+j|shift+cmd+j", panel.ToggleFilters);
        InPanel("sidebar.searchReplaceAll", "すべて置換…", "ctrl+alt+enter|alt+cmd+enter|alt+a", panel.ReplaceAll);
        workbench.Sidebar.Add(panel);
    }
}
