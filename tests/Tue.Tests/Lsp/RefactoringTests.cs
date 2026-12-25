using Tue.App;
using Tue.Lsp;
using Tue.Text;

namespace Tue.Tests.Lsp;

[TestClass]
public class RefactoringTests
{
    static string Edit(int line, int start, int end, string text, int? endLine = null) => $$"""{ "range": { "start": { "line": {{line}}, "character": {{start}} }, "end": { "line": {{endLine ?? line}}, "character": {{end}} } }, "newText": "{{text}}" }""";
    static string Changes(params (string File, string[] Edits)[] files) => $"\"changes\": {{ {string.Join(",", files.Select(file => $"\"$root/{file.File}\": [{string.Join(",", file.Edits)}]"))} }}";
    static string Renames(params (string File, string[] Edits)[] files) => $"\"textDocument/rename\": {{ {Changes(files)} }}";

    static void Rename(LspApp lsp, string to)
    {
        lsp.App.Press("f2");
        Assert.IsInstanceOfType<InputBox>(lsp.App.Workbench.Focused);
        lsp.App.Type(to);
        lsp.App.Press("enter");
    }

    static void WaitFor(LspApp lsp, string text) => lsp.App.WaitFor(() => lsp.App.Screen.Contains(text), text);

    [TestMethod]
    public void Rename_changes_open_and_closed_files_and_keeps_their_form()
    {
        using var lsp = new LspApp(Renames(("a.fk", [Edit(0, 3, 5, "新しい")]), ("dir%20x/%E6%97%A5.fk", [Edit(1, 5, 7, "新しい"), Edit(0, 0, 2, "新しい")]), ("sjis.fk", [Edit(0, 3, 5, "新しい")])),
            files: [("a.fk", "𠮟 名前\r\nx\r\n"), ("dir x/日.fk", "\ufeff名前\r\n𠮟👍 名前\r\n"), ("sjis.fk", "")]);
        lsp.App.WriteSjis("sjis.fk", "日本 名前\r\n");
        lsp.Open("sjis.fk");
        lsp.Open("a.fk");
        lsp.App.Press("right", "right");
        Rename(lsp, "新しい");
        WaitFor(lsp, "開いていない 1 個のファイル");
        Assert.AreEqual("\ufeff名前\r\n𠮟👍 名前\r\n", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(lsp.App.PathOf("dir x/日.fk"))));
        lsp.App.Press("enter");
        WaitFor(lsp, "4 か所を変更しました (3 個のファイル)");
        Assert.AreEqual("𠮟 新しい\nx\n", lsp.App.Text);
        Assert.AreEqual("新しい", (string?)lsp.Got("textDocument/rename").Single()["params"]!["newName"]);
        Assert.AreEqual("\ufeff新しい\r\n𠮟👍 新しい\r\n", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(lsp.App.PathOf("dir x/日.fk"))));
        lsp.WaitForMessage("workspace/didChangeWatchedFiles");
        Assert.EndsWith("%E6%97%A5.fk", (string)lsp.Got("workspace/didChangeWatchedFiles").Single()["params"]!["changes"]![0]!["uri"]!);
        lsp.App.Press("ctrl+s", "ctrl+z");
        Assert.AreEqual("𠮟 名前\nx\n", lsp.App.Text);
        lsp.App.Open("sjis.fk");
        Assert.AreEqual("日本 新しい\n", lsp.App.Text);
        lsp.App.Press("ctrl+s");
        CollectionAssert.AreEqual(TestApp.Sjis("日本 新しい\r\n"), File.ReadAllBytes(lsp.App.PathOf("sjis.fk")));
    }

    [TestMethod]
    [DataRow("sjis", "Shift_JIS なので")]
    [DataRow("overlap", "重なっています")]
    [DataRow("outside", "本文の外")]
    [DataRow("half", "文字の途中")]
    [DataRow("missing", "gone.fk がありません")]
    [DataRow("create", "作成、移動、削除")]
    [DataRow("cancel", "a.fk")]
    public void A_rename_that_cannot_be_done_completely_changes_nothing(string how, string message)
    {
        string[] edits = how switch { "overlap" => [Edit(0, 0, 2, "y"), Edit(0, 1, 3, "y")], "outside" => [Edit(9, 0, 1, "y")], "half" => [Edit(1, 1, 2, "y")], _ => [Edit(0, 0, 3, "y")] };
        var script = how == "create"
            ? """ "textDocument/rename": { "documentChanges": [{ "textDocument": { "uri": "$uri", "version": 1 }, "edits": [] }, { "kind": "create", "uri": "$root/c.fk" }] } """
            : Renames(("a.fk", [Edit(0, 0, 3, "y")]), ("b.fk", edits), (how == "sjis" ? "sjis.fk" : how == "missing" ? "gone.fk" : "c.fk", [Edit(0, 0, 3, "y")]));
        using var lsp = new LspApp(script, files: [("a.fk", "foo"), ("b.fk", "foo\n𠮟"), ("c.fk", "foo")]);
        lsp.App.WriteSjis("sjis.fk", "foo 日本");
        lsp.Open("a.fk");
        Rename(lsp, "y");
        WaitFor(lsp, message);
        if (how == "cancel") { WaitFor(lsp, "元に戻せません"); lsp.App.Press("escape"); }
        else Assert.DoesNotContain("元に戻せません", lsp.App.Screen);
        lsp.Idle();
        Assert.AreEqual("foo", lsp.App.Text);
        Assert.AreEqual("foo\n𠮟", lsp.App.Read("b.fk"));
        Assert.AreEqual("foo", lsp.App.Read("c.fk"));
        CollectionAssert.AreEqual(TestApp.Sjis("foo 日本"), File.ReadAllBytes(lsp.App.PathOf("sjis.fk")));
    }

    [TestMethod]
    public void A_file_that_cannot_be_written_stops_the_rename_before_it_starts()
    {
        using var lsp = new LspApp(Renames(("a.fk", [Edit(0, 0, 3, "y")]), ("b.fk", [Edit(0, 0, 3, "y")]), ("c.fk", [Edit(0, 0, 3, "y")])), files: [("a.fk", "foo"), ("b.fk", "foo"), ("c.fk", "foo")]);
        var locked = new FileInfo(lsp.App.PathOf("c.fk"));
        lsp.Open("a.fk");
        Rename(lsp, "y");
        WaitFor(lsp, "元に戻せません");
        locked.IsReadOnly = true;
        lsp.App.Press("enter");
        // Root may write to every file.
        if (OperatingSystem.IsWindows() || Environment.UserName != "root")
        {
            WaitFor(lsp, "書き込み禁止");
            Assert.AreEqual("foo", lsp.App.Text);
            Assert.AreEqual("foo", lsp.App.Read("b.fk"));
        }
        locked.IsReadOnly = false;
    }

    [TestMethod]
    public void A_late_rename_does_not_touch_a_text_that_changed()
    {
        using var lsp = new LspApp($"\"textDocument/rename\": {{ \"#wait\": \"go\", \"then\": {{ {Changes(("a.fk", [Edit(0, 0, 3, "y")]))} }} }}", files: ("a.fk", "foo"));
        lsp.Open("a.fk");
        Rename(lsp, "y");
        lsp.App.Type("1");
        lsp.App.Write(".server/go", "");
        WaitFor(lsp, "その間に変更されたファイルがある");
        Assert.AreEqual("1foo", lsp.App.Text);
    }

    [TestMethod]
    public void A_file_with_unsaved_changes_that_the_server_does_not_know_stops_the_rename()
    {
        using var lsp = new LspApp(Renames(("a.fk", [Edit(0, 0, 3, "y")]), ("b.txt", [Edit(0, 0, 3, "y")])), files: [("a.fk", "foo"), ("b.txt", "foo")]);
        lsp.App.Open("b.txt");
        lsp.App.Type("1");
        lsp.Open("a.fk");
        Rename(lsp, "y");
        WaitFor(lsp, "その間に変更されたファイルがある");
        Assert.AreEqual("foo", lsp.App.Text);
    }

    [TestMethod]
    public void A_file_that_cannot_be_put_back_is_named_and_does_not_stop_the_others()
    {
        using var app = new TestApp(("a.txt", "new\n"), ("b.txt", "new\n"), ("folder/c.txt", ""));
        Refactoring.ClosedFile File(string path) => new(app.PathOf(path), null, TextFormat.Default, ["old", ""], []);
        var error = Refactoring.Undo([File("a.txt"), File("folder"), File("b.txt")], new IOException("ディスクが一杯です"));
        Assert.AreEqual($"ディスクが一杯です 元に戻せなかったファイル: {app.PathOf("folder")}", error.Message);
        Assert.AreEqual("old\nold\n", app.Read("a.txt") + app.Read("b.txt"));
    }

    [TestMethod]
    public void Rename_needs_a_name_under_the_caret()
    {
        using var lsp = new LspApp(files: ("a.fk", "( )"));
        lsp.Open("a.fk");
        lsp.App.Press("f2");
        Assert.Contains("名前の上にカーソル", lsp.App.Screen);
    }

    [TestMethod]
    public void Format_is_one_step_and_the_caret_stays_at_its_text()
    {
        using var lsp = new LspApp($"\"textDocument/formatting\": [{Edit(0, 1, 3, " ")}, {Edit(1, 0, 0, "    ")}, {Edit(3, 0, 0, "")}]", files: ("a.fk", "a   b\r\n𠮟👍 c\r\nd\r\n"));
        lsp.Open("a.fk");
        lsp.App.Press("down", "end", "shift+alt+f");
        WaitFor(lsp, "整形しました");
        Assert.AreEqual("a  b\n    𠮟👍 c\nd\n", lsp.App.Text);
        Assert.AreEqual(new Position(1, 10), lsp.App.Editor.Caret);
        Assert.AreEqual(4, (int?)lsp.Got("textDocument/formatting").Single()["params"]!["options"]!["tabSize"]);
        lsp.App.Press("ctrl+z");
        Assert.AreEqual("a   b\n𠮟👍 c\nd\n", lsp.App.Text);
        Assert.AreEqual(new Position(1, 6), lsp.App.Editor.Caret);
    }

    [TestMethod]
    public void Only_the_selected_lines_are_formatted()
    {
        using var lsp = new LspApp($"\"textDocument/rangeFormatting\": [{Edit(1, 0, 2, " ")}]", files: ("a.fk", "  a\n  𠮟 b\n  c"));
        lsp.Open("a.fk");
        lsp.App.Press("down", "shift+down", "ctrl+k ctrl+f");
        WaitFor(lsp, "整形しました");
        Assert.AreEqual("  a\n 𠮟 b\n  c", lsp.App.Text);
        lsp.App.Press("escape", "home", "home", "up", "ctrl+k ctrl+f");
        lsp.WaitForMessage("textDocument/rangeFormatting", 2);
        var ranges = lsp.Got("textDocument/rangeFormatting").Select(message => message["params"]!["range"]!.ToJsonString()).ToArray();
        Assert.AreEqual("""{"start":{"line":1,"character":0},"end":{"line":2,"character":0}}""", ranges[0]);
        Assert.AreEqual("""{"start":{"line":1,"character":0},"end":{"line":1,"character":5}}""", ranges[1], "Without a selection it is the line of the caret.");
    }

    [TestMethod]
    public void The_caret_stays_in_its_line_when_the_server_replaces_the_whole_text()
    {
        using var lsp = new LspApp($"\"textDocument/formatting\": [{Edit(0, 0, 0, "new\\na\\n  b = 1\\nc\\n", endLine: 4)}]", files: ("a.fk", "a\nb=1\nc\n\n"));
        lsp.Open("a.fk");
        lsp.App.Press("down", "right", "shift+alt+f");
        WaitFor(lsp, "整形しました");
        Assert.AreEqual("new\na\n  b = 1\nc\n", lsp.App.Text);
        Assert.AreEqual(new Position(2, 1), lsp.App.Editor.Caret);
        lsp.App.Press("ctrl+z");
        Assert.AreEqual("a\nb=1\nc\n\n", lsp.App.Text);
    }

    [TestMethod]
    public void A_late_format_does_not_touch_a_text_that_changed()
    {
        using var lsp = new LspApp($"\"textDocument/formatting\": {{ \"#wait\": \"go\", \"then\": [{Edit(0, 0, 3, "bar")}] }}", files: ("a.fk", "foo"));
        lsp.Open("a.fk");
        lsp.App.Press("shift+alt+f");
        lsp.App.Type("1");
        lsp.App.Write(".server/go", "");
        WaitFor(lsp, "整形しませんでした");
        Assert.AreEqual("1foo", lsp.App.Text);
    }

    [TestMethod]
    public void Restarting_gives_the_file_to_a_new_server()
    {
        using var lsp = new LspApp("\"#exitOn\": \"textDocument/hover\"", files: ("a.fk", "foo"));
        lsp.Open("a.fk");
        lsp.App.Type("1");
        lsp.App.Press("ctrl+k i");
        WaitFor(lsp, "(LSP エラー)");
        lsp.App.Press("f1");
        lsp.App.Type("lsp.restart");
        lsp.App.Press("enter");
        lsp.WaitForMessage("textDocument/didOpen", 2);
        WaitFor(lsp, "(LSP)");
        Assert.AreEqual("1foo", lsp.TextAtServer);
    }
}
