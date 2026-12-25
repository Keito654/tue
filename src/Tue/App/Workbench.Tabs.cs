using System.Diagnostics;
using Tue.Editing;
using Tue.Text;
using XenoAtom.Terminal.UI.Controls;

namespace Tue.App;

sealed partial class Workbench
{
    /// <summary>How soon Ctrl+Tab has to come again to go one tab further back. Terminals do not tell when Ctrl is let go.</summary>
    static readonly TimeSpan WalkPause = TimeSpan.FromSeconds(1);

    // As many as VS Code and ttt keep.
    const int MostClosed = 20;

    // The last one at the end. A split that is closed must not stay in memory with all it had.
    readonly List<(string Path, Position Caret, WeakReference<EditorGroup> Group, int Index)> _closed = [];
    // The last one first.
    readonly List<Tab> _used = [];
    (Tab[] Tabs, int At, long Since)? _walk;

    void RegisterTabs()
    {
        ActiveEditorChanged += () => { if (_walk is not { } walk || walk.Tabs[walk.At] != ActiveTab) EndWalk(); };
        Typed += (_, _) => EndWalk();
        void App(string id, string title, string? keys, Action run) => Commands.Add(id, title, keys, Scope.App, run);
        void OnTab(string id, string title, string? keys, Action<Tab> run) => App(id, title, keys, () => { if (ActiveTab is { } tab) run(tab); });

        App("tab.nextRecent", "前に使ったタブへ移動", "ctrl+tab|ctrl+k l", () => StepRecentTab(1));
        App("tab.prevRecent", "いちばん前に使ったタブへ移動", "ctrl+shift+tab|ctrl+k shift+l", () => StepRecentTab(-1));
        for (var i = 1; i <= 9; i++)
        {
            var at = i - 1;
            App($"tab.goTo{i}", $"{i} 番目のタブへ移動", $"alt+{i}|mac:ctrl+{i}", () => { if (at < Editors.Active.Tabs.Count) SelectTab(at); });
        }
        App("tab.goToLast", "最後のタブへ移動", "alt+0|pc:ctrl+9|mac:ctrl+0|cmd+9", () => SelectTab(Editors.Active.Tabs.Count - 1));
        for (var i = 1; i <= 8; i++)
        {
            var at = i - 1;
            App($"focus.group{i}", $"{i} 番目のグループへ移動", $"pc:ctrl+{i}|cmd+{i}", () => FocusGroup(at));
        }

        OnTab("tab.moveLeft", "タブを左へ移動", "ctrl+shift+pageup", tab => MoveTab(tab, -1));
        OnTab("tab.moveRight", "タブを右へ移動", "ctrl+shift+pagedown", tab => MoveTab(tab, 1));
        OnTab("tab.moveToNextGroup", "タブを次のグループへ移す", "ctrl+alt+right|ctrl+cmd+right", tab => MoveToGroup(tab, GroupBeside(1) ?? (Editors.Active.Tabs.Count > 1 ? Split() : null)));
        OnTab("tab.moveToPrevGroup", "タブを前のグループへ移す", "ctrl+alt+left|ctrl+cmd+left", tab => MoveToGroup(tab, GroupBeside(-1)));
        OnTab("tab.moveToFirstGroup", "タブを最初のグループへ移す", "shift+alt+1|ctrl+cmd+1", tab => MoveToGroup(tab, Editors.Groups[0]));
        OnTab("tab.moveToLastGroup", "タブを最後のグループへ移す", "shift+alt+9|ctrl+cmd+9", tab => MoveToGroup(tab, Editors.Groups[^1]));
        OnTab("editor.openToSide", "横に開く", null, tab => { if (tab.Duplicate() is { } copy) { if (TurnToSide()) OpenTab(copy); else copy.OnClosed(); } });

        App("tab.reopenClosed", "閉じたタブを開く", "ctrl+shift+t|shift+cmd+t|ctrl+k shift+t", ReopenClosedTab);
        App("tab.closeOthers", "ほかのタブを閉じる", "mac:alt+cmd+t", () => CloseTabs(Editors.Active.Tabs.Where(tab => tab != ActiveTab)));
        App("tab.closeAllSaved", "保存済みのタブを閉じる", "ctrl+k u", () => CloseTabs(Editors.Active.Tabs.Where(tab => !tab.IsDirty)));
        App("tab.closeGroup", "グループのタブをすべて閉じる", "ctrl+k w", () => CloseTabs(Editors.Active.Tabs));
        App("tab.closeAll", "すべてのタブを閉じる", "ctrl+k ctrl+w|ctrl+k ctrl+shift+w", () => CloseTabs(Editors.Tabs));

        App("editor.closeSplit", "分割を閉じる", null, CloseSplit);
        App("editor.equalizeGroups", "分割の幅をそろえる", "ctrl+k =", Editors.EvenOut);
        App("editor.maximizeGroup", "グループの最大化の切り替え", "ctrl+k ctrl+m|ctrl+k x", Editors.ToggleMaximized);

        EditorGroup? Split() => Editors.Split(sideBySide: true);
    }

    void SelectTab(int at)
    {
        Editors.Active.Select(at);
        Editors.FocusActive();
    }

    void EndWalk()
    {
        _walk = null;
        if (ActiveTab is not { } tab) return;
        _used.RemoveAll(used => used == tab || !Editors.Tabs.Contains(used));
        _used.Insert(0, tab);
    }

    /// <summary>Goes through the tabs of the group from the last used one to the first.</summary>
    void StepRecentTab(int step)
    {
        if (_walk is { } last && Stopwatch.GetElapsedTime(last.Since) > WalkPause) EndWalk();
        var (tabs, at, _) = _walk ?? ([.. _used.Where(Editors.Active.Tabs.Contains)], 0, 0);
        if (tabs.Length < 2) return;
        at = (at + step + tabs.Length) % tabs.Length;
        _walk = (tabs, at, Stopwatch.GetTimestamp());
        SelectTab(Editors.Active.Tabs.ToList().IndexOf(tabs[at]));
    }

    void FocusGroup(int at)
    {
        var groups = Editors.Groups;
        // As in VS Code, the number after the last group makes a new one.
        if (at > groups.Count) return;
        Editors.Active = at < groups.Count ? groups[at] : groups[^1];
        if (at == groups.Count && Editors.Split(sideBySide: true) is null) Error("これ以上は分割できません");
        Editors.FocusActive();
    }

    EditorGroup? GroupBeside(int step)
    {
        var groups = Editors.Groups;
        return groups.ElementAtOrDefault(groups.ToList().IndexOf(Editors.Active) + step);
    }

    /// <summary>Makes the group on the right the active one, or a new one there. An empty group is free to use as it is. Shows an error when there are too many.</summary>
    public bool TurnToSide()
    {
        var group = Editors.Neighbor(1, 0);
        if (group is not null) Editors.Active = group;
        if (Editors.Active.Tabs.Count == 0 || group is not null || Editors.Split(sideBySide: true) is not null) return true;
        Error("これ以上は分割できません");
        return false;
    }

    void MoveTab(Tab tab, int step)
    {
        var (group, at) = (Editors.Active, Editors.Active.Selected);
        if (at + step >= 0 && at + step < group.Tabs.Count) group.Move(at, at + step);
    }

    void MoveToGroup(Tab tab, EditorGroup? to)
    {
        if (to is null || Editors.Groups.FirstOrDefault(group => group.Tabs.Contains(tab)) is not { } from || from == to) return;
        var same = to.Tabs.ToList().FindIndex(other => other.Key == tab.Key);
        from.Remove(tab, close: same >= 0);
        tab.IsPreview = false;
        if (same >= 0) to.Select(same); else to.Add(tab);
        Editors.Collapse(from);
        Editors.Active = to;
        Editors.FocusActive();
    }

    /// <summary>Closes the active group. Its tabs go on in the one beside it.</summary>
    void CloseSplit()
    {
        if ((GroupBeside(-1) ?? GroupBeside(1)) is not { } to) return;
        var (from, current) = (Editors.Active, ActiveTab);
        foreach (var tab in from.Tabs.ToArray()) MoveToGroup(tab, to);
        if (current is not null && to.Tabs.ToList().FindIndex(tab => tab.Key == current.Key) is >= 0 and var at) to.Select(at);
        else Editors.Collapse(from);
        Editors.FocusActive();
    }

    void CloseTabs(IEnumerable<Tab> tabs)
    {
        // The ones in front go last, so that nothing behind them comes up in between and "open closed tab" starts with them.
        var closing = tabs.OrderBy(tab => Editors.Groups.Any(group => group.Current == tab)).ToArray();
        var dirty = (from tab in closing where tab.IsDirty && !IsShownElsewhere(tab, closing) select tab.Document!).Distinct().ToArray();
        if (dirty.Length == 0) CloseNow();
        else Choose($"保存していないファイルがあります: {string.Join(", ", dirty.Select(document => document.Title))}", ("すべて保存して閉じる", () => SaveAll(dirty, CloseNow)), ("保存せずに閉じる", CloseNow));

        void CloseNow() { foreach (var tab in closing) this.CloseNow(tab); }
    }

    bool IsShownElsewhere(Tab tab, params Tab[] closing) => tab.Document is { } document && Editors.Tabs.Any(other => other != tab && !closing.Contains(other) && other.Document == document);

    void RememberClosed(EditorGroup group, Tab tab)
    {
        if (tab is not FileTab { Editor: { Document.Path: { } path } editor }) return;
        _closed.RemoveAll(closed => closed.Path == path);
        _closed.Add((path, editor.Caret, new(group), group.Tabs.ToList().IndexOf(tab)));
        if (_closed.Count > MostClosed) _closed.RemoveAt(0);
    }

    void ReopenClosedTab()
    {
        while (_closed is [.., var closed])
        {
            _closed.RemoveAt(_closed.Count - 1);
            var group = Editors.Groups.FirstOrDefault(group => closed.Group.TryGetTarget(out var before) && group == before) ?? Editors.Active;
            if (!File.Exists(closed.Path) || group.Tabs.Any(tab => tab.Key == FileTab.KeyOf(closed.Path))) continue;
            Editors.Active = group;
            if (OpenFile(closed.Path, closed.Caret) is not null) group.Move(group.Selected, Math.Min(closed.Index, group.Tabs.Count - 1));
            return;
        }
        Info("閉じたタブはありません");
    }

    IEnumerable<MenuItem> TabMenu(EditorGroup group, Tab? tab)
    {
        Editors.Active = group;
        if (tab is null)
        {
            var reopen = Commands.Entry("tab.reopenClosed");
            reopen.IsEnabled = _closed.Count > 0;
            return [reopen, .. Entries(null, "tab.closeAll", "tab.closeAllSaved", null, "tab.splitRight", "tab.splitDown"),
                .. Editors.Groups.Count > 1 ? Entries("editor.closeSplit", "editor.equalizeGroups", "editor.maximizeGroup") : [],
                .. ActiveTab?.Document?.Path is null ? [] : Entries(null, "file.copyAbsolutePath", "file.copyRelativePath")];
        }
        var isFile = tab.Document?.Path is not null;
        return
        [
            .. Entries("tab.close", "tab.closeOthers", "tab.closeAll", "tab.closeAllSaved", null, "tab.pin"),
            .. group.Selected > 0 ? Entries("tab.moveLeft") : [],
            .. group.Selected < group.Tabs.Count - 1 ? Entries("tab.moveRight") : [],
            .. isFile ? Entries(null, "file.copyAbsolutePath", "file.copyRelativePath", "file.revealInFileManager", "explorer.revealActiveFile") : [],
            .. Entries(null, "editor.openToSide", "tab.splitRight", "tab.splitDown"),
        ];
    }

    /// <summary>Menu entries for commands. Null is a line between them.</summary>
    IEnumerable<MenuItem> Entries(params string?[] ids) => ids.Select(id => id is null ? MenuItem.Separator() : Commands.Entry(id));
}
