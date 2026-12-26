using Tue.App;
using Tue.Files;

namespace Tue.Explorer;

static class ExplorerFeature
{
    public static void Register(Workbench workbench)
    {
        var panel = new ExplorerPanel(workbench);
        workbench.Commands.Add("sidebar.explorer", "エクスプローラー", "ctrl+shift+e|shift+cmd+e|ctrl+k e", Scope.App, () => workbench.TogglePanel(panel));
        workbench.Commands.Add("explorer.revealActiveFile", "アクティブなファイルを表示", null, Scope.App, panel.RevealActiveFile);
        Add("openToSide", "横に開く", "ctrl+enter", panel.OpenToSide);
        Add("newFile", "新しいファイル…", null, panel.NewFile);
        Add("newFolder", "新しいフォルダ…", null, panel.NewFolder);
        Add("cut", "切り取り", "ctrl+x|cmd+x", panel.Cut);
        Add("copy", "コピー", "ctrl+c|cmd+c", panel.Copy);
        Add("paste", "貼り付け", "ctrl+v|cmd+v", panel.Paste);
        Add("rename", "名前の変更…", "f2|ctrl+k n", panel.Rename);
        Add("duplicate", "複製", null, panel.Duplicate);
        Add("delete", "削除…", "delete|mac:cmd+backspace", panel.Delete);
        Add("deletePermanently", "完全に削除…", "shift+delete|mac:alt+cmd+backspace", panel.DeletePermanently);
        Add("reveal", "ファイルマネージャーで開く", "shift+alt+r|pc:ctrl+alt+r|mac:alt+cmd+r", panel.ShowInFileManager);
        Add("copyAbsolutePath", "パスをコピー", "shift+alt+c|pc:ctrl+alt+c|mac:alt+cmd+c|ctrl+k ctrl+alt+c", panel.CopyPath);
        Add("copyRelativePath", "相対パスをコピー", "ctrl+k ctrl+shift+c|pc:ctrl+shift+alt+c|mac:shift+alt+cmd+c|ctrl+k ctrl+shift+alt+c", panel.CopyRelativePath);
        workbench.Commands.Add("explorer.find", "絞り込み", null, Scope.Explorer, panel.OpenFilter);
        workbench.Commands.Add("explorer.refresh", "最新の状態に更新", null, Scope.Explorer, panel.Reload);
        workbench.Commands.Add("explorer.collapseAll", "すべてのフォルダを閉じる", null, Scope.Explorer, panel.CollapseAll);
        workbench.Sidebar.Add(panel);

        void Add(string id, string title, string? keys, Action<FileNode> run) => workbench.Commands.Add("explorer." + id, title, keys, Scope.Explorer, panel.OnCurrent(run));
    }
}
