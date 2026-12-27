using System.Diagnostics;
using Tue.App;
using Tue.Files;
using Tue.Tests.SourceControl;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Tests.Explorer;

[TestClass]
public class ExplorerTests
{
    static readonly (string, string)[] Files = [("b.txt", "b"), ("a.txt", "a"), ("src/main.cs", "class 猫;"), ("src/deep/x.cs", "x")];

    static TestApp Start(params (string, string)[] files)
    {
        var app = new TestApp(files);
        app.Press("ctrl+k e");
        return app;
    }

    static void Settings(TestApp app, string json)
    {
        app.Write(".settings/settings.json", json);
        app.Workbench.OpenSettings();
        app.Press("ctrl+s", "ctrl+w", "ctrl+k e");
    }

    static void ShowMenu(TestApp app, string name)
    {
        var (x, y) = app.Find(name);
        app.Driver.Click(x, y, TerminalMouseButton.Right);
        app.Tick();
    }

    static void Cut(TestApp app, string name)
    {
        ShowMenu(app, name);
        app.ClickOn("切り取り");
    }

    static bool Shows(TestApp app, string name) => Panel(app).Contains(name);

    static string[] Panel(TestApp app)
        => [.. app.RowsOf(app.Workbench.Sidebar.Current!.View).Select(l => l.Trim(' ', '›', '⌄')).TakeWhile(l => l.Length > 0)];

    [TestMethod]
    public void Lists_folders_first_and_opens_them_by_key()
    {
        using var app = Start(Files);
        CollectionAssert.AreEqual(new[] { Path.GetFileName(app.Root), "src", "a.txt", "b.txt" }, Panel(app));
        app.Press("down", "right");
        CollectionAssert.AreEqual(new[] { Path.GetFileName(app.Root), "src", "deep", "main.cs", "a.txt", "b.txt" }, Panel(app));
        app.Press("right", "down", "enter");
        Assert.AreEqual("class 猫;", app.Text);
        Assert.IsFalse(app.Workbench.ActiveTab!.IsPreview);
        app.Press("ctrl+k e", "left", "left");
        Assert.IsFalse(Shows(app, "main.cs"));
    }

    [TestMethod]
    public void A_click_previews_and_a_double_click_keeps_the_tab()
    {
        using var app = Start(Files);
        app.ClickOn("a.txt");
        app.ClickOn("src");
        app.ClickOn("main.cs");
        Assert.HasCount(1, app.Workbench.Editors.Active.Tabs);
        Assert.IsTrue(app.Workbench.ActiveTab!.IsPreview);
        Assert.AreEqual("main.cs", app.Workbench.ActiveTab.Title);
        var (x, y) = app.Find("b.txt");
        app.Driver.DoubleClick(x, y);
        app.Tick();
        Assert.IsFalse(app.Workbench.ActiveTab.IsPreview);
        app.Type("!");
        Assert.AreEqual("!b", app.Text);
    }

    [TestMethod]
    [DataRow("か\u3099めん.md", "がめん")]
    [DataRow("ハ\u309Aン.md", "パン")]
    [DataRow("README.md", "readme")]
    public void The_filter_finds_names_however_they_are_stored(string stored, string typed)
    {
        using var app = Start([.. Files, ($"src/{stored}", "found")]);
        app.Press("down", "right");
        app.Type("/");
        app.Type(typed);
        Assert.IsTrue(Shows(app, "src"));
        Assert.IsFalse(Shows(app, "a.txt") || Shows(app, "main.cs"));
        app.Press("enter");
        Assert.AreEqual("found", app.Text);
        app.Press("ctrl+k e", "escape");
        Assert.IsTrue(Shows(app, "a.txt"));
    }

    [TestMethod]
    public void The_filter_steps_from_match_to_match()
    {
        using var app = Start(Files);
        app.Press("down", "right", "down", "right");
        app.Type("/");
        app.Type(".cs");
        app.Press("down", "enter");
        Assert.AreEqual("main.cs", app.Workbench.ActiveTab!.Title);
        app.Press("ctrl+k e", "up", "enter");
        Assert.AreEqual("x.cs", app.Workbench.ActiveTab.Title);
    }

    [TestMethod]
    public void Follows_files_that_other_programs_add_and_remove()
    {
        using var app = Start(Files);
        app.Press("down", "right", "down", "down");
        app.Write("src/added.cs", "added");
        File.Delete(app.PathOf("b.txt"));
        app.WaitFor(() => Shows(app, "added.cs") && !Shows(app, "b.txt"), "the change on disk");
        app.Press("enter");
        Assert.AreEqual("main.cs", app.Workbench.ActiveTab!.Title);
    }

    [TestMethod]
    public void New_files_and_folders_are_created_where_the_selection_is()
    {
        using var app = Start(Files);
        app.Press("down", "m");
        app.ClickOn("新しいフォルダ");
        app.Type("資料");
        app.Press("enter", "m");
        app.ClickOn("新しいファイル…");
        app.Type("メモ.md");
        app.Press("enter");
        Assert.AreEqual("メモ.md", app.Workbench.ActiveTab!.Title);
        app.Type("本文");
        app.Press("ctrl+s");
        Assert.AreEqual("本文\n", app.Read("src/資料/メモ.md"));
    }

    [TestMethod]
    public void Renaming_a_folder_keeps_it_open_and_moves_open_files()
    {
        using var app = Start(Files);
        app.Press("down", "right", "down", "down", "enter");
        app.Type("変更 ");
        app.Press("ctrl+k e", "left", "m");
        app.ClickOn("名前の変更");
        app.Type("ソース");
        app.Press("enter");
        CollectionAssert.AreEqual(new[] { Path.GetFileName(app.Root), "ソース", "deep", "main.cs", "a.txt", "b.txt" }, Panel(app));
        app.Press("ctrl+s");
        Assert.AreEqual("変更 class 猫;\n", app.Read("ソース/main.cs"));
        Assert.IsFalse(Directory.Exists(app.PathOf("src")));
    }

    [TestMethod]
    public void Renaming_does_not_replace_another_file()
    {
        using var app = Start(Files);
        app.Press("down", "down", "m");
        app.ClickOn("名前の変更");
        app.Type("b.txt");
        app.Press("enter");
        StringAssert.Contains(app.Screen, "既にあります");
        Assert.AreEqual("a", app.Read("a.txt"));
        Assert.AreEqual("b", app.Read("b.txt"));
    }

    [TestMethod]
    public void Moving_a_folder_takes_along_an_open_file_with_unsaved_text()
    {
        using var app = Start([.. Files, ("資料/x.txt", "")]);
        app.Press("down", "right", "down", "down", "enter");
        app.Type("変更 ");
        Cut(app, "src");
        ShowMenu(app, "資料");
        app.ClickOn("貼り付け");
        app.Press("ctrl+s");
        Assert.AreEqual("変更 class 猫;\n", app.Read("資料/src/main.cs"));
        Assert.IsFalse(Directory.Exists(app.PathOf("src")));
        Assert.IsTrue(Shows(app, "src"));
        ShowMenu(app, "資料");
        Assert.AreNotEqual(StyleOf(app, "新しいフォルダ…"), StyleOf(app, "貼り付け"));
    }

    [TestMethod]
    public void Moving_does_not_replace_another_file()
    {
        using var app = Start([.. Files, ("資料/a.txt", "other")]);
        Cut(app, "a.txt");
        ShowMenu(app, "資料");
        app.ClickOn("貼り付け");
        StringAssert.Contains(app.Screen, "既にあります");
        Assert.AreEqual("a", app.Read("a.txt"));
        Assert.AreEqual("other", app.Read("資料/a.txt"));
    }

    [TestMethod]
    public void Moving_is_offered_only_where_it_is_possible()
    {
        using var app = Start([.. Files, ("資料/x.txt", "")]);
        app.Press("down", "right");
        Cut(app, "src");
        foreach (var (name, isOffered) in new[] { ("src", false), ("deep", false), (Path.GetFileName(app.Root), false), ("資料", true) })
        {
            ShowMenu(app, name);
            Assert.AreEqual(isOffered, StyleOf(app, "新しいフォルダ…") == StyleOf(app, "貼り付け"), name);
            app.Press("escape");
        }
    }

    [TestMethod]
    public void Copied_files_get_free_names_and_replace_nothing()
    {
        using var app = Start([("a.txt", "new"), ("資料/a.txt", "old"), ("資料/深い/x.txt", "x")]);
        app.Press("end", "ctrl+c", "home", "down", "ctrl+v");
        app.WaitFor(() => app.Screen.Contains("a copy.txt を作成しました"), "the copy");
        app.WaitFor(() => Shows(app, "a copy.txt"), "its row");
        app.Press("ctrl+v");
        app.WaitFor(() => app.Screen.Contains("a copy 2.txt を作成しました"), "another copy");
        CollectionAssert.AreEqual(new[] { "new", "old", "new", "new" }, new[] { "a.txt", "資料/a.txt", "資料/a copy.txt", "資料/a copy 2.txt" }.Select(app.Read).ToArray());
    }

    [TestMethod]
    public void Pasting_twice_at_once_makes_two_copies()
    {
        using var app = Start([("a.txt", "a"), ("to/x.txt", "")]);
        app.Press("end", "ctrl+c", "up");
        app.Type("\x16\x16");
        app.WaitFor(() => Shows(app, "a copy.txt") && File.Exists(app.PathOf("to/a.txt")) && File.Exists(app.PathOf("to/a copy.txt")) && app.Read("to/a.txt") == "a" && app.Read("to/a copy.txt") == "a" && app.Screen.Contains("を作成しました"), "both copies");
        Assert.AreEqual("aa", app.Read("to/a.txt") + app.Read("to/a copy.txt"));
    }

    [TestMethod]
    public void Copies_made_at_the_same_time_never_share_a_name()
    {
        using var app = new TestApp([("a.txt", "a"), ("empty/.keep", ""), ("src/deep/x.txt", "x"), ("to/x.txt", "")]);
        File.Delete(app.PathOf("empty/.keep"));
        foreach (var (name, content) in ((string, string)[])[("a.txt", "a"), ("empty", ""), ("src", "x")])
        {
            var copies = new string[40];
            Parallel.For(0, copies.Length, new() { MaxDegreeOfParallelism = 8 }, i => copies[i] = FileOperations.CopyInto(app.PathOf(name), app.PathOf("to")));
            Assert.HasCount(copies.Length, copies.Distinct().ToArray(), name);
            foreach (var copy in copies) Assert.AreEqual(content, string.Concat((Directory.Exists(copy) ? Directory.GetFiles(copy, "*", SearchOption.AllDirectories) : [copy]).Select(File.ReadAllText)));
        }
        Assert.HasCount(1 + 3 * 40, Directory.GetFileSystemEntries(app.PathOf("to")), "Nothing else is left there.");
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void A_copy_is_made_while_another_program_looks_at_the_new_file()
    {
        using var app = new TestApp([("a.txt", "a")]);
        for (var i = 0; i < 20; i++)
        {
            var folder = Directory.CreateDirectory(app.PathOf($"to/{i}")).FullName;
            var target = Path.Combine(folder, "a.txt");
            using var start = new Barrier(2);
            // Virus scanners do this with every new file.
            var other = Task.Run(() =>
            {
                start.SignalAndWait();
                while (true)
                    try { using var file = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); Thread.Sleep(30); return; }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            });
            start.SignalAndWait();
            Assert.AreEqual(target, FileOperations.CopyInto(app.PathOf("a.txt"), folder));
            other.Wait();
            Assert.AreEqual("a", File.ReadAllText(target));
            Assert.HasCount(1, Directory.GetFileSystemEntries(folder));
        }
    }

    [TestMethod]
    public void A_copy_leaves_a_file_alone_that_another_program_makes_at_the_same_time()
    {
        using var app = new TestApp([("a.txt", "a"), ("to/x.txt", "")]);
        for (var i = 0; i < 200; i++)
        {
            var folder = Directory.CreateDirectory(app.PathOf($"to/{i}")).FullName;
            var theirs = Path.Combine(folder, "a.txt");
            using var start = new Barrier(2);
            var other = Task.Run(() =>
            {
                start.SignalAndWait();
                try { using var file = new StreamWriter(new FileStream(theirs, FileMode.CreateNew)); file.Write("theirs"); return true; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
            });
            start.SignalAndWait();
            var copy = FileOperations.CopyInto(app.PathOf("a.txt"), folder);
            Assert.AreEqual(other.Result ? ("theirs", "a copy.txt") : ("a", "a.txt"), (File.ReadAllText(theirs), Path.GetFileName(copy)));
            Assert.AreEqual("a", File.ReadAllText(copy));
        }
    }

    [TestMethod]
    public void A_copy_that_fails_takes_back_only_what_it_made()
    {
        using var app = new TestApp([("to/x.txt", ""), .. Enumerable.Range(0, 1000).Select(i => ($"big/{i}.txt", "a"))]);
        var last = Directory.GetFileSystemEntries(app.PathOf("big"))[^1];
        var copying = Task.Factory.StartNew(() => FileOperations.CopyInto(app.PathOf("big"), app.PathOf("to")), TaskCreationOptions.LongRunning);
        Assert.IsTrue(SpinWait.SpinUntil(() => Directory.Exists(app.PathOf("to/big")), TimeSpan.FromSeconds(15)));
        app.Write("to/big/theirs.txt", "theirs");
        File.Delete(last);
        Assert.ThrowsExactly<FileNotFoundException>(() => copying.GetAwaiter().GetResult());
        CollectionAssert.AreEqual(new[] { "theirs.txt" }, Directory.GetFileSystemEntries(app.PathOf("to/big")).Select(Path.GetFileName).ToArray());
    }

    [TestMethod]
    public void A_copied_folder_goes_next_to_itself_or_elsewhere_but_not_into_itself()
    {
        using var app = Start([.. Files, ("資料/x.txt", "")]);
        app.Press("down", "ctrl+c", "ctrl+v");
        app.WaitFor(() => app.Screen.Contains("src copy を作成しました"), "the copy");
        Assert.AreEqual("x", app.Read("src copy/deep/x.cs"));
        app.Press("up", "right", "down", "ctrl+v");
        app.WaitForText("src を自分の中にコピーすることはできません");
        CollectionAssert.AreEqual(new[] { "x.cs" }, Directory.GetFileSystemEntries(app.PathOf("src/deep")).Select(Path.GetFileName).ToArray());
        ShowMenu(app, "資料");
        app.ClickOn("貼り付け");
        app.WaitFor(() => app.Screen.Contains("src を作成しました"), "the copy elsewhere");
        Assert.AreEqual("x", app.Read("資料/src/deep/x.cs"));
    }

    [TestMethod]
    public void Cut_files_look_faint_until_they_are_pasted_or_given_up()
    {
        using var app = Start(Files);
        app.Press("ctrl+v");
        Assert.Contains("貼り付けるファイルがありません", app.Screen);
        var plain = StyleOf(app, "a.txt");
        app.Press("end", "up", "ctrl+x", "home");
        Assert.AreNotEqual(plain, StyleOf(app, "a.txt"));
        app.Press("escape");
        Assert.AreEqual(plain, StyleOf(app, "a.txt"));
        app.Press("ctrl+v");
        Assert.IsTrue(File.Exists(app.PathOf("a.txt")));
        app.Press("end", "up", "ctrl+x", "ctrl+v");
        Assert.AreEqual("a", app.Read("a.txt"));
        app.Press("ctrl+x", "up", "ctrl+v");
        Assert.AreEqual("a", app.Read("src/a.txt"));
        Assert.IsFalse(File.Exists(app.PathOf("a.txt")));
        app.Press("home");
        Assert.AreEqual(plain, StyleOf(app, "a.txt"));
    }

    [TestMethod]
    public void Space_opens_a_file_and_stays_in_the_list()
    {
        using var app = Start(Files);
        app.Press("end", "space");
        Assert.AreEqual("b", app.Text);
        app.Press("up", "space");
        Assert.AreEqual("a", app.Text);
        Assert.HasCount(1, app.Workbench.Editors.Active.Tabs);
        app.Press("up", "space");
        Assert.IsTrue(Shows(app, "main.cs"));
        app.Press("space");
        Assert.IsFalse(Shows(app, "main.cs"));
    }

    [TestMethod]
    public void A_name_that_looks_like_markup_can_be_moved()
    {
        using var app = Start([("[bold].tsx", "page"), ("資料/x.txt", "")]);
        Cut(app, "[bold].tsx");
        ShowMenu(app, "資料");
        app.ClickOn("貼り付け");
        Assert.AreEqual("page", app.Read("資料/[bold].tsx"));
        Assert.IsFalse(File.Exists(app.PathOf("[bold].tsx")));
    }

    [TestMethod]
    public void Renaming_can_change_only_the_case_of_letters()
    {
        using var app = Start(Files);
        var ignoresCase = File.Exists(app.PathOf("A.TXT"));
        FileOperations.Rename(app.PathOf("a.txt"), app.PathOf("A.txt"));
        FileOperations.Rename(app.PathOf("src"), app.PathOf("SRC"));
        CollectionAssert.IsSubsetOf(new[] { "A.txt", "SRC" }, new DirectoryInfo(app.Root).GetFileSystemInfos().Select(f => f.Name).ToArray());
        if (ignoresCase) return;
        app.Write("a.txt", "other");
        app.Write("src/x", "");
        Assert.ThrowsExactly<IOException>(() => FileOperations.Rename(app.PathOf("a.txt"), app.PathOf("A.txt")));
        Assert.ThrowsExactly<IOException>(() => FileOperations.Rename(app.PathOf("src"), app.PathOf("SRC")));
        Assert.AreEqual("a", app.Read("A.txt"));
    }

    [TestMethod]
    public void The_filter_does_not_offer_files_that_are_gone()
    {
        using var app = Start(Files);
        app.Press("down", "right", "left");
        File.Delete(app.PathOf("src/main.cs"));
        app.Workbench.NotifyFilesChanged();
        app.Press("/");
        app.Type("main");
        Assert.IsFalse(Shows(app, "main.cs"));
    }

    [TestMethod]
    public void Duplicates_get_free_names_and_copy_links_as_links()
    {
        using var app = Start(Files);
        File.CreateSymbolicLink(app.PathOf("src/link"), "main.cs");
        app.Press("down");
        for (var i = 0; i < 2; i++)
        {
            app.Press("home", "down", "m");
            app.ClickOn("複製");
            app.WaitFor(() => app.Screen.Contains($"src copy{(i == 0 ? "" : " 2")} を作成しました"), "the copy");
        }
        Assert.IsTrue(Shows(app, "src copy 2"));
        Assert.AreEqual("x", app.Read("src copy 2/deep/x.cs"));
        Assert.AreEqual("main.cs", new FileInfo(app.PathOf("src copy/link")).LinkTarget);
    }

    [TestMethod]
    public void Deleting_for_good_asks_first_and_closes_the_tab()
    {
        using var app = Start(Files);
        Settings(app, """{ "explorer": { "useTrash": false } }""");
        app.ClickOn("src");
        app.ClickOn("main.cs");
        app.Press("left", "m");
        app.ClickOn("削除");
        StringAssert.Contains(app.Screen, "元に戻せません");
        app.Press("escape");
        Assert.IsTrue(File.Exists(app.PathOf("src/main.cs")));
        app.Press("m");
        app.ClickOn("削除");
        app.Press("enter");
        Assert.IsTrue(File.Exists(app.PathOf("src/main.cs")));
        app.Press("m");
        app.ClickOn("削除");
        app.Type("d");
        app.WaitForText("src を削除しました");
        Assert.IsFalse(Directory.Exists(app.PathOf("src")));
        Assert.IsFalse(Shows(app, "src"));
        Assert.IsNull(app.Workbench.ActiveTab);
    }

    [TestMethod]
    public void Shift_Delete_never_uses_the_trash()
    {
        using var app = Start(Files);
        app.Press("end", "shift+delete");
        Assert.Contains("b.txt を完全に削除しますか？ この操作は元に戻せません。", app.Screen);
        app.Press("enter");
        Assert.IsTrue(File.Exists(app.PathOf("b.txt")));
        app.Press("shift+delete", "d");
        app.WaitFor(() => !File.Exists(app.PathOf("b.txt")), "the deletion");
        app.WaitForText("b.txt を削除しました");
    }

    [TestMethod]
    public void Deleting_a_link_keeps_what_it_points_to()
    {
        using var app = Start(Files);
        Settings(app, """{ "explorer": { "useTrash": false } }""");
        Directory.CreateSymbolicLink(app.PathOf("zlink"), app.PathOf("src"));
        app.Workbench.NotifyFilesChanged();
        app.Tick();
        var (x, y) = app.Find("zlink");
        app.Driver.Click(x, y, TerminalMouseButton.Right);
        app.Tick();
        app.ClickOn("削除");
        app.Type("d");
        app.WaitFor(() => !Shows(app, "zlink"), "the deletion");
        Assert.AreEqual("x", app.Read("src/deep/x.cs"));
    }

    [TestMethod]
    public void Links_in_a_circle_and_unreadable_folders_do_no_harm()
    {
        if (OperatingSystem.IsWindows()) return;
        using var app = Start(Files);
        Directory.CreateSymbolicLink(app.PathOf("circle"), app.Root);
        Directory.CreateDirectory(app.PathOf("locked"));
        File.SetUnixFileMode(app.PathOf("locked"), UnixFileMode.None);
        app.Workbench.NotifyFilesChanged();
        app.Tick();
        app.Press("home", "down", "right", "down", "right");
        Assert.AreEqual(3, Panel(app).Count(l => l == "a.txt"));
        app.ClickOn("locked");
        // Root may read everything.
        if (Environment.UserName != "root") StringAssert.Contains(app.Screen, "権限がありません");
        File.SetUnixFileMode(app.PathOf("locked"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        app.Write("locked/now.txt", "");
        app.ClickOn("locked");
        app.ClickOn("locked");
        Assert.IsTrue(Shows(app, "now.txt"));
        app.ClickOn("b.txt");
        Assert.AreEqual("b", app.Text);
    }

    [TestMethod]
    public void The_active_file_is_shown_without_taking_the_focus()
    {
        using var app = new TestApp([.. Files, ("か\u3099/i.md", "")]);
        app.Open("か\u3099/i.md");
        app.Workbench.Commands["explorer.revealActiveFile"].Run();
        app.Tick();
        app.Find("i.md ");
        Assert.IsTrue(Shows(app, "i.md"));
        app.Type("x");
        Assert.AreEqual("x", app.Text);
        app.Press("ctrl+k e", "enter");
        Assert.HasCount(1, app.Workbench.Editors.Active.Tabs);
    }

    [TestMethod]
    public void Hidden_files_follow_the_settings()
    {
        using var app = Start([.. Files, (".env", ""), (".git/HEAD", "")]);
        Assert.IsTrue(Shows(app, ".env"));
        Assert.IsTrue(Shows(app, ".git"));
        Assert.AreEqual((Color)Palette.Muted, StyleOf(app, ".git").Text);
        Settings(app, """{ "explorer": { "showHidden": false } }""");
        Assert.IsFalse(Shows(app, ".env") || Shows(app, ".git"));
        Assert.IsTrue(Shows(app, "a.txt"));
    }

    static (Color? Text, Color? Background) StyleOf(TestApp app, string text)
    {
        var (x, y) = app.Find(text);
        var style = app.Driver.Screen[x, y].Style;
        return (style.TryGetForeground(out var color) ? color : null, style.TryGetBackground(out var background) ? background : null);
    }

    static bool IsMarked(TestApp app, string name)
    {
        var view = app.Workbench.Sidebar.Current!.View;
        return app.Driver.Screen[view.Bounds.X, view.Bounds.Y + Array.FindIndex(app.RowsOf(view), row => row.Contains(name))].Style == Palette.SelectedRow;
    }

    static string[] Rows(TestApp app) => [.. app.RowsOf(app.Workbench.Sidebar.Current!.View).Skip(1).TakeWhile(row => row.Length > 0)];

    [TestMethod]
    public void Files_begin_below_the_arrows_of_the_folders_beside_them()
    {
        using var app = Start(Files);
        app.Press("down", "right", "down", "right");
        Assert.AreEqual(app.Workbench.Sidebar.Current!.View.Bounds.X, app.Find("⌄").X);
        CollectionAssert.AreEqual(new[] { "  ⌄ src", "    ⌄ deep", "      x.cs", "    main.cs", "  a.txt", "  b.txt" }, Rows(app));
    }

    [TestMethod]
    public void Icons_stand_before_the_names_and_below_each_other_when_folders_have_them_too()
    {
        using var app = Start(Files);
        Settings(app, """{ "appearance": { "icons": "nerd-font" }, "explorer": { "showHidden": false } }""");
        CollectionAssert.AreEqual(new[] { "  \uEAB6 src", "  \uF15C a.txt", "  \uF15C b.txt" }, Rows(app).Select(row => row.Replace("\U000F0219", "\uF15C")).ToArray());
        Settings(app, """{ "appearance": { "icons": "nerd-font" }, "explorer": { "showHidden": false, "folderIcons": true } }""");
        Assert.AreEqual(app.Find("src").X, app.Find("a.txt").X);
        Assert.AreEqual(app.Workbench.Sidebar.Current!.View.Bounds.X + 6, app.Find("src").X);
        Settings(app, "{ }");
        Icons.Use(new());
    }

    [TestMethod]
    public void Folders_that_hold_only_one_folder_share_a_row_once_they_are_open()
    {
        using var app = Start(("a/b/c/x.txt", ""), ("a/b/c/y.txt", ""), ("d.txt", ""));
        app.Press("down");
        CollectionAssert.AreEqual(new[] { "  › a", "  d.txt" }, Rows(app));
        app.Press("right");
        CollectionAssert.AreEqual(new[] { "  ⌄ a/b/c", "    x.txt", "    y.txt", "  d.txt" }, Rows(app));
        app.Press("right", "enter", "ctrl+k e", "left", "left");
        CollectionAssert.AreEqual(new[] { "  › a/b/c", "  d.txt" }, Rows(app));
        app.Press("left", "enter");
        CollectionAssert.AreEqual(Array.Empty<string>(), Rows(app), "Left goes from the whole row to the folder above it.");
        app.Press("enter", "down", "right");

        app.Write("a/z.txt", "");
        app.WaitFor(() => Shows(app, "z.txt"), "the row to come apart");
        CollectionAssert.AreEqual(new[] { "  ⌄ a", "    ⌄ b/c", "      x.txt", "      y.txt", "    z.txt", "  d.txt" }, Rows(app));

        Settings(app, """{ "explorer": { "compactFolders": false, "showHidden": false } }""");
        CollectionAssert.AreEqual(new[] { "  ⌄ a", "    ⌄ b", "      ⌄ c", "        x.txt", "        y.txt", "    z.txt", "  d.txt" }, Rows(app));
    }

    [TestMethod]
    public void The_menu_is_about_the_folder_under_the_mouse()
    {
        using var app = Start(("one/two/three/x.txt", ""), ("d.txt", ""));
        app.Press("down", "right");
        ShowMenu(app, "two");
        app.ClickOn("名前の変更");
        app.Type("２");
        app.Press("enter");
        app.WaitFor(() => Rows(app)[0] == "  ⌄ one/２/three", "the new name");
        Assert.IsTrue(File.Exists(app.PathOf("one/２/three/x.txt")));
        app.Press("m");
        app.ClickOn("新しいファイル…");
        app.Type("last.txt");
        app.Press("enter");
        Assert.IsTrue(File.Exists(app.PathOf("one/２/three/last.txt")), "The keyboard works on the last one.");
    }

    [TestMethod]
    public void The_filter_finds_every_folder_of_a_row()
    {
        using var app = Start([.. Files, ("one/two/x.txt", "")]);
        app.Press("down", "right");
        app.Type("/");
        app.Type("one");
        Assert.AreEqual("  ⌄ one/two", Rows(app)[2]);
        Assert.IsFalse(Shows(app, "src") || Shows(app, "x.txt"));
    }

    [TestMethod]
    public void The_file_in_the_editor_is_marked_and_the_selection_only_while_it_is_used()
    {
        using var app = Start(Files);
        app.Press("end", "enter");
        Assert.IsTrue(IsMarked(app, "b.txt"));
        app.Press("ctrl+k e", "up");
        Assert.IsTrue(IsMarked(app, "a.txt") && IsMarked(app, "b.txt"));
        app.Workbench.Editors.FocusActive();
        app.Tick();
        Assert.IsFalse(IsMarked(app, "a.txt"));
        Assert.IsTrue(IsMarked(app, "b.txt"));
    }

    [TestMethod]
    public void The_tree_follows_the_editor_only_when_it_should()
    {
        using var app = Start(Files);
        app.Open("src/deep/x.cs");
        Assert.IsFalse(Shows(app, "x.cs"));
        app.Open("a.txt");
        Settings(app, """{ "explorer": { "autoReveal": true } }""");
        app.Press("escape");
        app.Open("src/deep/x.cs");
        Assert.IsTrue(Shows(app, "x.cs"));
        app.Press("ctrl+k e", "left", "left");
        app.Workbench.NotifyFilesChanged();
        app.Tick();
        Assert.IsFalse(Shows(app, "x.cs"), "What the user closes stays closed until another file is opened.");
    }

    [TestMethod]
    public void Keys_do_what_they_do_in_VS_Code()
    {
        using var app = new TestApp([.. Files, (".settings/settings.json", """{ "explorer": { "useTrash": false } }""")]);
        app.Press("ctrl+k e", "end", "up", "shift+alt+c");
        Assert.AreEqual(app.PathOf("a.txt"), Clipboard.Text(app.Driver.App));
        app.Press("f2");
        app.Type("c.txt");
        app.Press("enter");
        Assert.IsTrue(File.Exists(app.PathOf("c.txt")));
        app.Press("delete", "d");
        app.WaitFor(() => !File.Exists(app.PathOf("c.txt")), "the file to go");
        app.Press("home", "f2", "delete");
        Assert.DoesNotContain("名前を変更", app.Screen);
    }

    [TestMethod]
    public void A_file_opens_in_the_pane_to_the_right_which_is_made_when_there_is_none()
    {
        using var app = new TestApp(KeyEncoding.Kitty, Files);
        app.Open("b.txt");
        app.Press("ctrl+k e", "end", "up", "ctrl+enter");
        Assert.HasCount(2, app.Workbench.Editors.Groups);
        Assert.AreEqual("a", app.Text);
        app.Press("ctrl+k left", "ctrl+k e", "up", "right", "end", "up", "up");
        ShowMenu(app, "main.cs");
        app.ClickOn("横に開く");
        Assert.HasCount(2, app.Workbench.Editors.Groups);
        Assert.AreEqual("class 猫;", app.Text);
        Assert.HasCount(2, app.Workbench.Editors.Active.Tabs);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void A_file_that_cannot_be_opened_on_the_right_leaves_the_panes_alone(int panes)
    {
        using var app = new TestApp(KeyEncoding.Kitty, ("a.txt", "a"), ("b.bin", "\0"));
        app.Open("a.txt");
        if (panes == 2) app.Press("ctrl+\\", "ctrl+k left");
        app.Press("ctrl+k e", "end", "ctrl+enter");
        Assert.Contains("b.bin", app.Screen.TrimEnd().Split('\n')[^1]);
        Assert.HasCount(panes, app.Workbench.Editors.Groups);
        Assert.AreEqual(app.Workbench.Editors.Groups[0], app.Workbench.Editors.Active);
    }

    [TestMethod]
    public void Another_folder_replaces_the_tree()
    {
        using var app = Start(Files);
        app.Press("end");
        app.Workbench.OpenFolder(app.PathOf("src"));
        app.Tick();
        CollectionAssert.AreEqual(new[] { "src", "deep", "main.cs" }, Panel(app));
    }

    [TestMethod]
    public void A_folder_with_thousands_of_files_scrolls_to_its_end()
    {
        using var app = Start([.. Enumerable.Range(0, 3000).Select(i => ($"many/{i:0000}.txt", $"{i}"))]);
        app.Press("down", "right", "end");
        Assert.IsTrue(Shows(app, "2999.txt"));
        Assert.IsFalse(Shows(app, "0000.txt"));
        app.Press("pageup", "enter");
        Assert.AreNotEqual("2999", app.Text);
        app.Press("ctrl+k e", "home");
        Assert.IsTrue(Shows(app, "0000.txt"));
    }

    [TestMethod]
    public void Opening_a_file_that_is_gone_in_the_file_manager_shows_an_error()
    {
        using var app = Start(Files);
        app.Press("down", "down", "m");
        File.Delete(app.PathOf("a.txt"));
        app.ClickOn("ファイルマネージャーで開く");
        app.WaitFor(() => app.Screen.Contains("見つかりません"), "the error");
    }

    [TestMethod]
    public void Uppercase_M_opens_the_context_menu()
    {
        using var app = Start(Files);
        app.Press("down");
        app.Type("M");
        StringAssert.Contains(app.Screen, "名前の変更");
        StringAssert.Contains(app.Screen, "削除");
    }

    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows)]
    public async Task Trash_removes_local_entries_and_rejects_missing_or_network_paths()
    {
        var folder = Directory.CreateTempSubdirectory("tue-trash-").FullName;
        try
        {
            var file = Path.Combine(folder, "a.txt");
            var sub = Path.Combine(folder, "sub");
            Directory.CreateDirectory(sub);
            File.WriteAllText(file, "one");
            File.WriteAllText(Path.Combine(sub, "b.txt"), "two");

            await FileOperations.TrashAsync(file);
            await FileOperations.TrashAsync(sub);

            Assert.IsFalse(File.Exists(file));
            Assert.IsFalse(Directory.Exists(sub));
            await Assert.ThrowsAsync<IOException>(() => FileOperations.TrashAsync(@"\\localhost\invalid-share\file.txt"));
            await Assert.ThrowsAsync<IOException>(() => FileOperations.TrashAsync(Path.Combine(folder, "missing.txt")));
        }
        finally { if (Directory.Exists(folder)) FileOperations.Delete(folder); }
    }

    [TestMethod]
    public void Delete_removes_read_only_entries_and_keeps_directory_link_targets()
    {
        var folder = Directory.CreateTempSubdirectory("tue-del-").FullName;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var readOnlyFile = Path.Combine(folder, "ro.txt");
                File.WriteAllText(readOnlyFile, "locked");
                File.SetAttributes(readOnlyFile, FileAttributes.ReadOnly);
                FileOperations.Delete(readOnlyFile);
                Assert.IsFalse(File.Exists(readOnlyFile));

                var readOnlyDir = Path.Combine(folder, "ro-dir");
                var nested = Path.Combine(readOnlyDir, "nested");
                Directory.CreateDirectory(nested);
                var nestedFile = Path.Combine(nested, "inner.txt");
                File.WriteAllText(nestedFile, "locked");
                File.SetAttributes(nestedFile, FileAttributes.ReadOnly);
                File.SetAttributes(nested, FileAttributes.ReadOnly);
                FileOperations.Delete(readOnlyDir);
                Assert.IsFalse(Directory.Exists(readOnlyDir));
            }

            var target = Path.Combine(folder, "target");
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "keep.txt"), "kept");

            if (OperatingSystem.IsWindows())
            {
                var junction = Path.Combine(folder, "junction");
                using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", junction, target]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
                mklink.WaitForExit();
                Assert.AreEqual(0, mklink.ExitCode);
                FileOperations.Delete(junction);
                Assert.IsFalse(Directory.Exists(junction));
                Assert.AreEqual("kept", File.ReadAllText(Path.Combine(target, "keep.txt")));
            }

            var symlink = Path.Combine(folder, "dirlink");
            var createdLink = false;
            try { Directory.CreateSymbolicLink(symlink, target); createdLink = true; }
            catch (Exception e) when (OperatingSystem.IsWindows() && e is UnauthorizedAccessException or IOException) { }
            if (createdLink)
            {
                FileOperations.Delete(symlink);
                Assert.IsFalse(Directory.Exists(symlink));
                Assert.AreEqual("kept", File.ReadAllText(Path.Combine(target, "keep.txt")));
            }
        }
        finally { if (Directory.Exists(folder)) FileOperations.Delete(folder); }
    }

    [TestMethod]
    public void Duplicate_copies_a_directory_symlink_as_a_directory_symlink()
    {
        var folder = Directory.CreateTempSubdirectory("tue-dup-").FullName;
        try
        {
            var target = Path.Combine(folder, "target");
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "a.txt"), "kept");
            var link = Path.Combine(folder, "dirlink");
            try { Directory.CreateSymbolicLink(link, target); }
            catch (Exception e) when (OperatingSystem.IsWindows() && e is UnauthorizedAccessException or IOException)
            {
                Assert.Inconclusive("Symbolic links require Developer Mode or administrator privileges on Windows.");
                return;
            }

            var copy = FileOperations.Duplicate(link);

            Assert.IsTrue(Directory.Exists(copy));
            Assert.AreEqual(target, new DirectoryInfo(copy).LinkTarget);
        }
        finally { if (Directory.Exists(folder)) FileOperations.Delete(folder); }
    }

    [TestMethod]
    public void CreateFile_and_CreateFolder_reject_invalid_paths_without_leaving_folders()
    {
        var folder = Directory.CreateTempSubdirectory("tue-create-").FullName;
        try
        {
            var root = OperatingSystem.IsWindows() ? @"Z:\" : "/";
            var trailing = Path.Combine(folder, "stray", "foo") + Path.DirectorySeparatorChar;
            foreach (var invalid in (string[])[root, trailing])
            {
                Assert.ThrowsExactly<IOException>(() => FileOperations.CreateFile(invalid));
                Assert.ThrowsExactly<IOException>(() => FileOperations.CreateFolder(invalid));
            }
            Assert.IsFalse(Directory.Exists(Path.Combine(folder, "stray")));
        }
        finally { if (Directory.Exists(folder)) FileOperations.Delete(folder); }
    }
}
