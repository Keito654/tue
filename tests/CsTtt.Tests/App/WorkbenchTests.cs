namespace CsTtt.Tests.App;

[TestClass]
public class WorkbenchTests
{
    [TestMethod]
    public void A_result_that_arrives_between_two_strokes_waits_for_the_second()
    {
        using var app = new TestApp(("a.txt", ""));
        app.Open("a.txt");
        app.Press("ctrl+k f", "ctrl+k");
        var isDone = false;
        app.Workbench.Start(() => Task.FromResult(true), _ => { app.Workbench.Focus(app.Editor); isDone = true; });
        for (var i = 0; i < 30; i++) { Thread.Sleep(5); app.Tick(); }
        app.Press("e");
        Assert.IsInstanceOfType<CsTtt.Explorer.ExplorerPanel>(app.Workbench.Sidebar.Current);
        app.WaitFor(() => isDone, "the result");
        Assert.AreEqual("", app.Text);
    }

    [TestMethod]
    public void Preview_tabs_replace_each_other_until_edited()
    {
        using var app = new TestApp(("a.txt", "a"), ("b.txt", "b"), ("c.txt", "c"));
        var group = app.Workbench.Editors.Active;
        app.Workbench.OpenFile(app.PathOf("a.txt"), preview: true);
        app.Workbench.OpenFile(app.PathOf("b.txt"), preview: true);
        Assert.HasCount(1, group.Tabs);
        app.Tick();
        app.Type("日");
        app.Workbench.OpenFile(app.PathOf("c.txt"), preview: true);
        CollectionAssert.AreEqual(new[] { "b.txt", "c.txt" }, group.Tabs.Select(t => t.Title).ToArray());
    }

    [TestMethod]
    public void A_file_opens_once_however_its_name_is_spelled()
    {
        if (OperatingSystem.IsLinux()) return;
        // The Finder and git spell が in two ways.
        using var app = new TestApp(("か\u3099ぞう/め\u3099ReadMe.txt", "本文"));
        foreach (var path in (string[])["がぞう/め\u3099ReadMe.txt", "か\u3099ぞう/め\u3099ReadMe.txt", "がぞう/め\u3099readme.TXT"]) app.Open(path);
        Assert.HasCount(1, app.Workbench.Editors.Active.Tabs);
        Assert.AreEqual(app.PathOf("か\u3099ぞう/め\u3099ReadMe.txt"), app.Editor.Document.Path);
    }

    [TestMethod]
    public void Panes_split_both_ways_and_focus_moves_between_them()
    {
        using var app = new TestApp(("a.txt", "a"));
        app.Open("a.txt");
        app.Workbench.SplitActive(sideBySide: true);
        app.Workbench.SplitActive(sideBySide: false);
        app.Tick();
        var groups = app.Workbench.Editors.Groups;
        Assert.HasCount(3, groups);
        Assert.AreEqual(3, app.Screen.Split("a.txt ✕").Length - 1, app.Screen);
        Assert.AreEqual(groups[2], app.Workbench.Editors.Active);
        app.Press("ctrl+k up");
        Assert.AreEqual(groups[1], app.Workbench.Editors.Active);
        app.Press("ctrl+k left");
        Assert.AreEqual(groups[0], app.Workbench.Editors.Active);
        app.Press("f6");
        Assert.AreEqual(groups[1], app.Workbench.Editors.Active);
    }

    [TestMethod]
    public void Settings_apply_as_soon_as_they_are_saved()
    {
        using var app = new TestApp(("a.txt", "本文"));
        app.Open("a.txt");
        app.Press("ctrl+k ,");
        app.Press("ctrl+a");
        app.Driver.SendPaste("""{ "editor": { "lineNumbers": false, "tabSize": 2 } } // メモ""");
        app.Tick();
        app.Press("ctrl+s", "ctrl+w");
        Assert.IsFalse(app.Workbench.Settings.Editor.LineNumbers);
        Assert.AreEqual(app.Workbench.Editors.Bounds.X + 2, app.Find("本文").X);
    }

    [TestMethod]
    public void Broken_settings_keep_the_old_ones_and_say_why()
    {
        using var app = new TestApp();
        app.Press("ctrl+k ,");
        app.Type("x");
        app.Press("ctrl+s");
        StringAssert.Contains(app.Screen, "settings.json を読めません");
        Assert.IsTrue(app.Workbench.Settings.Editor.LineNumbers);
    }

    [TestMethod]
    public void Saving_over_a_file_changed_on_disk_asks_first()
    {
        using var app = new TestApp(("a.txt", "one"));
        app.Open("a.txt");
        app.Type("日");
        app.Write("a.txt", "someone else");
        app.Press("ctrl+s");
        StringAssert.Contains(app.Screen, "上書きしますか");
        app.Press("escape");
        Assert.AreEqual("someone else", app.Read("a.txt"));
        app.Press("ctrl+s", "enter");
        Assert.AreEqual("日one\n", app.Read("a.txt"));
    }

    [TestMethod]
    public void Go_to_line_and_menus_work_from_the_keyboard()
    {
        using var app = new TestApp(("a.txt", string.Join('\n', Enumerable.Range(1, 100))));
        app.Open("a.txt");
        app.Press("ctrl+g");
        app.Type("80:2");
        app.Press("enter");
        Assert.AreEqual(new CsTtt.Text.Position(79, 1), app.Editor.Caret);
        app.Press("alt+e");
        StringAssert.Contains(app.Screen, "行を結合");
        app.ClickOn("行を削除");
        Assert.AreEqual("81", app.Editor.Document.Buffer[79]);
    }

    [TestMethod]
    public void Focus_goes_where_a_menu_action_put_it()
    {
        using var app = new TestApp(("a.txt", "本文"));
        app.Open("a.txt");
        app.Press("alt+f");
        app.ClickOn("名前を付けて保存");
        app.Press("escape");
        app.Type("日");
        Assert.AreEqual("日本文", app.Text);
        var (x, y) = app.Find("a.txt ✕");
        app.Driver.Click(x, y, XenoAtom.Terminal.TerminalMouseButton.Right);
        app.Tick();
        app.ClickOn("右に分割");
        Assert.IsTrue(app.Workbench.Editors.Groups[1].HasFocusWithin);
    }

    [TestMethod]
    [DataRow(80, 24)]
    [DataRow(30, 8)]
    [DataRow(5, 3)]
    public void Small_screens_do_not_break(int columns, int rows)
    {
        using var app = new TestApp(columns, rows, ("日本語.txt", "全角の長い行がはみ出すときの表示を確かめる\nﾊﾞﾅﾅ"));
        app.Open("日本語.txt");
        app.Press("end");
        app.Type("あ");
        app.Press("ctrl+f");
        app.Workbench.SplitActive(sideBySide: true);
        app.Tick();
        StringAssert.EndsWith(app.Editor.Document.Buffer[0], "あ");
    }
}
