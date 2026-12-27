using Tue.App;
using Tue.Explorer;
using Tue.SourceControl;
using Tue.Terminals;

namespace Tue.Tests.App;

[TestClass]
public class TabTests
{
    static TestApp Start(params string[] open) => Start(KeyEncoding.Kitty, open);

    static TestApp Start(KeyEncoding keys, params string[] open)
    {
        var app = new TestApp(keys, [.. "abcdef".Select(name => ($"{name}.txt", $"one {name}\ntwo\nthree"))]);
        foreach (var name in open) app.Open($"{name}.txt");
        return app;
    }

    /// <summary>The tabs of all groups. "a [b] | *[c]" has two groups, with c in the active one.</summary>
    static string Tabs(TestApp app) => string.Join(" | ", app.Workbench.Editors.Groups.Select(group => (group == app.Workbench.Editors.Active ? "*" : "") + string.Join(' ', group.Tabs.Select(tab => tab == group.Current ? $"[{tab.Title[0]}]" : $"{tab.Title[0]}"))));

    [TestMethod]
    public void Opens_closed_tabs_again_where_they_were()
    {
        using var app = Start("a", "b", "c");
        app.Press("alt+2", "down", "right", "ctrl+w", "ctrl+w");
        Assert.AreEqual("*[a]", Tabs(app));
        app.Press("ctrl+shift+t");
        Assert.AreEqual("*a [c]", Tabs(app));
        app.Press("ctrl+k shift+t");
        Assert.AreEqual("*a [b] c", Tabs(app));
        Assert.AreEqual((1, 1), (app.Editor.Caret.Line, app.Editor.Caret.Column));
        app.Press("ctrl+shift+t");
        Assert.Contains("閉じたタブはありません", app.Screen);
    }

    [TestMethod]
    public void Only_the_last_twenty_closed_files_open_again()
    {
        using var app = new TestApp(KeyEncoding.Kitty, [.. Enumerable.Range(0, 22).Select(i => ($"{i}.txt", $"{i}"))]);
        for (var i = 0; i < 22; i++) app.Open($"{i}.txt");
        for (var i = 0; i < 22; i++) app.Press("ctrl+w");
        for (var i = 0; i < 3; i++) app.Press("ctrl+shift+t", "ctrl+w");
        for (var i = 0; i < 20; i++) app.Press("ctrl+shift+t");
        Assert.AreEqual("0 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19", string.Join(' ', app.Workbench.Editors.Tabs.Select(tab => Path.GetFileNameWithoutExtension(tab.Title)).OrderBy(int.Parse)));
        app.Press("ctrl+shift+t");
        Assert.Contains("閉じたタブはありません", app.Screen);
    }

    [TestMethod]
    public void Closed_files_are_found_after_a_move_and_left_out_once_deleted()
    {
        using var app = Start("a", "b", "c");
        app.Press("ctrl+w", "ctrl+w");
        File.Delete(app.PathOf("b.txt"));
        File.Move(app.PathOf("c.txt"), app.PathOf("moved.txt"));
        app.Workbench.OnPathRenamed(app.PathOf("c.txt"), app.PathOf("moved.txt"));
        app.Press("ctrl+shift+t");
        Assert.AreEqual("*a [m]", Tabs(app));
    }

    [TestMethod]
    [DataRow(KeyEncoding.Kitty, "ctrl+tab", "ctrl+shift+tab")]
    [DataRow(KeyEncoding.Vt, "ctrl+k l", "ctrl+k shift+l")]
    public void Goes_through_the_tabs_in_the_order_of_their_use(object keys, string next, string last)
    {
        using var app = Start((KeyEncoding)keys, "a", "b", "c", "d");
        app.Press("alt+2");
        app.Press(next);
        Assert.AreEqual("*a b c [d]", Tabs(app));
        app.Press(next);
        Assert.AreEqual("*a b [c] d", Tabs(app));
        app.Type("x");
        app.Press(next);
        Assert.AreEqual("*a [b] c d", Tabs(app));
        app.Press("right", next);
        Assert.AreEqual("*a b c [d]", Tabs(app));
        app.Type("x");
        app.Press(last);
        Assert.AreEqual("*[a] b c d", Tabs(app));
    }

    [TestMethod]
    public void A_pause_ends_the_way_back()
    {
        using var app = Start("a", "b", "c");
        app.Press("ctrl+tab");
        Thread.Sleep(1100);
        app.Press("ctrl+tab");
        Assert.AreEqual("*a b [c]", Tabs(app));
    }

    [TestMethod]
    public void Numbers_choose_tabs_and_groups()
    {
        using var app = Start("a", "b", "c");
        app.Press("alt+1");
        Assert.AreEqual("*[a] b c", Tabs(app));
        app.Press("alt+7");
        Assert.AreEqual("*[a] b c", Tabs(app));
        app.Press("alt+0");
        Assert.AreEqual("*a b [c]", Tabs(app));
        app.Press("alt+1", "ctrl+9", "ctrl+3");
        Assert.AreEqual("*a b [c]", Tabs(app));
        app.Press("ctrl+2");
        Assert.AreEqual("a b [c] | *", Tabs(app));
        app.Open("d.txt");
        app.Press("ctrl+1");
        Assert.AreEqual("*a b [c] | [d]", Tabs(app));
    }

    [TestMethod]
    public void Tabs_move_within_and_between_groups()
    {
        using var app = Start("a", "b", "c");
        app.Press("ctrl+shift+pageup");
        Assert.AreEqual("*a [c] b", Tabs(app));
        app.Press("ctrl+shift+pageup", "ctrl+shift+pageup", "ctrl+shift+pagedown");
        Assert.AreEqual("*a [c] b", Tabs(app));
        app.Type("x");
        app.Press("ctrl+alt+right");
        Assert.AreEqual("a [b] | *[c]", Tabs(app));
        Assert.StartsWith("xone c", app.Text);
        app.Press("ctrl+z");
        Assert.StartsWith("one c", app.Text);
        app.Press("ctrl+1", "ctrl+alt+right");
        Assert.AreEqual("[a] | *c [b]", Tabs(app));
        app.Press("ctrl+alt+left");
        Assert.AreEqual("*a [b] | [c]", Tabs(app));
        app.Press("ctrl+2", "ctrl+alt+left");
        Assert.AreEqual("*a b [c]", Tabs(app));
        app.Press("ctrl+alt+right", "ctrl+\\");
        app.Open("d.txt");
        app.Press("shift+alt+1");
        Assert.StartsWith("*a b [d] | ", Tabs(app));
        app.Press("shift+alt+9");
        Assert.EndsWith("*c [d]", Tabs(app));
    }

    [TestMethod]
    public void A_group_has_every_file_only_once()
    {
        using var app = Start("a");
        app.Press("ctrl+\\");
        app.Open("b.txt");
        Assert.AreEqual("[a] | *a [b]", Tabs(app));
        app.Press("alt+1", "ctrl+alt+left");
        Assert.AreEqual("*[a] | [b]", Tabs(app));
    }

    [TestMethod]
    public void Closes_many_tabs_at_once()
    {
        using var app = Start("a", "b", "c", "d");
        app.Press("alt+2");
        app.Type("x");
        app.Press("ctrl+k u");
        Assert.AreEqual("*[b]", Tabs(app));
        app.Open("a.txt");
        app.Press("ctrl+\\");
        app.Open("c.txt");
        app.Press("ctrl+k w");
        Assert.AreEqual("*b [a]", Tabs(app));
        app.Press("ctrl+k ctrl+w");
        Assert.Contains("保存していないファイルがあります: b.txt", app.Screen);
        app.Press("escape");
        Assert.AreEqual("*b [a]", Tabs(app));
        app.Press("ctrl+k ctrl+w");
        app.ClickOn("すべて保存して閉じる");
        app.WaitFor(() => !app.Workbench.Editors.Tabs.Any(), "the end");
        Assert.StartsWith("xone b", app.Read("b.txt"));
    }

    [TestMethod]
    public void Asks_once_and_can_drop_the_changes()
    {
        using var app = Start("a", "b", "c");
        app.Type("x");
        app.Press("alt+1");
        app.Type("x");
        app.Press("alt+2");
        app.Workbench.Commands["tab.closeOthers"].Run();
        app.Tick();
        Assert.Contains("保存していないファイルがあります: ", app.Screen);
        app.ClickOn("保存せずに閉じる");
        Assert.AreEqual("*[b]", Tabs(app));
        Assert.StartsWith("one", app.Read("a.txt"));
    }

    [TestMethod]
    public void Closing_an_empty_group_or_a_split()
    {
        using var app = Start("a", "b");
        app.Press("ctrl+2", "ctrl+w");
        Assert.AreEqual("*a [b]", Tabs(app));
        app.Press("ctrl+\\");
        app.Open("c.txt");
        app.Workbench.Commands["editor.closeSplit"].Run();
        app.Tick();
        Assert.AreEqual("*a b [c]", Tabs(app));
    }

    [TestMethod]
    public void Groups_get_the_same_width_or_one_gets_all()
    {
        using var app = Start("a");
        app.Press("ctrl+\\", "ctrl+\\");
        int[] Widths() => [.. app.Workbench.Editors.Groups.Select(group => group.IsVisible ? group.Bounds.Width : 0)];
        Assert.AreNotEqual(Widths()[0], Widths()[1], 5);
        app.Press("ctrl+k =");
        Assert.AreEqual(Widths()[0], Widths()[1], 1);
        Assert.AreEqual(Widths()[1], Widths()[2], 1);

        var all = app.Workbench.Editors.Bounds.Width;
        app.Press("ctrl+k ctrl+m");
        Assert.AreEqual(all, app.Workbench.Editors.Active.Bounds.Width);
        Assert.HasCount(2, app.Screen.Split("one a"));
        app.Press("ctrl+k ctrl+m");
        Assert.IsLessThan(all / 2, app.Workbench.Editors.Active.Bounds.Width);
        app.Press("ctrl+k x", "ctrl+k left");
        Assert.HasCount(4, app.Screen.Split("one a"));
        Assert.AreEqual(app.Workbench.Editors.Groups[1], app.Workbench.Editors.Active);
    }

    [TestMethod]
    [DataRow("""{ }""", true, false)]
    [DataRow("""{ "editor": { "previewTabs": false } }""", false, false)]
    [DataRow("""{ "editor": { "focusOnOpen": true } }""", true, true)]
    public void A_click_in_the_explorer_follows_the_settings(string settings, bool replaces, bool movesFocus)
    {
        using var app = new TestApp(("a.txt", "a"), ("b.txt", "b"), (".settings/settings.json", settings));
        app.ClickOn("a.txt");
        Assert.AreEqual(movesFocus, app.Workbench.Focused == app.Editor);
        app.ClickOn("b.txt");
        Assert.AreEqual(replaces ? "*[b]" : "*a [b]", Tabs(app));
    }

    [TestMethod]
    public void The_key_of_a_panel_leads_back_to_the_text()
    {
        using var app = Start("a");
        app.Press("ctrl+shift+e");
        Assert.IsTrue(app.Workbench.Sidebar.HasFocusWithin);
        app.Press("ctrl+shift+e");
        Assert.AreEqual(app.Editor, app.Workbench.Focused);
        Assert.IsInstanceOfType<ExplorerPanel>(app.Workbench.Sidebar.Current);
        app.Press("ctrl+shift+g");
        Assert.IsInstanceOfType<ChangesPanel>(app.Workbench.Sidebar.Current);
        app.Press("ctrl+shift+g", "ctrl+b", "ctrl+shift+g");
        Assert.IsTrue(app.Workbench.Sidebar.IsVisible && app.Workbench.Sidebar.HasFocusWithin);
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void The_key_of_the_terminal_hides_it_only_when_it_has_the_focus()
    {
        using var app = Start("a");
        app.Press("ctrl+`");
        Assert.IsInstanceOfType<TerminalPane>(app.Workbench.Focused);
        app.Press("ctrl+1");
        Assert.AreEqual(app.Editor, app.Workbench.Focused);
        app.Press("ctrl+`");
        Assert.IsTrue(app.Workbench.IsBottomPanelVisible);
        Assert.IsInstanceOfType<TerminalPane>(app.Workbench.Focused);
        app.Workbench.Commands["panel.problems"].Run();
        app.Press("ctrl+`");
        Assert.IsInstanceOfType<TerminalPane>(app.Workbench.Focused, "The other tabs of the panel are not the terminal.");
        app.Press("ctrl+`");
        Assert.IsFalse(app.Workbench.IsBottomPanelVisible);
        Assert.AreEqual(app.Editor, app.Workbench.Focused);
    }

    [TestMethod]
    [DataRow(-1, DisplayName = "left padding")]
    [DataRow(0, DisplayName = "cross")]
    [DataRow(1, DisplayName = "right padding")]
    public void Clicking_the_close_button_or_its_padding_closes_the_tab_on_the_first_click(int offset)
    {
        using var app = Start("a", "b");
        var (x, y) = app.Find("✕");
        app.ClickLikeATerminal(x + offset, y);
        Assert.AreEqual("*[a]", Tabs(app));
        Assert.AreEqual(app.Editor, app.Workbench.Focused);

        app.ClickOn("b.txt");
        Assert.IsTrue(app.Workbench.Sidebar.HasFocusWithin);
        (x, y) = app.Find("✕");
        app.ClickLikeATerminal(x + offset, y);
        Assert.AreEqual("*[a]", Tabs(app));
        Assert.IsTrue(app.Workbench.Sidebar.HasFocusWithin);
    }

    [TestMethod]
    public void Clicking_the_tab_title_selects_and_a_clipped_tab_does_not_close_where_the_cross_is_hidden()
    {
        using (var app = Start("a", "b"))
        {
            var (tx, ty) = app.Find("a.txt");
            app.ClickLikeATerminal(tx, ty);
            Assert.AreEqual("*[a] b", Tabs(app));
        }

        using var narrow = new TestApp(18, 16, ("12345.txt", "x"));
        narrow.Workbench.Commands["sidebar.toggle"].Run();
        narrow.Open("12345.txt");
        Assert.DoesNotContain("✕", narrow.Screen);
        var (nx, ny) = narrow.Find("12345.txt");
        narrow.ClickLikeATerminal(nx + "12345.txt".Length, ny);
        Assert.AreEqual("*[1]", Tabs(narrow));
    }

    [TestMethod]
    [DataRow(false, DisplayName = "without move")]
    [DataRow(true, DisplayName = "with move")]
    public void Clicking_close_after_a_lost_release_in_the_editor_closes_on_the_first_click(bool withMove)
    {
        using var app = Start("a", "b");
        var (ex, ey) = app.Find("one b");
        app.Type($"\e[<0;{ex + 1};{ey + 1}M");
        var (cx, cy) = app.Find("✕");
        if (withMove) app.Point(cx, cy);
        app.ClickLikeATerminal(cx, cy);
        Assert.AreEqual("*[a]", Tabs(app));
        Assert.AreEqual(app.Editor, app.Workbench.Focused);

        app.Open("b.txt");
        (ex, ey) = app.Find("one b");
        app.Type($"\e[<0;{ex + 1};{ey + 1}M");
        app.Press("ctrl+shift+e");
        var explorer = app.Workbench.Sidebar.Current!.FocusTarget;
        Assert.AreEqual(explorer, app.Workbench.Focused);
        (cx, cy) = app.Find("✕");
        if (withMove) app.Point(cx, cy);
        app.ClickLikeATerminal(cx, cy);
        Assert.AreEqual("*[a]", Tabs(app));
        Assert.AreEqual(explorer, app.Workbench.Focused);

        app.Workbench.Editors.FocusActive();
        app.Tick();
        (ex, ey) = app.Find("one a");
        app.Type($"\e[<0;{ex + 1};{ey + 1}M");
        (cx, cy) = app.Find("✕");
        if (withMove) app.Point(cx, cy);
        app.ClickLikeATerminal(cx, cy);
        Assert.AreEqual("*", Tabs(app));
        Assert.AreEqual(app.Workbench.Editors.Active.FocusTarget, app.Workbench.Focused);
    }

    [TestMethod]
    [DataRow(false, DisplayName = "without move")]
    [DataRow(true, DisplayName = "with move")]
    public void Clicking_close_after_a_lost_release_in_the_explorer_closes_on_the_first_click_and_keeps_focus(bool withMove)
    {
        using var app = Start("a", "b");
        var explorer = app.Workbench.Sidebar.Current!.FocusTarget;
        var (ex, ey) = (explorer.Bounds.X + 2, explorer.Bounds.Bottom - 1);
        app.Type($"\e[<0;{ex + 1};{ey + 1}M");
        Assert.AreEqual(explorer, app.Workbench.Focused);
        var (cx, cy) = app.Find("✕");
        if (withMove) app.Point(cx, cy);
        app.ClickLikeATerminal(cx, cy);
        Assert.AreEqual("*[a]", Tabs(app));
        Assert.AreEqual(explorer, app.Workbench.Focused);
    }
}
