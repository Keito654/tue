using System.Text.Json.Nodes;
using Tue.Editing;
using Tue.Files;
using Tue.Markdown;
using Tue.Settings;
using Tue.Text;

namespace Tue.App;

sealed partial class Workbench
{
    public Tab? ActiveTab => Editors.Active.Current;
    public EditorView? ActiveEditor => ActiveTab?.Editor;

    IEnumerable<Document> Documents => Editors.Tabs.Select(t => t.Document).OfType<Document>().Distinct();

    public Document? FindDocument(string path) => Documents.FirstOrDefault(d => !d.IsReadOnly && d.Storage is null && d.Path is { } open && FileNames.IsSame(open, path));

    public Document GetDocument(string path)
    {
        path = FileNames.Canonical(path);
        return FindDocument(path) ?? Followed(Document.Open(path, Settings, Post));
    }

    /// <param name="aside">Opens it in the group to the right, which is made when there is none.</param>
    public EditorView? OpenFile(string path, Position? at = null, Position? selectTo = null, bool preview = false, bool focus = true, bool aside = false)
    {
        try
        {
            var document = GetDocument(path);
            // Only now, because a file that cannot be opened would leave an empty group behind.
            if (aside && !TurnToSide()) return null;
            var tab = Editors.Active.Tabs.FirstOrDefault(t => t.Key == FileTab.KeyOf(document.Path!)) ?? new FileTab(document, () => Settings.Editor) { IsPreview = preview };
            if (!preview || !Settings.Editor.PreviewTabs) tab.IsPreview = false;
            OpenTab(tab, focus);
            if (at is { } position) tab.Editor!.GoTo(position, selectTo);
            return tab.Editor;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error(e.Message);
            return null;
        }
    }

    public Tab OpenTab(Tab tab, bool focus = true)
    {
        Editors.IsVisible = true;
        var group = Editors.Active;
        if (group.Tabs.ToList().FindIndex(t => t.Key == tab.Key) is >= 0 and var at)
        {
            if (group.Tabs[at] != tab) tab.OnClosed();
            group.Select(at);
        }
        else
        {
            if (tab.Editor is { } editor) Watch(editor);
            tab.IsPreview &= Settings.Editor.PreviewTabs;
            group.Add(tab);
        }
        if (focus) Focus(group.Current!.FocusTarget);
        return group.Current!;
    }

    public void Watch(EditorView editor)
    {
        editor.IsActive = () => ActiveEditor == editor;
        editor.UsesMarkdownEditing = () => MarkdownFeature.IsEditingEnabled(Settings, editor.Document);
        editor.Typed += (typed, text) => Typed?.Invoke(typed, text);
        editor.Edited += edited => _lastEdit = (NameOf(edited.Document), edited.Caret);
        editor.MenuWanted += ShowMenu;
        editor.Moved += moved =>
        {
            if (moved != ActiveEditor) return;
            _status.Redraw();
            CaretMoved?.Invoke();
        };
    }

    public void SplitActive(bool sideBySide)
    {
        var copy = ActiveTab?.Duplicate();
        if (Editors.Split(sideBySide) is null) { Error("これ以上は分割できません"); copy?.OnClosed(); return; }
        if (copy is not null) OpenTab(copy);
        else Editors.FocusActive();
    }

    public void Close(EditorGroup group, Tab tab)
    {
        if (!tab.IsDirty || IsShownElsewhere(tab)) { CloseNow(group, tab); return; }
        Ask($"{tab.Title} の変更を保存しますか？", ^1, ("保存しない(N)", () => CloseNow(group, tab)), Cancel, ("保存(S)", () => Save(tab.Document!, () => CloseNow(group, tab))));
    }

    public void CloseNow(EditorGroup group, Tab tab)
    {
        var hadFocus = group.HasFocusWithin || Focused is null;
        RememberClosed(group, tab);
        group.Remove(tab);
        Editors.Collapse(group);
        if (hadFocus) Editors.FocusActive();
    }

    public void CloseNow(Tab tab)
    {
        if (Editors.Groups.FirstOrDefault(g => g.Tabs.Contains(tab)) is { } group) CloseNow(group, tab);
    }

    public void Quit()
    {
        if (_stopped) return;
        var dirty = Documents.Where(d => d.IsDirty).ToArray();
        if (dirty.Length == 0) { Stop(); return; }
        AskToSave(dirty, "終了", Stop);
    }

    void AskToSave(IReadOnlyList<Document> dirty, string what, Action then)
        => Ask($"保存していないファイルがあります: {string.Join(", ", dirty.Select(document => document.Title))}", ^1, Cancel, ($"保存せずに{what}(N)", then), ($"すべて保存して{what}(S)", () => SaveAll(dirty, then)));

    void SaveAll(IReadOnlyList<Document> documents, Action then)
    {
        if (documents.Count == 0) then();
        else Save(documents[0], () => SaveAll([.. documents.Skip(1)], then));
    }

    void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        if (Interlocked.Exchange(ref _tickStop, null) is { } tickStop)
        {
            tickStop.Cancel();
            tickStop.Dispose();
        }
        foreach (var tab in Editors.Tabs.ToArray()) tab.OnClosed();
        Closing?.Invoke();
        _pointer.Reset();
        _app?.Stop();
    }

    public event Action? Closing;
    /// <summary>A signal ends tue right after this. It comes on another thread and asks nothing, so only what is quick and safe there belongs here.</summary>
    public event Action? Killed;

    public void Save(Document document, Action? then = null)
    {
        if (document.IsReadOnly) return;
        if (document.Path is null) SaveAs(document, then);
        else WriteBack(document, then);
    }

    void WriteBack(Document document, Action? then = null, TextEncoding? encoding = null)
    {
        if (document.ChangedOnDisk) Choose($"{document.Title} はディスク上で変更されています。上書きしますか？", ("上書き(O)", () => Write(document, null, then, encoding)));
        else Write(document, null, then, encoding);
    }

    public void SaveAs(Document document, Action? then = null, TextEncoding? encoding = null) => Prompt("名前を付けて保存", document.Path is null ? "" : Path.GetRelativePath(Root, document.Path), name =>
    {
        var path = FileNames.Canonical(Path.GetFullPath(FileNames.ExpandHome(name), Root));
        if (Directory.Exists(path)) Error($"{name} はフォルダです");
        else if (document.Path is { } open && FileNames.IsSame(path, open)) WriteBack(document, then, encoding);
        else if (File.Exists(path)) Choose($"{name} は既にあります。上書きしますか？", ("上書き(O)", () => Write(document, path, then, encoding)));
        else Write(document, path, then, encoding);
    });

    void Write(Document document, string? newPath, Action? then, TextEncoding? encoding = null)
    {
        try { document.Save(Settings.Editor, newPath, encoding); }
        catch (NotEncodableException e)
        {
            Ask($"{e.Message}。このファイルを UTF-8 で保存しますか？", ^1, Cancel, ("UTF-8 で保存(S)", () => Write(document, newPath, then, TextEncoding.Utf8)));
            return;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error($"保存できません: {e.Message}");
            // What a failed attempt left on the disk is no news, and would replace the message.
            if (document.Path is not null) document.IgnoreDiskChange();
            return;
        }
        Info($"{document.Title} を保存しました");
        if (document.Path is { } saved && FileNames.IsSame(saved, SettingsPath)) ReloadSettings();
        if (document.Path is { } keys && FileNames.IsSame(keys, KeybindingsPath)) ReloadKeybindings();
        FilesChanged?.Invoke();
        then?.Invoke();
    }

    void ChangeEncoding()
    {
        if (ActiveEditor?.Document is not { IsReadOnly: false } document) return;
        Ask($"{document.Title} の文字コードは {document.Format.EncodingName} です", 1, [
            Cancel, ("別の文字コードで保存(S)", () => Pick(encoding => { if (document.Path is null) SaveAs(document, encoding: encoding); else WriteBack(document, encoding: encoding); })),
            .. document.Stamp is null || document.Storage is not null ? Array.Empty<(string, Action)>() : [("別の文字コードで開き直す(R)", () => Pick(Reopen))],
        ]);

        void Pick(Action<TextEncoding> then)
            => Ask("文字コードを選んでください", 1, [Cancel, .. Enum.GetValues<TextEncoding>().Where(e => e != document.Format.Encoding).Select(e => (TextFormat.NameOf(e), (Action)(() => then(e))))]);

        void Reopen(TextEncoding encoding)
        {
            if (document.IsDirty) { Error($"{document.Title} には保存していない変更があります。先に保存するか、元に戻してください"); return; }
            try { document.Reload(Settings.Editor, encoding); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error($"{document.Title} は {TextFormat.NameOf(encoding)} として読めません"); }
        }
    }

    public bool ChangeSettings(params ReadOnlySpan<(string Key, JsonNode? Value)> changes)
    {
        foreach (var (key, value) in changes)
            if (key == "theme" && ThemeFile.Load(ThemeFolder, (string)value!).Error is { } unreadable) { Error(unreadable); return false; }
        if (SettingsFile.Write(SettingsPath, changes) is { } error) { Error(error); return false; }
        foreach (var (key, _) in changes)
            if (key.Split('.') is ["editor", .. var place, "wordWrap"]) _wordWrap.Remove(place is [_, var language] ? language : "");
        ReloadSettings();
        return true;
    }

    readonly Dictionary<string, (bool Saved, bool Shown)> _wordWrap = [];

    void ReloadSettings()
    {
        var (settings, error) = SettingsFile.Load(SettingsPath);
        if (settings is not null)
        {
            var editor = settings.Editor;
            foreach (var (language, (saved, shown)) in _wordWrap)
            {
                if ((settings.Editor.OwnerOfWordWrap(language) ?? "") == language && settings.Editor.WordWrapIn(language).IsOn == saved) editor = editor.WithWordWrap(language, shown);
                else _wordWrap.Remove(language);
            }
            Settings = settings with { Editor = editor };
            PreviewTheme(null);
            if (Icons.Use(settings.Appearance) is { } refused) Error(refused);
            SettingsChanged?.Invoke();
            foreach (var tab in Editors.Tabs) tab.Editor?.RefreshRows();
        }
        if (error is not null) Error(error);
    }

    public void OpenSettings()
    {
        try { SettingsFile.EnsureExists(SettingsPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(e.Message); return; }
        OpenFile(SettingsPath);
    }

    public IEnumerable<string> SaveRecovery()
    {
        const int longestTitle = 60;
        var invalid = Path.GetInvalidFileNameChars();
        foreach (var (at, document) in Documents.Where(d => d.IsDirty).Index())
        {
            var raw = document.Title[^Math.Min(longestTitle, document.Title.Length)..];
            var title = string.Create(raw.Length, (raw, invalid), static (span, state) =>
            {
                for (var i = 0; i < state.raw.Length; i++)
                    span[i] = Array.IndexOf(state.invalid, state.raw[i]) >= 0 ? '_' : state.raw[i];
            });
            var path = Path.Combine(Path.GetTempPath(), $"tue-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}-{at + 1}-{title}");
            using (var file = TextFile.CreatePrivate(path)) TextFile.Write(file, document.FileLines, document.Format with { Encoding = TextEncoding.Utf8 });
            yield return path;
        }
    }

    /// <param name="byOthers">True when another program made the change. Open files then follow it only with the setting editor.autoReload.</param>
    public void NotifyFilesChanged(bool byOthers = false)
    {
        ReloadChangedFiles(byOthers);
        FilesChanged?.Invoke();
    }

    void ReloadChangedFiles(bool byOthers)
    {
        foreach (var document in Documents.Where(d => d.HasNewsOnDisk).ToArray())
        {
            if (document.IsDirty)
            {
                Error($"{document.Title} はディスク上で変更されました。編集中の内容は残しています");
                document.IgnoreDiskChange();
                continue;
            }
            if (byOthers && !Settings.Editor.AutoReload) continue;
            try { document.Reload(Settings.Editor); }
            catch (NotTextException e) { Error(e.Message); document.IgnoreDiskChange(); continue; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Most often another program still holds the file open.
                if (!document.ReloadFailed) Error(e.Message);
                document.ReloadFailed = true;
                continue;
            }
            if (document.Path is { } reloaded && FileNames.IsSame(reloaded, SettingsPath)) ReloadSettings();
            if (document.Path is { } keys && FileNames.IsSame(keys, KeybindingsPath)) ReloadKeybindings();
        }
    }

    public void OnPathRenamed(string from, string to)
    {
        foreach (var document in Documents) if (document.Path is { } open && NewPathOf(open) is var path && path != open) document.Rename(path);
        _history.Rename(NewPathOf);
        for (var i = 0; i < _closed.Count; i++) _closed[i] = _closed[i] with { Path = NewPathOf(_closed[i].Path) };
        FilesChanged?.Invoke();

        string NewPathOf(string path) => FileNames.IsSame(path, from) ? to : FileNames.IsSameOrUnder(path, from) ? Path.Combine(to, RelativePathUnder(path, from)) : path;
    }

    static string RelativePathUnder(string path, string folder)
    {
        var f = Path.TrimEndingDirectorySeparator(folder);
        var sep = Path.EndsInDirectorySeparator(f) ? f : f + Path.DirectorySeparatorChar;
        if (path.StartsWith(sep, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return path[sep.Length..];
        if (OperatingSystem.IsWindows())
            return Path.GetRelativePath(folder, path);
        var parts = new Stack<string>();
        for (var cur = Path.TrimEndingDirectorySeparator(path); cur is not null; cur = Path.GetDirectoryName(cur))
        {
            if (FileNames.Fold(cur) == FileNames.Fold(f)) break;
            parts.Push(Path.GetFileName(cur));
        }
        return Path.Combine([.. parts]);
    }

    public void OnPathDeleted(string path)
    {
        foreach (var tab in Editors.Tabs.Where(t => !t.IsDirty && t.Document?.Path is { } p && FileNames.IsSameOrUnder(p, path)).ToArray()) CloseNow(tab);
        FilesChanged?.Invoke();
    }

    public void OpenFolder(string path)
    {
        path = Path.GetFullPath(FileNames.ExpandHome(path), Root);
        if (!Directory.Exists(path)) { Error($"フォルダがありません: {path}"); return; }
        Root = FileNames.Real(path);
        OpenedFolders = [Root, .. OpenedFolders.Where(folder => folder != Root)];
        RootChanged?.Invoke();
        FilesChanged?.Invoke();
        Info(path);
    }
}
