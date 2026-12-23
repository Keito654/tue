using CsTtt.App;

namespace CsTtt.Search;

static class SearchFeature
{
    public static void Register(Workbench workbench)
    {
        var panel = new SearchPanel(workbench);
        workbench.Commands.Add("sidebar.search", "複数ファイルを検索", "ctrl+k f", Scope.App, () => panel.Open(toggleReplace: false));
        workbench.Commands.Add("sidebar.searchReplace", "複数ファイルを置換", "ctrl+k r", Scope.App, () => panel.Open(toggleReplace: true));
        workbench.AddMenu("表示(V)", "v", "sidebar.search", "sidebar.searchReplace");
        workbench.Sidebar.Add(panel);
    }
}
