using CsTtt.App;

namespace CsTtt.Explorer;

static class ExplorerFeature
{
    public static void Register(Workbench workbench)
    {
        var panel = new ExplorerPanel(workbench);
        workbench.Commands.Add("sidebar.explorer", "エクスプローラー", "ctrl+k e", Scope.App, () => workbench.ShowPanel(panel));
        workbench.Commands.Add("explorer.revealActiveFile", "アクティブなファイルを表示", null, Scope.App, panel.RevealActiveFile);
        workbench.AddMenu("表示(V)", "v", "sidebar.explorer", "explorer.revealActiveFile");
        workbench.Sidebar.Add(panel);
    }
}
