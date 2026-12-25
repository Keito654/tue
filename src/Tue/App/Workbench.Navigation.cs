using Tue.Editing;
using Tue.Files;
using Tue.Text;

namespace Tue.App;

sealed partial class Workbench
{
    readonly NavigationHistory _history = new();
    bool _isVisitDue;

    Place? CurrentPlace => ActiveTab is FileTab { Editor: { Document: { IsReadOnly: false, Path: { } path } } editor } ? new(path, editor.Caret, Editors.Active) : null;

    /// <summary>One key can open a file, select its tab and move the caret. Only where all that ends counts.</summary>
    void VisitSoon()
    {
        if (_isVisitDue) return;
        _isVisitDue = true;
        Post(() => Visit());
    }

    void Visit(bool isJump = false)
    {
        _isVisitDue = false;
        if (CurrentPlace is { } place) _history.Visit(place, isJump);
    }

    /// <summary>Keeps the places of a file at their text while it changes.</summary>
    Document Followed(Document document)
    {
        document.Buffer.Changed += change => { if (document.Path is { } path) _history.Follow(path, change); };
        return document;
    }

    /// <summary>Opens a place that the user asked for, such as a definition. Going back returns from it even when it is near.</summary>
    /// <param name="aside">Whether to open it in the group on the right.</param>
    public void JumpTo(string path, Position at, bool aside = false)
    {
        Visit();
        if (aside && !TurnToSide()) return;
        if (OpenFile(path, at, preview: true) is not null) Visit(isJump: true);
    }

    public void JumpTo(EditorView editor, Position at)
    {
        Visit();
        editor.GoTo(at);
        Visit(isJump: true);
    }

    void Navigate(int step)
    {
        Visit();
        if (!_history.Step(step, isAway: CurrentPlace is null, Show)) Info(step < 0 ? "戻る場所がありません" : "進む場所がありません");

        bool Show(Place place)
        {
            if (place == CurrentPlace || FindDocument(place.Path) is null && !File.Exists(place.Path)) return false;
            var groups = Editors.Groups;
            Editors.Active = groups.FirstOrDefault(group => group == place.Group) ?? groups.FirstOrDefault(group => group.Tabs.Any(tab => tab.Key == FileTab.KeyOf(place.Path))) ?? Editors.Active;
            return OpenFile(place.Path, place.At, preview: true) is not null;
        }
    }

    void RegisterNavigation()
    {
        ActiveEditorChanged += VisitSoon;
        CaretMoved += VisitSoon;
        var quickOpen = new QuickOpen(this);
        void App(string id, string title, string? keys, Action run) => Commands.Add(id, title, keys, Scope.App, run);

        App("file.quickOpen", "ファイルを名前で開く…", "ctrl+p|pc:ctrl+e|cmd+p|mac:alt+cmd+tab|ctrl+k ctrl+p", () => quickOpen.Show(""));
        App("command.palette", "コマンドパレット", "ctrl+shift+p|f1|shift+cmd+p", () => quickOpen.Show("> "));
        App("editor.goToLine", "行へ移動…", "ctrl+g", () => quickOpen.Show(":"));
        App("editor.goToSymbol", "シンボルへ移動…", "ctrl+shift+o|shift+cmd+o|ctrl+k shift+o", () => quickOpen.Show("@"));
        App("editor.navigateBack", "前の場所へ戻る", "pc:alt+left|ctrl+alt+-|mac:ctrl+-|ctrl+k -", () => Navigate(-1));
        App("editor.navigateForward", "次の場所へ進む", "pc:alt+right|ctrl+shift+-|ctrl+k shift+-", () => Navigate(1));

        App("file.open", "ファイルを開く…", null, () => Prompt("ファイルを開く", "", OpenPath));
        App("workspace.openFolder", "フォルダを開く…", "ctrl+k ctrl+o|ctrl+o|cmd+o", () => FolderPicker.Show(this));
        App("file.saveAll", "すべて保存", "ctrl+k s|alt+cmd+s", () =>
        {
            var dirty = Documents.Where(document => document.IsDirty).ToArray();
            if (dirty.Length > 0) SaveAll(dirty, () => Info($"{dirty.Length} 個のファイルを保存しました"));
        });
        void OnPath(string id, string title, string keys, Action<string> run) => App(id, title, keys, () =>
        {
            if (ActiveTab?.Document?.Path is { } path) run(path); else Info("ファイルを開いていません");
        });
        OnPath("file.copyAbsolutePath", "絶対パスをコピー", "ctrl+k p|shift+alt+c|pc:ctrl+alt+c|mac:alt+cmd+c|ctrl+k ctrl+alt+c", CopyPath);
        OnPath("file.copyRelativePath", "相対パスをコピー", "ctrl+k ctrl+shift+c|pc:ctrl+shift+alt+c|mac:shift+alt+cmd+c|ctrl+k ctrl+shift+alt+c", path => CopyPath(Path.GetRelativePath(Root, path)));
        OnPath("file.revealInFileManager", "ファイルマネージャーで表示", "shift+alt+r|pc:ctrl+alt+r|mac:alt+cmd+r", path => Start(async () => { await FileManager.OpenAsync(path).ConfigureAwait(false); return true; }, _ => { }));
    }

    void CopyPath(string path)
    {
        Copy(path);
        Info($"コピーしました: {path}");
    }

    public void OpenPath(string path)
    {
        path = Path.GetFullPath(FileNames.ExpandHome(path), Root);
        if (Directory.Exists(path)) OpenFolder(path);
        else if (File.Exists(path)) OpenFile(path);
        else Error($"見つかりません: {path}");
    }
}
