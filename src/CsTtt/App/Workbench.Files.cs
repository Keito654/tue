using CsTtt.Editing;
using CsTtt.Files;
using CsTtt.Settings;
using CsTtt.Text;
using XenoAtom.Terminal.UI.Controls;

namespace CsTtt.App;

sealed partial class Workbench
{
    public Tab? ActiveTab => Editors.Active.Current;
    public EditorView? ActiveEditor => ActiveTab?.Editor;

    IEnumerable<Document> Documents => Editors.Tabs.Select(t => t.Document).OfType<Document>().Distinct();

    /// <summary>The document of an open file, or null. Paths must be absolute.</summary>
    public Document? FindDocument(string path) => Documents.FirstOrDefault(d => !d.IsReadOnly && d.Storage is null && d.Path is { } open && FileNames.IsSame(open, path));

    /// <summary>The shared document of a file, so that edits show in every view of it.</summary>
    /// <exception cref="NotTextException">The file is binary or in an encoding that is not supported.</exception>
    public Document GetDocument(string path)
    {
        path = Path.GetFullPath(path);
        return FindDocument(path) ?? Document.Open(FileNames.AsStored(path), Settings, Post);
    }

    /// <summary>Opens a file in the active group, or selects its tab there.</summary>
    /// <param name="preview">True for a tab that the next preview replaces.</param>
    /// <param name="focus">False keeps the focus where it is, such as in the explorer.</param>
    public EditorView? OpenFile(string path, Position? at = null, Position? selectTo = null, bool preview = false, bool focus = true)
    {
        path = Path.GetFullPath(path);
        try
        {
            var document = GetDocument(path);
            var tab = Editors.Active.Tabs.FirstOrDefault(t => t.Key == FileTab.KeyOf(document.Path!)) ?? new FileTab(document, () => Settings.Editor) { IsPreview = preview };
            if (!preview) tab.IsPreview = false;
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

    /// <summary>Shows a tab in the active group. A tab with the same key is selected instead, and the new one is dropped.</summary>
    public Tab OpenTab(Tab tab, bool focus = true)
    {
        var group = Editors.Active;
        if (group.Tabs.ToList().FindIndex(t => t.Key == tab.Key) is >= 0 and var at)
        {
            if (group.Tabs[at] != tab) tab.OnClosed();
            group.Select(at);
        }
        else
        {
            if (tab.Editor is { } editor) Watch(editor);
            group.Add(tab);
        }
        if (focus) Focus(group.Current!.FocusTarget);
        return group.Current!;
    }

    /// <summary>Reports caret moves of an editor to the status bar and to <see cref="CaretMoved"/>.</summary>
    public void Watch(EditorView editor) => editor.Moved += moved =>
    {
        if (moved != ActiveEditor) return;
        _status.Redraw();
        CaretMoved?.Invoke();
    };

    public void SplitActive(bool sideBySide)
    {
        var copy = ActiveTab?.Duplicate();
        if (Editors.Split(sideBySide) is null) { Error("これ以上は分割できません"); copy?.OnClosed(); return; }
        if (copy is not null) OpenTab(copy);
        else Editors.FocusActive();
    }

    // ---- Closing ----

    /// <summary>Closes a tab, asking first when that would lose changes.</summary>
    public void Close(EditorGroup group, Tab tab)
    {
        var shownElsewhere = tab.Document is { } document && Editors.Tabs.Any(t => t != tab && t.Document == document);
        if (!tab.IsDirty || shownElsewhere) { CloseNow(group, tab); return; }
        Choose($"{tab.Title} の変更を保存しますか？",
            ("保存", () => Save(tab.Document!, () => CloseNow(group, tab))),
            ("保存しない", () => CloseNow(group, tab)));
    }

    public void CloseNow(EditorGroup group, Tab tab)
    {
        var hadFocus = group.HasFocusWithin || Focused is null;
        group.Remove(tab);
        Editors.Collapse(group);
        if (hadFocus) Editors.FocusActive();
    }

    /// <summary>Closes a tab wherever it is, without asking.</summary>
    public void CloseNow(Tab tab)
    {
        if (Editors.Groups.FirstOrDefault(g => g.Tabs.Contains(tab)) is { } group) CloseNow(group, tab);
    }

    IEnumerable<MenuItem> TabMenu(EditorGroup group)
    {
        Editors.Active = group;
        yield return Commands.Entry("tab.splitRight");
        yield return Commands.Entry("tab.splitDown");
        if (group.Current is null) yield break;
        yield return MenuItem.Separator();
        yield return Commands.Entry("tab.pin");
        yield return Commands.Entry("tab.close");
        yield return new MenuItem("他のタブを閉じる", () => { foreach (var tab in group.Tabs.Where(t => t != group.Current && !t.IsDirty).ToArray()) CloseNow(group, tab); });
    }

    public void Quit()
    {
        var dirty = Documents.Where(d => d.IsDirty).ToArray();
        if (dirty.Length == 0) { Stop(); return; }
        Choose($"保存していないファイルがあります: {string.Join(", ", dirty.Select(d => d.Title))}",
            ("すべて保存して終了", () => SaveAll(dirty, Stop)),
            ("保存せずに終了", Stop));
    }

    void SaveAll(IReadOnlyList<Document> documents, Action then)
    {
        if (documents.Count == 0) then();
        else Save(documents[0], () => SaveAll([.. documents.Skip(1)], then));
    }

    void Stop()
    {
        foreach (var tab in Editors.Tabs.ToArray()) tab.OnClosed();
        Closing?.Invoke();
        _app?.Stop();
    }

    /// <summary>The app is about to end. Stop child programs here.</summary>
    public event Action? Closing;

    // ---- Saving ----

    /// <summary>Saves a document and then runs <paramref name="then"/>. Nothing runs when the user cancels or saving fails.</summary>
    public void Save(Document document, Action? then = null)
    {
        if (document.IsReadOnly) return;
        if (document.Path is null) SaveAs(document, then);
        else if (document.ChangedOnDisk) Choose($"{document.Title} はディスク上で変更されています。上書きしますか？", ("上書き", () => Write(document, null, then)));
        else Write(document, null, then);
    }

    public void SaveAs(Document document, Action? then = null, TextEncoding? encoding = null) => Prompt("名前を付けて保存", document.Path is null ? "" : Path.GetRelativePath(Root, document.Path), name =>
    {
        var path = Path.GetFullPath(name, Root);
        if (Directory.Exists(path)) Error($"{name} はフォルダです");
        else if (File.Exists(path) && path != document.Path) Choose($"{name} は既にあります。上書きしますか？", ("上書き", () => Write(document, path, then, encoding)));
        else Write(document, path, then, encoding);
    });

    void Write(Document document, string? newPath, Action? then, TextEncoding? encoding = null)
    {
        try { document.Save(Settings.Editor, newPath, encoding); }
        catch (NotEncodableException e)
        {
            Choose($"{e.Message}。このファイルを UTF-8 で保存しますか？", ("UTF-8 で保存", () => Write(document, newPath, then, TextEncoding.Utf8)));
            return;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error($"保存できません: {e.Message}"); return; }
        Info($"{document.Title} を保存しました");
        if (document.Path == SettingsPath) ReloadSettings();
        FilesChanged?.Invoke();
        then?.Invoke();
    }

    /// <summary>Lets the user store the active file in another encoding, or read it again when the detected one is wrong.</summary>
    void ChangeEncoding()
    {
        if (ActiveEditor?.Document is not { IsReadOnly: false } document) return;
        Choose($"{document.Title} の文字コードは {document.Format.EncodingName} です", [
            ("別の文字コードで保存", () => Pick(encoding => { if (document.Path is null) SaveAs(document, encoding: encoding); else Write(document, null, null, encoding); })),
            .. document.Stamp is null || document.Storage is not null ? Array.Empty<(string, Action)>() : [("別の文字コードで開き直す", () => Pick(Reopen))],
        ]);

        void Pick(Action<TextEncoding> then)
            => Choose("文字コードを選んでください", [.. Enum.GetValues<TextEncoding>().Where(e => e != document.Format.Encoding).Select(e => (TextFormat.NameOf(e), (Action)(() => then(e))))]);

        void Reopen(TextEncoding encoding)
        {
            if (document.IsDirty) { Error($"{document.Title} には保存していない変更があります。先に保存するか、元に戻してください"); return; }
            try { document.Reload(Settings.Editor, encoding); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error($"{document.Title} は {TextFormat.NameOf(encoding)} として読めません"); }
        }
    }

    void ReloadSettings()
    {
        var (settings, error) = SettingsFile.Load(SettingsPath);
        if (error is not null) { Error(error); return; }
        Settings = settings;
        SettingsChanged?.Invoke();
        foreach (var tab in Editors.Tabs) tab.Editor?.RefreshRows();
    }

    public void OpenSettings()
    {
        try { SettingsFile.EnsureExists(SettingsPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(e.Message); return; }
        OpenFile(SettingsPath);
    }

    /// <summary>Writes unsaved text to the temporary folder after a crash and returns the paths.</summary>
    public IEnumerable<string> SaveRecovery()
    {
        foreach (var document in Documents.Where(d => d.IsDirty))
        {
            var path = Path.Combine(Path.GetTempPath(), $"cs-ttt-{DateTime.Now:yyyyMMdd-HHmmss}-{document.Title}");
            // UTF-8 has every character, so this cannot fail over one.
            TextFile.Save(path, document.FileLines, document.Format with { Encoding = TextEncoding.Utf8 });
            yield return path;
        }
    }

    // ---- Changes made elsewhere ----

    /// <summary>Call after changing files outside the editor, so that open files, explorer and git status follow.</summary>
    public void NotifyFilesChanged()
    {
        ReloadChangedFiles();
        FilesChanged?.Invoke();
    }

    /// <summary>Takes over text that other programs wrote. Files with unsaved changes are kept and reported.</summary>
    void ReloadChangedFiles()
    {
        foreach (var document in Documents.Where(d => d.ChangedOnDisk).ToArray())
        {
            if (document.IsDirty)
            {
                Error($"{document.Title} はディスク上で変更されました。編集中の内容は残しています");
                document.IgnoreDiskChange();
                continue;
            }
            try { document.Reload(Settings.Editor); }
            catch (IOException e) { Error(e.Message); document.IgnoreDiskChange(); }
            if (document.Path == SettingsPath) ReloadSettings();
        }
    }

    /// <summary>Open files follow a renamed file or folder.</summary>
    public void OnPathRenamed(string from, string to)
    {
        foreach (var document in Documents)
        {
            if (document.Path == from) document.Rename(to);
            else if (document.Path?.StartsWith(from + Path.DirectorySeparatorChar, StringComparison.Ordinal) == true) document.Rename(to + document.Path[from.Length..]);
        }
        FilesChanged?.Invoke();
    }

    /// <summary>Closes the tabs of a deleted file or folder. Tabs with unsaved changes stay open.</summary>
    public void OnPathDeleted(string path)
    {
        foreach (var tab in Editors.Tabs.Where(t => !t.IsDirty && t.Document?.Path is { } p && (p == path || p.StartsWith(path + Path.DirectorySeparatorChar, StringComparison.Ordinal))).ToArray()) CloseNow(tab);
        FilesChanged?.Invoke();
    }

    public void OpenFolder(string path)
    {
        path = Path.GetFullPath(path, Root);
        if (!Directory.Exists(path)) { Error($"フォルダがありません: {path}"); return; }
        Root = path;
        RootChanged?.Invoke();
        FilesChanged?.Invoke();
        Info(path);
    }
}
