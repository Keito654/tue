namespace Tue.App;

sealed partial class Workbench
{
    void RegisterNavigation()
    {
        var quickOpen = new QuickOpen(this);
        void App(string id, string title, string? keys, Action run) => Commands.Add(id, title, keys, Scope.App, run);

        App("file.quickOpen", "ファイルを名前で開く…", "ctrl+p|ctrl+e|cmd+p", () => quickOpen.Show(""));
        App("command.palette", "コマンドパレット", "ctrl+shift+p|f1|shift+cmd+p", () => quickOpen.Show("> "));
        App("editor.goToLine", "行へ移動…", "ctrl+g", () => quickOpen.Show(":"));
    }
}
