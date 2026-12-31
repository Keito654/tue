using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Tue.Lsp;
using Tue.Settings;

namespace Tue.Tests.Markdown;

[TestClass]
public class ExternalPreviewTests
{
    const string Key = "markdown.previewCommand";
    const string PathArgument = "--stdin-filepath=${file}";

    /// <summary>More than a pipe holds, so that a command that does not read keeps the writer waiting.</summary>
    static readonly string LongText = string.Concat(Enumerable.Repeat("長い文書の1行です。\n", 100_000));

    static TestApp With(Previewer previewer, string[] args, params (string Path, string Text)[] files)
    {
        var app = new TestApp(files);
        app.Workbench.ChangeSettings((Key, new JsonArray([.. FakePreviewer.Command(LogOf(app), previewer, args).Select(arg => (JsonNode)arg)])));
        return app;
    }

    static string LogOf(TestApp app) => app.PathOf("call.json");

    static FakePreviewer.Call CallOf(TestApp app)
    {
        FakePreviewer.Call? call = null;
        app.WaitFor(() =>
        {
            if (!File.Exists(LogOf(app))) return false;
            call = FakePreviewer.Read(LogOf(app));
            File.Delete(LogOf(app));
            return true;
        }, "call of the command");
        return call!;
    }

    static void AssertGot(string text, FakePreviewer.Call call) => CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(text), call.Input);

    [TestMethod]
    public void The_command_gets_the_unsaved_text_the_path_and_the_folder()
    {
        using var app = With(Previewer.Works, ["-", PathArgument], ("docs/a b.md", "# 題\r\n本文𠮟\r\n"));
        app.Open("docs/a b.md");
        app.Type("追記 ");
        app.Press("ctrl+k shift+b");
        var call = CallOf(app);
        CollectionAssert.AreEqual(new[] { "-", $"--stdin-filepath={app.PathOf(Path.Combine("docs", "a b.md"))}" }, call.Args);
        AssertGot("追記 # 題\n本文𠮟\n", call);
        Assert.AreEqual(app.PathOf("docs"), call.Folder);
        Assert.AreEqual("# 題\r\n本文𠮟\r\n", app.Read("docs/a b.md"));
        Assert.IsTrue(app.Editor.Document.IsDirty);
    }

    [TestMethod]
    public void A_document_without_a_path_leaves_out_the_arguments_that_have_it()
    {
        using var app = With(Previewer.Works, ["-", PathArgument, "${file}", "--theme=dark"]);
        app.Press("ctrl+n");
        app.Type("# 無題");
        app.Press("ctrl+k shift+b");
        var call = CallOf(app);
        CollectionAssert.AreEqual(new[] { "-", "--theme=dark" }, call.Args);
        AssertGot("# 無題", call);
        Assert.AreEqual(app.Root, call.Folder);
    }

    [TestMethod]
    public void A_file_that_does_not_exist_yet_has_its_path()
    {
        using var app = With(Previewer.Works, ["${file}"]);
        app.Open("new/a.md");
        app.Press("ctrl+k shift+b");
        var call = CallOf(app);
        CollectionAssert.AreEqual(new[] { app.PathOf(Path.Combine("new", "a.md")) }, call.Args);
        Assert.AreEqual(app.Root, call.Folder);
    }

    [TestMethod]
    public void A_file_in_another_encoding_arrives_in_utf_8()
    {
        using var app = With(Previewer.Works, ["-"]);
        app.WriteSjis("a.md", "# 日本語\r\n");
        app.Open("a.md");
        app.Press("ctrl+k shift+b");
        AssertGot("# 日本語\n", CallOf(app));
    }

    [TestMethod]
    public void The_preview_in_the_terminal_hands_over_its_source()
    {
        using var app = With(Previewer.Works, ["${file}"], ("a.md", "# **題**"));
        app.Open("a.md");
        app.Press("ctrl+k shift+v");
        app.WaitFor(() => app.Screen.Contains("a.md (プレビュー)"), "preview in the terminal");
        app.Press("ctrl+k shift+b");
        var call = CallOf(app);
        CollectionAssert.AreEqual(new[] { app.PathOf("a.md") }, call.Args);
        AssertGot("# **題**", call);
    }

    [TestMethod]
    [DataRow("a.md", true)]
    [DataRow("b.MARKDOWN", true)]
    [DataRow("c.txt", false)]
    [DataRow(null, false)]
    public void Only_markdown_is_handed_over(string? file, bool expected)
    {
        using var app = With(Previewer.Works, ["-"], (file ?? "placeholder.txt", "# Title"));
        if (file is not null) app.Open(file);
        app.Press("ctrl+k shift+b");
        if (expected)
        {
            Assert.Contains("でプレビューを開いています", app.Screen);
            CallOf(app);
        }
        else Assert.Contains("Markdown のファイルを開いているときに使えます", app.Screen);
    }

    [TestMethod]
    [DataRow(Previewer.Fails | Previewer.GivesReason, "が失敗しました: ポート 8080 は使用中です 別の番号を指定してください")]
    [DataRow(Previewer.Fails, "が失敗しました (終了コード 3)")]
    [DataRow(Previewer.SkipsInput | Previewer.Fails | Previewer.GivesReason, "が失敗しました: ポート 8080 は使用中です 別の番号を指定してください")]
    public void A_command_that_fails_says_why_and_editing_goes_on(Previewer previewer, string message)
    {
        using var app = With(previewer, ["-"], ("a.md", LongText));
        app.Open("a.md");
        app.Press("ctrl+k shift+b");
        app.WaitFor(() => app.Screen.Contains(message), "reason");
        Assert.DoesNotContain("OUTPUT OF THE COMMAND", app.Screen);
        app.Type("続き");
        app.Press("ctrl+s");
        Assert.StartsWith("続き長い", app.Read("a.md"));
    }

    [TestMethod]
    public void A_command_that_succeeds_without_reading_is_no_error()
    {
        using var app = With(Previewer.SkipsInput, ["${file}"], ("a.md", LongText));
        app.Open("a.md");
        app.Press("ctrl+k shift+b");
        var process = CallOf(app).ProcessId;
        app.WaitFor(() => !IsRunning(process), "end of the command");
        app.Workbench.ChangeSettings((Key, new JsonArray("no-such-previewer")));
        app.Press("ctrl+k shift+b");
        app.WaitFor(() => app.Screen.Contains("実行できません"), "message of the next command");
        Assert.DoesNotContain("失敗しました", app.Output);
    }

    [TestMethod]
    public void A_missing_command_names_itself_and_the_setting()
    {
        using var app = new TestApp(("a.md", "# 題"));
        app.Open("a.md");
        app.Press("ctrl+k shift+b");
        app.WaitFor(() => app.Screen.Contains("tmv を実行できません。インストールするか、設定 markdown.previewCommand を変えてください"), "reason");
        app.Type("続き");
        Assert.AreEqual("続き# 題", app.Text);
    }

    [TestMethod]
    public void A_command_is_looked_up_in_the_path()
    {
        var before = Programs.SearchPath;
        using var app = new TestApp(("a.md", "# 題"));
        try
        {
            Programs.SearchPath = Path.GetDirectoryName(Environment.ProcessPath)!;
            var command = FakePreviewer.Command(LogOf(app), Previewer.Works, "-");
            command[0] = Path.GetFileName(command[0]);
            app.Workbench.ChangeSettings((Key, new JsonArray([.. command.Select(arg => (JsonNode)arg)])));
            app.Open("a.md");
            app.Press("ctrl+k shift+b");
            AssertGot("# 題", CallOf(app));
        }
        finally { Programs.SearchPath = before; }
    }

    [TestMethod]
    [DataRow(Previewer.Stays)]
    [DataRow(Previewer.SkipsInput | Previewer.Stays)]
    public void A_command_in_the_foreground_does_not_block_editing_and_ends_with_tue(Previewer previewer)
    {
        int first, second;
        using (var app = With(previewer, ["-"], ("a.md", LongText)))
        {
            app.Open("a.md");
            app.Press("ctrl+k shift+b");
            first = CallOf(app).ProcessId;
            app.Type("続き");
            app.Press("ctrl+s", "ctrl+k shift+b");
            Assert.StartsWith("続き長い", app.Read("a.md"));
            second = CallOf(app).ProcessId;
            Assert.IsTrue(IsRunning(first) && IsRunning(second));
        }
        Assert.IsTrue(SpinWait.SpinUntil(() => !IsRunning(first) && !IsRunning(second), TimeSpan.FromSeconds(15)));
    }

    [TestMethod]
    public void The_default_command_is_tmv()
        => CollectionAssert.AreEqual(new[] { "tmv", "-", "--stdin-filepath=${file}" }, new AppSettings().Markdown.PreviewCommand);

    static bool IsRunning(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch (ArgumentException) { return false; }
    }
}
