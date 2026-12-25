namespace Tue.Tests.App;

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
        Assert.IsInstanceOfType<Tue.Explorer.ExplorerPanel>(app.Workbench.Sidebar.Current);
        app.WaitFor(() => isDone, "the result");
        Assert.AreEqual("", app.Text);
    }

    [TestMethod]
    [DataRow("the mouse moves")]
    [DataRow("the window changes its size")]
    [DataRow("two seconds pass")]
    public void The_second_stroke_of_a_shortcut_counts_after(string what)
    {
        using var app = new TestApp(("a.txt", "one\ntwo"));
        app.Open("a.txt");
        app.Press("ctrl+k");
        Assert.Contains("次のキー", app.Screen);
        if (what.Contains("mouse")) app.Type("\e[<35;40;5M");
        else if (what.Contains("size")) app.Resize(90, 28);
        else Thread.Sleep(2000);
        app.Tick();
        app.Press("k");
        Assert.AreEqual("two", app.Text);
        Assert.DoesNotContain("次のキー", app.Screen);
        app.Press("k");
        Assert.AreEqual("ktwo", app.Text);
    }

    [TestMethod]
    [DataRow("q", "one")]
    [DataRow("あ", "あone")]
    [DataRow("\e[C", "one")]
    [DataRow("\e", "one")]
    public void Another_key_ends_a_shortcut_and_only_text_is_typed(string key, string expected)
    {
        using var app = new TestApp(("a.txt", "one"));
        app.Open("a.txt");
        app.Press("ctrl+k");
        app.Type(key);
        app.WaitFor(() => !app.Screen.Contains("次のキー"), "the end of the shortcut");
        Assert.AreEqual(expected, app.Text);
        app.Press("k");
        Assert.HasCount(expected.Length + 1, app.Text);
    }

    [TestMethod]
    [DataRow("k", "two")]
    [DataRow("kx", "xtwo")]
    [DataRow("jx", "onex two")]
    [DataRow("0日本", "日本one\ntwo")]
    public void Keys_that_arrive_with_the_second_stroke_become_text_without_it(string keys, string expected)
    {
        using var app = new TestApp(("a.txt", "one\ntwo"));
        app.Open("a.txt");
        app.Press("ctrl+k");
        app.Type(keys);
        Assert.AreEqual(expected, app.Text);
    }

    [TestMethod]
    public void Keys_that_arrive_with_a_shortcut_go_where_it_moved_the_focus()
    {
        using var app = new TestApp(("a.txt", "one"));
        app.Open("a.txt");
        app.Press("ctrl+k");
        app.Type("fabc");
        Assert.AreEqual("one", app.Text);
        Assert.Contains("abc", app.Screen);
        Assert.DoesNotContain("fabc", app.Screen);
    }

    [TestMethod]
    public void A_shortcut_whose_text_never_came_does_not_spoil_the_next_one()
    {
        using var app = new TestApp(("a.txt", "one"));
        app.Open("a.txt");
        Tue.Editing.TextGate.DropTextOf('d');
        app.Press("d", "ctrl+k", "j");
        Tue.Editing.TextGate.DropTextOf('d');
        app.Press("ctrl+k", "f");
        app.Type("abc");
        Assert.AreEqual("done", app.Text);
        Assert.Contains("abc", app.Screen);
        Assert.DoesNotContain("fabc", app.Screen);
    }

    [TestMethod]
    [DataRow("\e[200~P\e[201~", "Pkone\ntwo")]
    [DataRow("\e[<0;60;6M\e[<0;60;6m", "one\ntwok")]
    public void A_paste_or_a_click_ends_a_shortcut(string input, string expected)
    {
        using var app = new TestApp(("a.txt", "one\ntwo"));
        app.Open("a.txt");
        app.Press("ctrl+k");
        app.Type(input);
        app.Type("k");
        Assert.AreEqual(expected, app.Text);
    }

    [TestMethod]
    [DataRow("the same name")]
    [DataRow("another encoding")]
    public void Every_way_to_save_asks_before_it_overwrites_a_change_on_disk(string way)
    {
        using var app = new TestApp(("a.txt", "one\n"));
        app.Open("a.txt");
        app.Type("X");
        app.Write("a.txt", "somebody else's work\n");
        if (way == "the same name") app.Press("ctrl+k", "shift+s", "enter");
        else
        {
            app.Workbench.Commands["file.encoding"].Run();
            app.Tick();
            app.Press("enter", "enter");
        }
        Assert.AreEqual("somebody else's work\n", app.Read("a.txt"));
        Assert.Contains("上書きしますか", app.Screen);
        app.Type("o");
        Assert.EndsWith("Xone\n", app.Read("a.txt"));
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
        if (OperatingSystem.IsMacOS())
        {
            // The Finder and git spell が in two ways.
            using var app = new TestApp(("か\u3099ぞう/め\u3099ReadMe.txt", "本文"));
            foreach (var path in (string[])["がぞう/め\u3099ReadMe.txt", "か\u3099ぞう/め\u3099ReadMe.txt", "がぞう/め\u3099readme.TXT"]) app.Open(path);
            Assert.HasCount(1, app.Workbench.Editors.Active.Tabs);
            Assert.AreEqual(app.PathOf("か\u3099ぞう/め\u3099ReadMe.txt"), app.Editor.Document.Path);
        }
        else if (OperatingSystem.IsWindows())
        {
            using var app = new TestApp(("sub/ReadMe.txt", "本文"));
            app.Open("sub/ReadMe.txt");
            app.Type("!");
            var stored = app.Editor.Document.Path!;
            var lowerDrive = char.ToLowerInvariant(stored[0]) + stored[1..];
            var upperDrive = char.ToUpperInvariant(stored[0]) + stored[1..];
            foreach (var path in (string[])[app.PathOf("sub/ReadMe.txt").Replace('\\', '/'), app.PathOf("SUB/readme.TXT"), lowerDrive, upperDrive])
            {
                app.Workbench.OpenFile(path);
                app.Tick();
            }
            Assert.HasCount(1, app.Workbench.Editors.Active.Tabs);
            Assert.AreEqual("!本文", app.Text);
            Assert.IsTrue(char.IsAsciiLetterUpper(app.Editor.Document.Path![0]));
            Assert.EndsWith(@"\sub\ReadMe.txt", app.Editor.Document.Path!, StringComparison.Ordinal);
        }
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
        app.Workbench.Commands["settings.openJson"].Run();
        app.Tick();
        app.Press("ctrl+a");
        app.Driver.SendPaste("""{ "editor": { "lineNumbers": false, "tabSize": 2 } } // メモ""");
        app.Tick();
        app.Press("ctrl+s", "ctrl+w");
        Assert.IsFalse(app.Workbench.Settings.Editor.LineNumbers);
        Assert.AreEqual(app.Workbench.Editors.Bounds.X + 1, app.Find("本文").X);
    }

    [TestMethod]
    public void Broken_settings_keep_the_old_ones_and_say_why()
    {
        using var app = new TestApp();
        app.Workbench.Commands["settings.openJson"].Run();
        app.Tick();
        app.Type("x");
        app.Press("ctrl+s");
        StringAssert.Contains(app.Screen, "settings.json を読めません");
        Assert.IsTrue(app.Workbench.Settings.Editor.LineNumbers);
    }

    [TestMethod]
    [DataRow("n", "one")]
    [DataRow("N", "one")]
    [DataRow("c", "one")]
    [DataRow("s", "xone\n")]
    [DataRow("\r", "xone\n")]
    [DataRow("\e[D\r", "one")]
    public void A_letter_or_Enter_answers_a_question_and_is_not_typed(string keys, string saved)
    {
        using var app = new TestApp(("a.txt", "one"), ("b.txt", "two"));
        app.Open("b.txt");
        app.Open("a.txt");
        app.Type("x");
        app.Press("ctrl+w");
        // The order is the one of ttt, with the answer that loses nothing as the default.
        Assert.MatchesRegex(@"保存しない\(N\) +キャンセル\(C\) +保存\(S\)", app.Screen);
        app.Type("z");
        app.Type(keys);
        Assert.DoesNotContain("保存しますか", app.Screen);
        Assert.AreEqual(saved, app.Read("a.txt"));
        var isCancelled = keys is "c" or "\e[D\r";
        Assert.AreEqual(isCancelled ? "xone" : "two", app.Text);
        app.Type("y");
        Assert.AreEqual(isCancelled ? "xyone" : "ytwo", app.Text);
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
        app.Press("enter");
        Assert.AreEqual("someone else", app.Read("a.txt"));
        app.Press("ctrl+s", "right", "enter");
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
        Assert.AreEqual(new Tue.Text.Position(79, 1), app.Editor.Caret);
        app.Press("alt+e");
        app.ClickOn(" 行 ");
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
        app.ClickOn("a.txt");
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

    [TestMethod]
    public void Saving_asks_even_after_the_change_on_disk_was_reported()
    {
        using var app = new TestApp(("a.txt", "one"));
        app.Open("a.txt");
        app.Type("mine ");
        app.Write("a.txt", "someone else");
        app.Workbench.NotifyFilesChanged();
        app.Press("ctrl+s");
        StringAssert.Contains(app.Screen, "上書きしますか");
        Assert.AreEqual("someone else", app.Read("a.txt"));
    }

    [TestMethod]
    public void A_file_opened_through_a_link_is_followed_and_protected_like_any_other()
    {
        if (OperatingSystem.IsWindows()) return;
        using var app = new TestApp(100, 30, root => File.CreateSymbolicLink(Path.Combine(root, "link.txt"), "real.txt"), ("real.txt", "one"));
        app.Open("link.txt");
        app.Write("real.txt", "changed");
        app.Workbench.NotifyFilesChanged();
        Assert.AreEqual("changed", app.Text);
        app.Type("mine ");
        app.Write("real.txt", "someone else");
        app.Press("ctrl+s");
        StringAssert.Contains(app.Screen, "上書きしますか");
        Assert.AreEqual("someone else", app.Read("real.txt"));
    }

    [TestMethod]
    public void A_write_protected_file_stays_as_it_is()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root") return;
        using var app = new TestApp(("a.txt", "one"));
        File.SetUnixFileMode(app.PathOf("a.txt"), UnixFileMode.UserRead);
        app.Open("a.txt");
        app.Type("mine ");
        app.Press("ctrl+s");
        StringAssert.Contains(app.Screen, "a.txt は書き込み禁止です");
        Assert.AreEqual("one", app.Read("a.txt"));
        Assert.IsTrue(app.Workbench.ActiveTab!.IsDirty);
    }

    [TestMethod]
    public void Unsaved_files_of_the_same_name_are_all_recovered()
    {
        using var app = new TestApp(("a/index.js", ""), ("b/index.js", ""));
        app.Open("a/index.js");
        app.Type("first");
        app.Open("b/index.js");
        app.Type("second");
        var files = app.Workbench.SaveRecovery().ToArray();
        CollectionAssert.AreEquivalent(new[] { "first", "second" }, files.Select(f => File.ReadAllText(f).Trim()).ToArray());
        foreach (var file in files) File.Delete(file);
    }

    [TestMethod]
    [DataRow("""{ "editor": null }""")]
    [DataRow("""{ "git": null }""")]
    [DataRow("""{ "terminal": { "args": null } }""")]
    public void Settings_that_are_null_are_reported(string settings)
    {
        using var app = new TestApp((".settings/settings.json", settings), ("a.txt", "日本語"));
        app.Open("a.txt");
        app.Press("ctrl+k e");
        app.Tick();
        StringAssert.Contains(app.Screen, "settings.json");
        StringAssert.Contains(app.Screen, "日本語");
    }

    [TestMethod]
    public void A_file_opens_once_whether_or_not_the_folder_was_opened_through_a_link()
    {
        if (OperatingSystem.IsWindows()) return;
        using var app = new TestApp(100, 30, root => Directory.CreateSymbolicLink(Path.Combine(root, "link"), "real"), ("real/a.txt", "one"));
        app.Workbench.OpenFolder(app.PathOf("link"));
        app.Open("link/a.txt");
        app.Type("mine ");
        app.Open("real/a.txt");
        Assert.HasCount(1, app.Workbench.Editors.Tabs.ToArray());
        Assert.AreEqual("mine one", app.Text);
    }

    [TestMethod]
    public void Opening_another_folder_names_the_terminal_tab_after_it()
    {
        using var app = new TestApp(("日本語 sub/a.txt", ""));
        app.Workbench.OpenFolder(app.PathOf("日本語 sub"));
        Assert.AreEqual("tue:日本語 sub", app.Driver.App.Terminal.Title);
        var drive = Path.GetPathRoot(app.Root)!;
        app.Workbench.OpenFolder(drive);
        Assert.AreEqual($"tue:{drive}", app.Driver.App.Terminal.Title);
    }

    [TestMethod]
    [DataRow("Work", "work")]
    [DataRow("か\u3099めん", "がめん")]
    public void Renaming_moves_the_open_file_however_the_folder_was_spelled(string stored, string typed)
    {
        using var app = new TestApp(($"{stored}/a.txt", "one"));
        if (!Directory.Exists(app.PathOf(typed))) return;
        app.Workbench.OpenFolder(app.PathOf(typed));
        app.Tick();
        app.Press("ctrl+k e", "down", "enter");
        app.Type("mine ");
        app.Press("ctrl+k e", "m");
        app.ClickOn("名前の変更");
        app.Press("ctrl+a");
        app.Type("b.txt");
        app.Press("enter");
        app.Workbench.Editors.FocusActive();
        app.Press("ctrl+s");
        Assert.AreEqual("mine one", app.Read($"{stored}/b.txt").TrimEnd());
        Assert.IsFalse(File.Exists(app.PathOf($"{stored}/a.txt")));
    }

    [TestMethod]
    public void Quick_clicks_close_one_tab_each()
    {
        using var app = new TestApp(("a.txt", "a"), ("b.txt", "b"), ("c.txt", "c"));
        foreach (var file in (string[])["a.txt", "b.txt", "c.txt"])
        {
            app.Open(file);
            app.Workbench.ActiveTab!.IsPreview = false;
        }
        app.ClickOn("a.txt");
        var (x, y) = app.Find("a.txt ✕");
        for (var left = 2; left >= 0; left--)
        {
            app.ClickLikeATerminal(x + 6, y);
            Assert.HasCount(left, app.Workbench.Editors.Tabs.ToArray());
        }
    }

    [TestMethod]
    public void Keys_step_through_the_tabs()
    {
        using var app = new TestApp(("a.txt", "a"), ("b.txt", "b"));
        app.Open("a.txt");
        app.Workbench.ActiveTab!.IsPreview = false;
        app.Open("b.txt");
        app.Press("ctrl+pageup");
        Assert.AreEqual("a", app.Text);
        app.Press("ctrl+pagedown");
        Assert.AreEqual("b", app.Text);
    }

    [TestMethod]
    public void New_settings_are_empty_with_consistent_line_endings()
    {
        using var app = new TestApp();
        app.Workbench.Commands["settings.openJson"].Run();
        app.Tick();
        Assert.AreEqual("{}", app.Text.TrimEnd());
        Assert.AreEqual(OperatingSystem.IsWindows() ? "CRLF" : "LF", app.Editor.Document.Format.NewLineName);
        Assert.DoesNotContain("改行混在", app.Screen);
    }

    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows)]
    public void SaveAs_with_different_casing_and_saving_settings_with_different_drive_casing_work()
    {
        using var app = new TestApp(("ReadMe.txt", "one\n"));
        app.Open("ReadMe.txt");
        app.Type("X");
        app.Press("ctrl+k shift+s", "ctrl+a");
        app.Type("readme.TXT");
        app.Press("enter");
        Assert.DoesNotContain("上書きしますか", app.Screen);
        Assert.AreEqual("Xone\n", app.Read("ReadMe.txt"));
        Assert.EndsWith(@"\ReadMe.txt", app.Editor.Document.Path!, StringComparison.Ordinal);

        app.Write(".settings/settings.json", """{ "editor": { "lineNumbers": true } }""");
        var settings = app.PathOf(@".SETTINGS\SETTINGS.JSON");
        var lowerDrive = char.ToLowerInvariant(settings[0]) + settings[1..];
        app.Workbench.OpenFile(lowerDrive);
        app.Tick();
        app.Press("ctrl+a");
        app.Driver.SendPaste("""{ "editor": { "lineNumbers": false } }""");
        app.Tick();
        app.Press("ctrl+s");
        Assert.IsFalse(app.Workbench.Settings.Editor.LineNumbers);
    }
}
