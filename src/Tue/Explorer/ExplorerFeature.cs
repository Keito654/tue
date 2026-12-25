using Tue.App;

namespace Tue.Explorer;

static class ExplorerFeature
{
    public static void Register(Workbench workbench)
    {
        var panel = new ExplorerPanel(workbench);
        workbench.Commands.Add("sidebar.explorer", "エクスプローラー", "ctrl+shift+e|shift+cmd+e|ctrl+k e", Scope.App, () => workbench.ShowPanel(panel));
        workbench.Commands.Add("explorer.revealActiveFile", "アクティブなファイルを表示", null, Scope.App, panel.RevealActiveFile);
        workbench.AddMenu("表示(V)", "v", "sidebar.explorer", "explorer.revealActiveFile");
        workbench.Sidebar.Add(panel);
    }
}
