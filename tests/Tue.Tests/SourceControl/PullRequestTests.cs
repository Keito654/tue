using System.Runtime.CompilerServices;
using System.Text;
using Tue.App;
using Tue.Files;
using Tue.PullRequests;
using Tue.SourceControl;

namespace Tue.Tests.SourceControl;

[TestClass]
public class PullRequestTests
{
    const string Url = "https://github.com/octo/app/pull/12";

    string _answers = "";
    string? _path;

    static string Tools([CallerFilePath] string file = "")
        => OperatingSystem.IsWindows()
            ? Path.Combine(AppContext.BaseDirectory, "fake-gh")
            : Path.GetFullPath("../../../e2e", file);

    [TestInitialize]
    public void Prepare()
    {
        _answers = Directory.CreateTempSubdirectory("tue-gh-").FullName;
        _path = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", $"{Tools()}{Path.PathSeparator}{_path}");
        Environment.SetEnvironmentVariable("FAKE_GITHUB", _answers);
        Answer("view-12.json", """
            {"title":"日本語の題名 ﾊﾞ","author":{"login":"hanako"},"state":"OPEN","isDraft":false,"body":"説明です。\r\n<!-- 見えない\nコメント -->\n1\n2\n3\n4\n5\n6\n7\n最後の行","baseRefName":"main","headRefName":"topic","baseRefOid":"base1","headRefOid":"head1","changedFiles":4}
            """);
        Answer("files.jsonl", """
            {"path":"src/深い/変更.cs","oldPath":null,"status":"modified","additions":1,"deletions":1}
            {"path":"new.txt","oldPath":null,"status":"added","additions":2,"deletions":0}
            {"path":"gone.txt","oldPath":null,"status":"removed","additions":0,"deletions":1}
            {"path":"after #1.txt","oldPath":"before.txt","status":"renamed","additions":1,"deletions":1}

            """);
        Answer("start", "start1\n");
        Answer($"start1/src/{Uri.EscapeDataString("深い")}/{Uri.EscapeDataString("変更.cs")}", "// 前\nclass A;\n");
        Answer($"head1/src/{Uri.EscapeDataString("深い")}/{Uri.EscapeDataString("変更.cs")}", "// 後\nclass A;\n");
        Answer("head1/new.txt", "one\ntwo\n");
        Answer("start1/gone.txt", "bye\n");
        Answer("start1/before.txt", "old name\n");
        Answer("head1/after%20%231.txt", "new name\n");
    }

    [TestCleanup]
    public void Restore()
    {
        Environment.SetEnvironmentVariable("PATH", _path);
        Environment.SetEnvironmentVariable("FAKE_GITHUB", null);
        try { if (Directory.Exists(_answers)) FileOperations.Delete(_answers); }
        catch (IOException) { } // On Windows, a fake gh that nobody waits for may still be writing its log.
    }

    void Answer(string name, string text) => Answer(name, Encoding.UTF8.GetBytes(text));

    void Answer(string name, byte[] bytes)
    {
        var file = Path.Combine(_answers, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, bytes);
    }

    static TestApp Open(string url = Url, int columns = 100, int rows = 30)
    {
        var app = new TestApp(columns, rows);
        try
        {
            Features.Open(app.Workbench, url);
            app.WaitFor(() => app.Screen.Contains(" PR ") && !app.Screen.Contains("読み込んでいます"), "the pull request");
            return app;
        }
        catch { app.Dispose(); throw; }
    }

    static void Choose(TestApp app, string file)
    {
        app.ClickOn(file);
        app.WaitFor(() => app.Workbench.ActiveTab is DiffTab { Editor: not null }, "the diff");
    }

    [TestMethod]
    [DataRow("https://github.com/octo/app/pull/12", "octo/app", 12)]
    [DataRow("http://www.github.com/octo/app.js/pull/12/files?w=1#diff", "octo/app.js", 12)]
    [DataRow("github.com/octo/app/pull/12/", "octo/app", 12)]
    [DataRow("https://github.com/octo/app/issues/12", null, 0)]
    [DataRow("https://github.com/octo/app/pull/12x", null, 0)]
    [DataRow("https://example.com/github.com/octo/app/pull/12", null, 0)]
    [DataRow("src/pull/12", null, 0)]
    public void Addresses_are_recognized(string text, string? repository, int number)
        => Assert.AreEqual(repository is null ? null : new PullRequestAddress(repository, number), PullRequestAddress.Parse(text));

    [TestMethod]
    [DataRow("https://github.com/octo/app.git\n", "octo/app")]
    [DataRow("https://user:secret@github.com/octo/app", "octo/app")]
    [DataRow("git@github.com:octo/app.js.git", "octo/app.js")]
    [DataRow("ssh://git@github.com/octo/app/", "octo/app")]
    [DataRow("https://gitlab.com/octo/app.git", null)]
    [DataRow("/srv/github.com/octo/app", null)]
    public void Remotes_are_recognized(string remote, string? repository) => Assert.AreEqual(repository, PullRequestAddress.RepositoryOf(remote));

    [TestMethod]
    public void The_panel_shows_the_request_and_opens_its_files_read_only()
    {
        using var app = Open();
        foreach (var text in new[] { "#12 日本語の題名 ﾊﾞ", "オープン  hanako", "main ← topic", "説明です。", "4 ファイル", "+4 -3", "M 変更.cs src/深い" }) StringAssert.Contains(app.Screen, text);
        Assert.IsFalse(app.Screen.Contains("見えない") || app.Screen.Contains("最後の行"));
        Assert.AreEqual("default", app.PointerAt("説明です。"));
        Assert.AreEqual("pointer", app.PointerAt("変更.cs"));
        Assert.AreEqual("pointer", app.PointerAt("続きを表示"));
        app.ClickOn("続きを表示");
        StringAssert.Contains(app.Screen, "最後の行");

        Choose(app, "変更.cs");
        Assert.IsTrue(app.Workbench.Sidebar.HasFocusWithin);
        StringAssert.Contains(app.Screen, "変更.cs (#12)");
        StringAssert.Contains(app.Screen, "main → topic");
        StringAssert.Contains(app.Row("// 後"), "// 前");
        app.Type("x");
        Assert.AreEqual("// 後\nclass A;\n", app.Text);
        app.Workbench.Commands["diff.open"].Run();
        app.Tick();
        Assert.IsInstanceOfType<DiffTab>(app.Workbench.ActiveTab);
    }

    [TestMethod]
    [DataRow("new.txt", "新しいファイル", "two")]
    [DataRow("gone.txt", "削除されたファイル", "bye")]
    [DataRow("after #1.txt", "before.txt から名前を変更", "old name")]
    public void Files_without_a_counterpart_are_shown(string file, string fact, string text)
    {
        using var app = Open();
        Choose(app, file);
        StringAssert.Contains(app.Screen, fact);
        StringAssert.Contains(app.Screen, text);
    }

    [TestMethod]
    public void Files_in_Shift_JIS_are_readable()
    {
        Answer("start1/before.txt", TestApp.Sjis("表示 ソ\r\n"));
        Answer("head1/after%20%231.txt", TestApp.Sjis("表示 能力\r\n"));
        using var app = Open();
        Choose(app, "after #1.txt");
        StringAssert.Contains(app.Row("表示 能力"), "表示 ソ");
        StringAssert.Contains(app.Screen, "Shift_JIS");
    }

    [TestMethod]
    public void Loading_again_keeps_the_selected_file()
    {
        using var app = Open();
        app.Press("down");
        app.ClickOn("続きを表示");
        app.Press("end", "up");
        Features.Open(app.Workbench, Url);
        app.Tick();
        app.WaitFor(() => !app.Screen.Contains("読み込んでいます"), "the pull request");
        app.Press("enter");
        app.WaitFor(() => app.Screen.Contains("bye"), "the file that was selected");
    }

    [TestMethod]
    public void Keys_choose_a_file_and_saving_elsewhere_does_not_ask_again()
    {
        using var app = Open();
        app.Press("down", "enter");
        app.WaitFor(() => app.Screen.Contains("two"), "the diff");
        Directory.Delete(Path.Combine(_answers, "head1"), true);
        app.Workbench.NotifyFilesChanged();
        Thread.Sleep(200);
        app.Tick();
        StringAssert.Contains(app.Screen, "two");
        app.Press("f6", "down", "down", "enter");
        app.WaitFor(() => app.Screen.Contains("見つからないか、見る権限がありません"), "the failure");
    }

    static bool IsShown(TestApp app) => app.Workbench.Sidebar.Panels.Any(panel => panel.Title == "PR");

    [TestMethod]
    public void The_panel_leaves_the_sidebar_when_closed()
    {
        using var app = Open();
        Assert.IsTrue(IsShown(app));
        app.Workbench.Commands["pr.close"].Run();
        app.Tick();
        Assert.IsFalse(IsShown(app));
        Assert.IsFalse(app.Screen.Contains("日本語の題名"));
        app.Workbench.Commands["pr.close"].Run();
        app.Workbench.Commands["pr.refresh"].Run();
    }

    [TestMethod]
    public void Refreshing_shows_new_work_and_keeps_the_old_view_after_a_failure()
    {
        using var app = Open();
        Answer("view-12.json", File.ReadAllText(Path.Combine(_answers, "view-12.json")).Replace("OPEN", "MERGED").Replace("head1", "head2"));
        Answer("head2/new.txt", "three\n");
        app.Workbench.Commands["pr.refresh"].Run();
        app.WaitFor(() => app.Screen.Contains("マージ済み"), "the new state");
        Choose(app, "new.txt");
        StringAssert.Contains(app.Screen, "three");

        Answer("logged-out", "");
        app.Workbench.Commands["pr.refresh"].Run();
        app.WaitFor(() => app.Screen.Contains("再試行"), "the failure");
        StringAssert.Contains(app.Screen, "日本語の題名");
        File.Delete(Path.Combine(_answers, "logged-out"));
        app.ClickOn("再試行");
        app.WaitFor(() => !app.Screen.Contains("再試行") && !app.Screen.Contains("読み込んでいます"), "the second attempt");
    }

    [TestMethod]
    public void Problems_say_what_to_do()
    {
        using (var app = Open("https://github.com/octo/app/pull/404")) StringAssert.Contains(app.Screen, "見つからないか");
        Answer("logged-out", "");
        using (var app = Open())
        {
            StringAssert.Contains(string.Concat(app.RowsOf(app.Workbench.Sidebar)), "gh auth login");
            File.Delete(Path.Combine(_answers, "logged-out"));
            app.Press("enter");
            app.WaitFor(() => app.Screen.Contains("日本語の題名"), "the second attempt");
        }
        Environment.SetEnvironmentVariable("PATH", _answers);
        using (var app = Open()) StringAssert.Contains(app.Screen, "https://cli.github.com");
    }

    [TestMethod]
    public void Thousands_of_files_are_all_listed()
    {
        Answer("files.jsonl", string.Concat(Enumerable.Range(1, 3000).Select(i => $$"""{"path":"src/file{{i}}.txt","oldPath":null,"status":"added","additions":1,"deletions":{{i % 2}}}""" + "\n")));
        Answer("view-12.json", File.ReadAllText(Path.Combine(_answers, "view-12.json")).Replace("\"changedFiles\":4", "\"changedFiles\":3210"));
        using var app = Open();
        StringAssert.Contains(app.Screen, "3210 ファイル");
        StringAssert.Contains(app.Screen, "3000 件だけ");
        app.Press("end");
        StringAssert.Contains(app.Row("file3000.txt"), "+1 -0");
    }

    TestApp Ask(string? origin)
    {
        Answer("list.json", """
            [{"number":12,"title":"日本語の題名","author":{"login":"hanako"},"isDraft":false},{"number":7,"title":"Fix the build","author":null,"isDraft":true}]
            """);
        var app = Repo.Create(("a.txt", "a\n"));
        try
        {
            if (origin is not null) app.Git("remote", "add", "origin", origin);
            app.Workbench.Commands["pr.openDiff"].Run();
            app.WaitFor(() => app.Screen.Contains("プルリクエストを開く") && !app.Screen.Contains("読み込んでいます"), "the dialog");
            return app;
        }
        catch { app.Dispose(); throw; }
    }

    [TestMethod]
    [DataRow("日本語")]
    [DataRow("hana 題名")]
    [DataRow("#12")]
    [DataRow(Url)]
    public void The_dialog_opens_what_was_typed(string text)
    {
        using var app = Ask("git@github.com:octo/app.git");
        StringAssert.Contains(app.Row("#7 "), "下書き Fix the build");
        app.Type(text);
        if (text == "日本語") Assert.IsFalse(app.Screen.Contains("Fix the build"));
        app.Press("enter");
        app.WaitFor(() => app.Screen.Contains("オープン  hanako"), "the pull request");
    }

    [TestMethod]
    public void The_dialog_opens_a_row_by_click_or_arrow()
    {
        using var app = Ask("https://github.com/octo/app.git");
        app.Press("down", "up", "enter");
        app.WaitFor(() => app.Screen.Contains("オープン  hanako"), "the pull request");
        app.Workbench.Commands["pr.openDiff"].Run();
        app.WaitFor(() => app.Screen.Contains("Fix the build"), "the list");
        app.ClickOn("Fix the build");
        app.WaitFor(() => app.Screen.Contains("octo/app #7"), "the other pull request");
    }

    [TestMethod]
    public void Without_a_github_origin_only_an_address_is_accepted()
    {
        using var app = Ask(null);
        StringAssert.Contains(app.Screen, "URL を入力してください");
        app.Type("12");
        app.Press("enter");
        StringAssert.Contains(app.Screen, "origin が GitHub のリポジトリではありません");
        app.Press("ctrl+a");
        app.Type(Url);
        app.Press("enter");
        app.WaitFor(() => app.Screen.Contains("オープン  hanako"), "the pull request");
    }

    [TestMethod]
    public void The_dialog_says_when_git_is_missing()
    {
        Environment.SetEnvironmentVariable("PATH", _answers);
        using var app = new TestApp();
        app.Workbench.Commands["pr.openDiff"].Run();
        app.WaitFor(() => app.Screen.Contains("git を実行できません"), "the reason");
        StringAssert.Contains(app.Screen, "URL を");
    }
}
