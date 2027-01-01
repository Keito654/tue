using Tue.Text;

namespace Tue.Tests.Lsp;

[TestClass]
public class CaretCommandTests
{
    static string Place(string uri, int line, int start, int end) => $$"""{ "uri": "{{uri}}", "range": { "start": { "line": {{line}}, "character": {{start}} }, "end": { "line": {{line}}, "character": {{end}} } } }""";

    [TestMethod]
    [DataRow("f12", "definition")]
    [DataRow("ctrl+f12", "implementation")]
    [DataRow("ctrl+k shift+d", "typeDefinition")]
    public void A_jump_goes_to_the_place_and_back(string key, string feature)
    {
        using var lsp = new LspApp($"\"textDocument/{feature}\": [{Place("$root/dir%20x/%E6%97%A5.fk", 1, 5, 7)}]", files: [("a.fk", "𠮟👍 call"), ("dir x/日.fk", "one\n𠮟👍 two")]);
        lsp.Open("a.fk");
        lsp.App.Press("right", "right", "right", key);
        lsp.App.WaitFor(() => lsp.App.Text.StartsWith("one"), "the jump");
        Assert.AreEqual(new Position(1, 5), lsp.App.Editor.Caret);
        Assert.AreEqual(5, (int?)lsp.Got($"textDocument/{feature}").Single()["params"]!["position"]!["character"]);
        lsp.App.Press("alt+left");
        Assert.AreEqual("𠮟👍 call", lsp.App.Text);
        Assert.AreEqual(new Position(0, 5), lsp.App.Editor.Caret);
        lsp.App.Press("alt+left");
        Assert.Contains("戻る場所がありません", lsp.App.Screen);
    }

    [TestMethod]
    public void The_definition_opens_beside_the_text()
    {
        using var lsp = new LspApp($"\"textDocument/definition\": {Place("$root/b.fk", 1, 2, 5)}", files: [("a.fk", "foo here"), ("b.fk", "x\n  foo there")]);
        lsp.Open("a.fk");
        lsp.App.Press("ctrl+k f12");
        lsp.App.WaitFor(() => lsp.App.Workbench.Editors.Groups.Count == 2 && lsp.App.Text.StartsWith("x"), "the definition");
        Assert.AreEqual(new Position(1, 2), lsp.App.Editor.Caret);
        Assert.Contains("foo here", lsp.App.Screen);
        lsp.App.Press("alt+left");
        Assert.AreEqual("foo here", lsp.App.Text);
        Assert.AreEqual(lsp.App.Workbench.Editors.Groups[0], lsp.App.Workbench.Editors.Active);
        lsp.App.Press("ctrl+k f12");
        lsp.App.WaitFor(() => lsp.App.Text.StartsWith("x"), "the definition again");
        Assert.HasCount(2, lsp.App.Workbench.Editors.Groups, "The group on the right is used again.");
    }

    [TestMethod]
    public void A_definition_that_cannot_be_opened_makes_no_pane()
    {
        using var lsp = new LspApp($"\"textDocument/definition\": {Place("$root/b.bin", 1, 2, 5)}", files: [("a.fk", "foo here"), ("b.bin", "\0")]);
        lsp.Open("a.fk");
        lsp.App.Press("ctrl+k f12");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("b.bin"), "the error");
        Assert.HasCount(1, lsp.App.Workbench.Editors.Groups);
    }

    [TestMethod]
    public void The_way_back_leads_to_the_text_and_not_to_the_number_of_its_line()
    {
        using var lsp = new LspApp($"\"textDocument/definition\": {Place("$uri", 0, 0, 3)}", files: ("a.fk", "def\n\nuse"));
        lsp.Open("a.fk");
        lsp.App.Press("down", "down", "f12");
        lsp.App.WaitFor(() => lsp.App.Editor.Caret.Line == 0, "the jump");
        lsp.App.Press("enter", "alt+left");
        Assert.AreEqual(new Position(3, 0), lsp.App.Editor.Caret);
    }

    [TestMethod]
    public void References_are_listed_with_their_lines()
    {
        using var lsp = new LspApp($"\"textDocument/references\": [{Place("$root/b.fk", 1, 2, 5)}, {Place("$uri", 0, 0, 3)}, {Place("$root/gone.fk", 7, 0, 3)}]", files: [("a.fk", "foo here"), ("b.fk", "x\n  foo there")]);
        lsp.Open("a.fk");
        lsp.App.Press("shift+f12");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("参照 (3 件)"), "the list");
        Assert.Contains("a.fk:1  foo here", lsp.App.Screen);
        Assert.Contains("b.fk:2  foo there", lsp.App.Screen);
        Assert.Contains("gone.fk:8", lsp.App.Screen);
        lsp.App.Type("there");
        lsp.App.Press("enter");
        Assert.AreEqual("x\n  foo there", lsp.App.Text);
        Assert.AreEqual(new Position(1, 2), lsp.App.Editor.Caret);
        lsp.App.Press("alt+left");
        Assert.AreEqual("foo here", lsp.App.Text);

        lsp.App.Workbench.Commands["panel.references"].Run();
        lsp.App.Tick();
        CollectionAssert.AreEqual((string[])[" a.fk:1  foo here", " b.fk:2  foo there", " gone.fk:8"], lsp.App.RowsOf(lsp.App.Workbench.BottomPanels.Current!.View)[..3]);
        lsp.App.ClickOn("b.fk:2");
        Assert.AreEqual("x\n  foo there", lsp.App.Text);
        lsp.App.Press("alt+left");
        Assert.AreEqual("foo here", lsp.App.Text);

        lsp.App.Press("end");
        lsp.App.Workbench.Commands["panel.references"].Run();
        lsp.App.Press("enter");
        Assert.AreEqual("x\n  foo there", lsp.App.Text);
        lsp.App.Press("alt+left");
        Assert.AreEqual("foo here", lsp.App.Text);
        Assert.AreEqual(new Position(0, 8), lsp.App.Editor.Caret);
    }

    [TestMethod]
    public void Nothing_found_and_errors_are_told()
    {
        using var lsp = new LspApp("\"textDocument/implementation\": { \"#error\": \"no project\" }", files: ("a.fk", "x"));
        lsp.Open("a.fk");
        lsp.App.Press("f12");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("定義が見つかりませんでした"), "the message");
        lsp.App.Press("ctrl+f12");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("no project"), "the error");
    }

    [TestMethod]
    [DataRow("right")]
    [DataRow("x")]
    [DataRow("ctrl+f")]
    public void A_late_answer_does_not_move_a_user_who_went_on(string key)
    {
        using var lsp = new LspApp($"\"textDocument/definition\": {{ \"#wait\": \"go\", \"then\": {Place("$uri", 2, 0, 3)} }}", files: ("a.fk", "use\n\ndef"));
        lsp.Open("a.fk");
        lsp.App.Press("f12", key);
        lsp.WaitForMessage("textDocument/definition");
        lsp.App.Write(".server/go", "");
        lsp.App.Press("ctrl+k", "escape");
        for (var i = 0; i < 40; i++) { lsp.App.Tick(); Thread.Sleep(5); }
        Assert.AreEqual(0, lsp.App.Editor.Caret.Line);
    }

    [TestMethod]
    public void Hover_shows_the_problem_and_the_description_until_a_key()
    {
        using var lsp = new LspApp("""
            "textDocument/hover": { "contents": { "kind": "markdown", "value": "int foo\n\n説明です" } },
            "#notify": { "textDocument/publishDiagnostics": { "uri": "$uri", "diagnostics": [{ "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 3 } }, "message": "bad name", "source": "lint" }] } }
            """, files: ("a.fk", "foo bar"));
        lsp.Open("a.fk");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("エラー 1"), "the problem");
        lsp.App.Press("ctrl+k i");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("int foo"), "the description");
        Assert.Contains("bad name (lint)", lsp.App.Screen);
        Assert.Contains("説明です", lsp.App.Screen);
        Assert.AreEqual("default", lsp.App.PointerAt("説明です"));
        Assert.AreEqual((0, 0), (lsp.App.Editor.Caret.Line, lsp.App.Editor.Caret.Column));
        lsp.App.Press("escape");
        Assert.DoesNotContain("int foo", lsp.App.Screen);
        lsp.App.Press("ctrl+k i");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("int foo"), "the description again");
        lsp.App.Type("z");
        Assert.DoesNotContain("int foo", lsp.App.Screen);
        Assert.AreEqual("zfoo bar", lsp.App.Text);
    }

    [TestMethod]
    [DataRow(10, -2)]
    [DataRow(1, 2)]
    public void A_description_opens_above_the_word_where_there_is_room(int line, int distance)
    {
        using var lsp = new LspApp("\"textDocument/hover\": { \"contents\": { \"kind\": \"plaintext\", \"value\": \"about it\" } }", files: ("a.fk", string.Concat(Enumerable.Repeat("foo\n", 20))));
        lsp.Open("a.fk");
        lsp.App.Editor.GoTo(new(line, 0));
        lsp.App.Press("ctrl+k i");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("│ about it │"), "the description");
        Assert.AreEqual(lsp.App.Cursor!.Value.Y + distance, lsp.App.Find("about it").Y);
    }

    [TestMethod]
    public void A_long_description_scrolls_and_opens_above_the_last_line()
    {
        var text = string.Join("\\n", Enumerable.Range(1, 40).Select(i => $"row {i}."));
        using var lsp = new LspApp($"\"textDocument/hover\": {{ \"contents\": {{ \"kind\": \"plaintext\", \"value\": \"{text}\" }} }}", files: ("a.fk", new string('\n', 200) + "foo"));
        lsp.Open("a.fk");
        lsp.App.Press("ctrl+a", "right", "ctrl+k i");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("row 1."), "the description");
        Assert.IsTrue(lsp.App.Find("row 1.").Y < lsp.App.Find("foo").Y);
        lsp.App.Press("down");
        Assert.DoesNotContain("row 1.", lsp.App.Screen);
        lsp.App.Press("pagedown");
        Assert.Contains("row 13.", lsp.App.Screen);
        Assert.AreEqual(200, lsp.App.Editor.Caret.Line);
        lsp.App.Press("ctrl+f");
        Assert.DoesNotContain("row 13.", lsp.App.Screen);
    }

    [TestMethod]
    public void Without_a_server_the_command_says_so()
    {
        using var app = new TestApp(("a.zz", "x"));
        app.Open("a.zz");
        app.Press("f12");
        Assert.Contains("使える言語サーバーがありません", app.Screen);
    }

    [TestMethod]
    public void A_server_that_crashes_later_shows_as_an_error_and_can_be_asked_no_more()
    {
        using var lsp = new LspApp("\"#exitOn\": \"textDocument/definition\"", files: ("a.fk", "x"));
        lsp.Open("a.fk");
        lsp.App.Press("f12");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("(LSP エラー)"), "the failure");
        lsp.App.Press("f12");
        Assert.Contains("言語サーバーが止まっています", lsp.App.Screen);
        lsp.App.Type("y");
        Assert.AreEqual("yx", lsp.App.Text);
    }
}
