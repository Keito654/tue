using CsTtt.App;
using CsTtt.Files;
using XenoAtom.Terminal;

namespace CsTtt.Tests.Explorer;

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

    static bool Shows(TestApp app, string name) => Panel(app).Contains(name);

    /// <summary>The names in the panel, one per line without indentation.</summary>
    static string[] Panel(TestApp app)
        => [.. app.Screen.Split('\n').Skip(2).Select(l => l.Split('│')[0].Trim(' ', '›', '⌄')).TakeWhile(l => l.Length > 0)];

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
            app.WaitFor(() => Directory.Exists(app.PathOf(i == 0 ? "src copy" : "src copy 2")), "the copy");
        }
        app.WaitFor(() => Shows(app, "src copy 2"), "the new row");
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
        app.Press("ctrl+k e", "left", "m");
        app.ClickOn("削除");
        StringAssert.Contains(app.Screen, "元に戻せません");
        app.Press("escape");
        Assert.IsTrue(File.Exists(app.PathOf("src/main.cs")));
        app.Press("m");
        app.ClickOn("削除");
        app.Press("enter");
        app.WaitFor(() => !Directory.Exists(app.PathOf("src")) && !Shows(app, "src"), "the deletion");
        Assert.IsNull(app.Workbench.ActiveTab);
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
        app.Press("enter");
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
        app.Workbench.Commands["explorer.revealActiveFile"].Execute(app.Workbench.View);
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
        Assert.IsFalse(Shows(app, ".git"));
        Settings(app, """{ "explorer": { "showHidden": false } }""");
        Assert.IsFalse(Shows(app, ".env"));
        Assert.IsTrue(Shows(app, "a.txt"));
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
}
