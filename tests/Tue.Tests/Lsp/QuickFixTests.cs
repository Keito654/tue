using Tue.App;

namespace Tue.Tests.Lsp;

[TestClass]
public class QuickFixTests
{
    static string Edit(int line, int start, int end, string text) => $$"""{ "range": { "start": { "line": {{line}}, "character": {{start}} }, "end": { "line": {{line}}, "character": {{end}} } }, "newText": "{{text}}" }""";
    static string Changes(string file, params string[] edits) => $$"""{ "changes": { "{{file}}": [{{string.Join(",", edits)}}] } }""";
    static string Actions(params string[] actions) => $"\"textDocument/codeAction\": [{string.Join(",", actions)}]";

    static LspApp Start(string answers, string text = "foo", params (string Path, string Text)[] others)
    {
        var lsp = new LspApp(answers, files: [("a.fk", text), .. others]);
        lsp.Open("a.fk");
        return lsp;
    }

    static void WaitFor(LspApp lsp, string text) => lsp.App.WaitFor(() => lsp.App.Screen.Contains(text), text);

    static void Choose(LspApp lsp, string title)
    {
        lsp.App.Press("ctrl+k .");
        WaitFor(lsp, title);
        lsp.App.Type(title);
        lsp.App.Press("enter");
    }

    [TestMethod]
    public void A_fix_is_chosen_from_a_list_and_edits_the_text_in_one_step()
    {
        using var lsp = Start(Actions(
            $$"""{ "title": "'foo' を 'bar' に直す", "kind": "quickfix", "edit": {{Changes("$uri", Edit(1, 3, 6, "bar"), Edit(0, 0, 0, "use x\\n"))}} }""",
            """{ "title": "使えないもの", "disabled": { "reason": "no" }, "edit": {} }""") + """
            , "#notify": { "textDocument/publishDiagnostics": { "uri": "$uri", "diagnostics": [
                { "range": { "start": { "line": 1, "character": 3 }, "end": { "line": 1, "character": 6 } }, "message": "bad name", "code": "E1", "data": { "id": 7 } },
                { "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 1 } }, "message": "elsewhere" }] } }
            """, "x\n𠮟 foo");
        WaitFor(lsp, "エラー 2");
        lsp.App.Press("down", "end", "ctrl+k .");
        WaitFor(lsp, "クイックフィックス");
        WaitFor(lsp, "'foo' を 'bar' に直す");
        Assert.DoesNotContain("使えないもの", lsp.App.Screen);
        var question = lsp.Got("textDocument/codeAction").Single()["params"]!;
        Assert.AreEqual("""{"line":1,"character":6}""", question["range"]!["start"]!.ToJsonString());
        var problem = question["context"]!["diagnostics"]!.AsArray().Single()!;
        Assert.AreEqual(("E1", 7), ((string?)problem["code"], (int?)problem["data"]!["id"]), "The server finds its own notes again.");
        lsp.App.Press("enter");
        WaitFor(lsp, "2 か所を変更しました");
        Assert.AreEqual("use x\nx\n𠮟 bar", lsp.App.Text);
        lsp.App.Press("ctrl+z");
        Assert.AreEqual("x\n𠮟 foo", lsp.App.Text);
    }

    [TestMethod]
    public void An_action_can_get_its_edit_later()
    {
        using var lsp = Start($$"""
            {{Actions("""{ "title": "Extract", "data": 5 }""")}}, "codeAction/resolve": { "title": "Extract", "edit": {{Changes("$root/a.fk", Edit(0, 0, 3, "bar"))}} }
            """);
        Choose(lsp, "Extract");
        lsp.App.WaitFor(() => lsp.App.Text == "bar", "the edit");
        Assert.AreEqual(5, (int?)lsp.Got("codeAction/resolve").Single()["params"]!["data"]);
    }

    [TestMethod]
    [DataRow("{ \"title\": \"Fix\", \"edit\": EDIT }", "barfoo", DisplayName = "the edit")]
    [DataRow("{ \"#error\": \"no\" }", "foo", DisplayName = "an error")]
    public void An_action_with_a_command_can_get_its_edit_later_too(string answer, string text)
    {
        using var lsp = Start($$"""
            {{Actions("""{ "title": "Fix", "data": 5, "command": { "title": "", "command": "after" } }""")}}, "codeAction/resolve": {{answer.Replace("EDIT", Changes("$root/a.fk", Edit(0, 0, 0, "bar")))}}
            """);
        Choose(lsp, "Fix");
        lsp.WaitForMessage("workspace/executeCommand");
        Assert.AreEqual("after", (string?)lsp.Got("workspace/executeCommand").Single()["params"]!["command"]);
        Assert.AreEqual(text, lsp.TextAtServer);
    }

    [TestMethod]
    [DataRow("""{ "title": "Fix", "command": "fix", "arguments": [1, "$uri"] }""", 0)]
    [DataRow("""{ "title": "Fix", "command": { "title": "Fix", "command": "fix", "arguments": [1, "$uri"] } }""", 1)]
    public void A_command_makes_its_edits_through_the_editor(string action, int resolved)
    {
        using var lsp = Start($$"""
            {{Actions(action)}}, "workspace/executeCommand": { "#apply": {{Changes("$root/a.fk", Edit(0, 0, 3, "bar"))}}, "then": { "#apply": {{Changes("$root/a.fk", Edit(0, 3, 3, "!"))}}, "then": null } }
            """);
        Choose(lsp, "Fix");
        lsp.App.WaitFor(() => lsp.App.Text == "bar!", "both edits");
        lsp.WaitForMessage("workspace/executeCommand");
        var question = lsp.Got("workspace/executeCommand").Single()["params"]!;
        Assert.AreEqual(("fix", 1), ((string?)question["command"], (int?)question["arguments"]![0]));
        lsp.App.WaitFor(() => Answers(lsp).Length == 2, "both answers");
        CollectionAssert.AreEqual(new[] { true, true }, Answers(lsp));
        Assert.AreEqual("bar!", lsp.TextAtServer);
        Assert.HasCount(resolved, lsp.Got("codeAction/resolve"), "The protocol has this question for an action, not for a command alone.");
    }

    static bool[] Answers(LspApp lsp) => [.. lsp.Log.Where(message => message["id"]?.ToString() == "apply").Select(message => (bool)message["result"]!["applied"]!)];

    [TestMethod]
    public void The_edit_of_an_action_comes_before_its_command()
    {
        using var lsp = Start($$"""{{Actions($$"""{ "title": "Both", "edit": {{Changes("$uri", Edit(0, 0, 0, "x"))}}, "command": { "title": "", "command": "after" } }""")}}""");
        Choose(lsp, "Both");
        lsp.WaitForMessage("workspace/executeCommand");
        Assert.AreEqual("xfoo", lsp.TextAtServer);
        WaitFor(lsp, "実行しました: Both");
    }

    [TestMethod]
    public void A_server_cannot_edit_unless_the_user_runs_one_of_its_actions()
    {
        using var lsp = Start($$"""
            {{Actions("""{ "title": "Fix", "command": "fix" }""")}}, "textDocument/hover": { "#apply": {{Changes("$root/a.fk", Edit(0, 0, 3, "bar"))}}, "then": { "contents": "hello" } }
            """);
        lsp.App.Press("ctrl+k i");
        WaitFor(lsp, "hello");
        lsp.App.Press("escape");
        Choose(lsp, "Fix");
        WaitFor(lsp, "実行しました: Fix");
        lsp.App.Press("ctrl+k i");
        WaitFor(lsp, "hello");
        Assert.AreEqual("foo", lsp.App.Text);
        CollectionAssert.AreEqual(new[] { false, false }, Answers(lsp));
    }

    [TestMethod]
    [DataRow("escape", false)]
    [DataRow("enter", false)]
    [DataRow("r", true)]
    public void Files_that_are_not_open_change_only_after_a_question(string key, bool changes)
    {
        using var lsp = Start($$"""
            {{Actions("""{ "title": "Fix", "command": "fix" }""")}}, "workspace/executeCommand": { "#apply": {{Changes("$root/b.fk", Edit(0, 0, 3, "bar"))}}, "then": null }
            """, others: ("b.fk", "foo"));
        Choose(lsp, "Fix");
        WaitFor(lsp, "「Fix」を実行します");
        Assert.Contains("開いていない 1 個のファイル", lsp.App.Screen);
        Assert.AreEqual("foo", lsp.App.Read("b.fk"));
        lsp.App.Press(key);
        lsp.App.WaitFor(() => Answers(lsp).Length == 1, "the answer");
        Assert.AreEqual(changes, Answers(lsp)[0]);
        Assert.AreEqual(changes ? "bar" : "foo", lsp.App.Read("b.fk"));
    }

    [TestMethod]
    public void A_text_that_changed_meanwhile_stays_as_it_is()
    {
        using var lsp = Start($$"""
            {{Actions("""{ "title": "Fix", "command": "fix" }""")}}, "workspace/executeCommand": { "#wait": "go", "then": { "#apply": {{Changes("$root/a.fk", Edit(0, 0, 3, "bar"))}}, "then": null } }
            """);
        Choose(lsp, "Fix");
        lsp.WaitForMessage("workspace/executeCommand");
        lsp.App.Type("1");
        lsp.App.Write(".server/go", "");
        lsp.App.WaitFor(() => Answers(lsp).Length == 1, "the answer");
        Assert.IsFalse(Answers(lsp)[0]);
        for (var i = 0; i < 40; i++) { lsp.App.Tick(); Thread.Sleep(5); }
        Assert.Contains("その間に変更されたファイルがある", lsp.App.Screen, "The end of the command does not hide why nothing changed.");
        Assert.AreEqual("1foo", lsp.App.Text);
    }

    [TestMethod]
    public void An_edit_that_cannot_be_made_is_told()
    {
        const string create = """{ "documentChanges": [{ "kind": "create", "uri": "$root/c.fk" }] }""";
        using var lsp = Start($$"""
            {{Actions($$"""{ "title": "New file", "edit": {{create}} }""", """{ "title": "Command", "command": "fix" }""")}}, "workspace/executeCommand": { "#apply": {{create}}, "then": null }
            """);
        foreach (var title in (string[])["New file", "Command"])
        {
            Choose(lsp, title);
            WaitFor(lsp, "作成、移動、削除をともなう変更には対応していません");
            lsp.App.Workbench.Info("");
            lsp.App.Tick();
        }
        Assert.IsFalse(File.Exists(lsp.App.PathOf("c.fk")));
    }

    [TestMethod]
    public void An_edit_without_a_text_is_told_and_changes_nothing()
    {
        using var lsp = Start(Actions($$"""{ "title": "Fix", "edit": {{Changes("$uri", Edit(0, 0, 3, "bar").Replace("\"bar\"", "null"))}} }"""));
        Choose(lsp, "Fix");
        WaitFor(lsp, "言語サーバーの答えに newText がありません");
        Assert.AreEqual("foo", lsp.App.Text);
    }

    [TestMethod]
    public void Nothing_to_do_is_told()
    {
        using var lsp = Start("\"textDocument/codeAction\": null");
        lsp.App.Press("ctrl+k .");
        WaitFor(lsp, "使えるクイックフィックスはありません");
    }
}
