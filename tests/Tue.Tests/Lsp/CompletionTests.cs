using Tue.App;
using Tue.Text;

namespace Tue.Tests.Lsp;

[TestClass]
public class CompletionTests
{
    const string Items = """
        "textDocument/completion": [
            { "label": "pop", "sortText": "3" }, { "label": "print", "kind": 3, "detail": "str -> None", "sortText": "2" }, { "label": "Path", "kind": 7, "sortText": "1", "labelDetails": { "description": "pathlib" } },
            { "label": "spin", "kind": 6, "sortText": "0" }, { "label": "other", "sortText": "3" }]
        """;

    static LspApp Start(string answers = Items, string text = "", string capabilities = LspApp.AllFeatures)
    {
        var lsp = new LspApp(answers, capabilities, files: ("a.fk", text));
        lsp.Open("a.fk");
        return lsp;
    }

    static void WaitForList(LspApp lsp, string label) => lsp.App.WaitFor(() => lsp.App.Screen.Contains(label), "the list");

    static void WaitForServer(LspApp lsp)
    {
        lsp.WaitForMessage("textDocument/completion");
        for (var i = 0; i < 20; i++) { lsp.App.Tick(); Thread.Sleep(5); }
    }

    [TestMethod]
    public void Typing_a_word_opens_the_list_and_filters_it()
    {
        using var lsp = Start();
        lsp.App.Type("p");
        WaitForList(lsp, "print");
        Assert.IsTrue(lsp.App.Find("print").Y < lsp.App.Find("pop").Y);
        Assert.IsTrue(lsp.App.Find("pop").Y < lsp.App.Find("Path").Y);
        Assert.IsTrue(lsp.App.Find("Path").Y < lsp.App.Find("spin").Y);
        Assert.Contains("╭─────────────────────╮", lsp.App.Screen);
        Assert.Contains("│ ■ print str -> None │", lsp.App.Screen);
        Assert.Contains("│ ■ spin         変数 │", lsp.App.Screen, "The kind shows where the server tells nothing else.");
        var (x, y) = lsp.App.Find("■ print");
        Assert.IsTrue(lsp.App.Driver.Screen[x, y].Style.TryGetForeground(out var color) && color == Palette.SyntaxFunction);
        Assert.Contains("pathlib", lsp.App.Screen);
        Assert.DoesNotContain("other", lsp.App.Screen);
        lsp.App.Type("a");
        Assert.DoesNotContain("print", lsp.App.Screen);
        lsp.App.Press("backspace");
        Assert.Contains("print", lsp.App.Screen);
        lsp.App.Type("ri");
        lsp.App.Press("enter");
        Assert.AreEqual("print", lsp.App.Text);
        Assert.AreEqual(new Position(0, 5), lsp.App.Editor.Caret);
        Assert.HasCount(1, lsp.Got("textDocument/completion"));
        lsp.App.Press("ctrl+z");
        Assert.AreEqual("pri", lsp.App.Text);
    }

    [TestMethod]
    public void Every_caret_takes_the_item()
    {
        using var lsp = Start(text: "\nx\n");
        lsp.App.Press("ctrl+alt+down", "ctrl+alt+down");
        lsp.App.Type("p");
        WaitForList(lsp, "print");
        lsp.App.Type("ri");
        lsp.App.Press("enter");
        Assert.AreEqual("print\nprintx\nprint", lsp.App.Text);
        lsp.App.Press("ctrl+z");
        Assert.AreEqual("pri\nprix\npri", lsp.App.Text);
    }

    [TestMethod]
    [DataRow("ctrl+space")]
    [DataRow("ctrl+k space")]
    public void The_command_opens_the_list_anywhere(string key)
    {
        using var lsp = Start(text: "𠮟👍 ");
        lsp.App.Press("end", key);
        WaitForList(lsp, "spin");
        Assert.AreEqual(5, (int?)lsp.Got("textDocument/completion").Single()["params"]!["position"]!["character"]);
        lsp.App.Press("down", "down", "tab");
        Assert.AreEqual("𠮟👍 print", lsp.App.Text);
        lsp.App.Press("enter");
        Assert.AreEqual("𠮟👍 print\n", lsp.App.Text);
    }

    [TestMethod]
    public void The_mouse_chooses_and_scrolls()
    {
        using var lsp = Start("\"textDocument/completion\": [" + string.Join(",", Enumerable.Range(100, 40).Select(i => $$"""{ "label": "x{{i}}" }""")) + "]");
        lsp.App.Type("x");
        WaitForList(lsp, "x100");
        var (x, y) = lsp.App.Find("x101");
        lsp.App.Driver.Wheel(x, y, -1);
        lsp.App.Tick();
        Assert.DoesNotContain("x101", lsp.App.Screen);
        lsp.App.ClickOn("x105");
        Assert.AreEqual("x105", lsp.App.Text);
        lsp.App.Type("y");
        Assert.AreEqual("x105y", lsp.App.Text);
    }

    [TestMethod]
    public void Escape_closes_the_list_for_this_word_only()
    {
        using var lsp = Start();
        lsp.App.Type("p");
        WaitForList(lsp, "print");
        lsp.App.Press("escape");
        lsp.App.Type("r");
        WaitForServer(lsp);
        Assert.DoesNotContain("print", lsp.App.Screen);
        lsp.App.Type(" p");
        WaitForList(lsp, "print");
    }

    [TestMethod]
    public void Enter_after_a_complete_word_is_a_new_line()
    {
        using var lsp = Start();
        lsp.App.Type("print");
        WaitForServer(lsp);
        WaitForList(lsp, "str -> None");
        lsp.App.Press("enter");
        Assert.AreEqual("print\n", lsp.App.Text);
        Assert.DoesNotContain("str -> None", lsp.App.Screen);
    }

    [TestMethod]
    public void Pasting_moving_and_undo_open_no_list()
    {
        using var lsp = Start(text: "p q");
        lsp.App.Type("\e[200~p\e[201~");
        lsp.App.Press("right", "left", "backspace", "ctrl+z", "ctrl+y");
        for (var i = 0; i < 40; i++) { lsp.App.Tick(); Thread.Sleep(5); }
        Assert.HasCount(0, lsp.Got("textDocument/completion"));
    }

    [TestMethod]
    public void A_trigger_character_asks_and_the_range_of_the_server_is_replaced()
    {
        using var lsp = Start("""
            "textDocument/completion": { "isIncomplete": false, "items": [
                { "label": "Name", "filterText": ".Name", "textEdit": { "newText": "?.Name", "insert": { "start": { "line": 0, "character": 1 }, "end": { "line": 0, "character": 2 } }, "replace": { "start": { "line": 0, "character": 1 }, "end": { "line": 0, "character": 5 } } } },
                { "label": "snippet", "insertTextFormat": 2, "insertText": "x($1)" }] }
            """, "a = 1");
        lsp.App.Press("right");
        lsp.App.Type(".");
        WaitForList(lsp, "Name");
        Assert.AreEqual(".", (string?)lsp.Got("textDocument/completion").Single()["params"]!["context"]!["triggerCharacter"]);
        Assert.DoesNotContain("snippet", lsp.App.Screen);
        lsp.App.Type("na");
        lsp.App.Press("enter");
        Assert.AreEqual("a?.Name = 1", lsp.App.Text);
        lsp.App.Press("ctrl+z");
        Assert.AreEqual("a.na = 1", lsp.App.Text);
    }

    [TestMethod]
    public void An_import_follows_when_the_server_knows_it_and_the_user_types_on()
    {
        using var lsp = Start("""
            "textDocument/completion": [{ "label": "Path" }],
            "completionItem/resolve": { "#wait": "go", "then": { "label": "Path", "additionalTextEdits": [{ "range": { "start": { "line": 1, "character": 0 }, "end": { "line": 1, "character": 0 } }, "newText": "import Path\n" }] } }
            """, "# 日本\n\n", LspApp.AllFeatures.Replace("[\".\"]", "[\".\"], \"resolveProvider\": true"));
        lsp.App.Press("down", "down");
        lsp.App.Type("Pa");
        WaitForList(lsp, "Path");
        lsp.App.Press("tab");
        lsp.App.Press("up", "enter", "down");
        lsp.App.Type("()");
        Assert.AreEqual("# 日本\n\n\n()Path", lsp.App.Text);
        lsp.App.Write(".server/go", "");
        lsp.App.WaitFor(() => lsp.App.Text.Contains("import"), "the import");
        Assert.AreEqual("# 日本\nimport Path\n\n\n()Path", lsp.App.Text);
        Assert.AreEqual(new Position(4, 2), lsp.App.Editor.Caret);
        lsp.App.Press("ctrl+z");
        Assert.AreEqual("# 日本\n\n\n()Path", lsp.App.Text);
        lsp.App.WaitFor(() => lsp.TextAtServer == lsp.App.Text, "the edits");
    }

    [TestMethod]
    public void An_incomplete_list_is_asked_for_again()
    {
        using var lsp = Start("""
            "textDocument/completion": { "isIncomplete": true, "items": [{ "label": "print" }] }
            """);
        lsp.App.Type("p");
        WaitForList(lsp, "print");
        lsp.App.Type("r");
        lsp.WaitForMessage("textDocument/completion", 2);
        Assert.Contains("print", lsp.App.Screen);
    }

    [TestMethod]
    [DataRow(" ")]
    [DataRow("\e[H")]
    [DataRow("\r")]
    public void A_late_list_does_not_open_when_the_word_is_over(string input)
    {
        using var lsp = Start("\"textDocument/completion\": { \"#wait\": \"go\", \"then\": [{ \"label\": \"print\" }] }");
        lsp.App.Type("p");
        lsp.App.Type(input);
        lsp.App.Write(".server/go", "");
        WaitForServer(lsp);
        Assert.DoesNotContain("print", lsp.App.Screen);
    }

    [TestMethod]
    public void A_late_list_fits_what_was_typed_meanwhile()
    {
        using var lsp = Start("\"textDocument/completion\": { \"#wait\": \"go\", \"then\": [{ \"label\": \"print\" }, { \"label\": \"pass\" }] }", " end");
        lsp.App.Type("p");
        lsp.App.Type("r");
        lsp.App.Write(".server/go", "");
        WaitForList(lsp, "print");
        Assert.DoesNotContain("pass", lsp.App.Screen);
        lsp.App.Press("enter");
        Assert.AreEqual("print end", lsp.App.Text);
    }

    [TestMethod]
    public void Errors_are_shown_only_after_the_command()
    {
        using var lsp = Start("\"textDocument/completion\": { \"#error\": \"broken\" }");
        lsp.App.Type("p");
        WaitForServer(lsp);
        Assert.DoesNotContain("broken", lsp.App.Screen);
        lsp.App.Press("ctrl+space");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("broken"), "the error");
        Assert.AreEqual("p", lsp.App.Text);
    }

    [TestMethod]
    public void The_list_closes_when_the_focus_leaves()
    {
        using var lsp = Start();
        lsp.App.Type("p");
        WaitForList(lsp, "print");
        lsp.App.Press("ctrl+f");
        Assert.DoesNotContain("print", lsp.App.Screen);
        lsp.App.Press("escape");
        Assert.DoesNotContain("print", lsp.App.Screen);
        lsp.App.Press("enter");
        Assert.AreEqual("p\n", lsp.App.Text);
    }

    [TestMethod]
    public void The_list_stays_inside_of_the_editor()
    {
        using var lsp = Start(text: new string(' ', 85));
        lsp.App.Resize(62, 15);
        lsp.App.Press("end");
        lsp.App.Type("p");
        WaitForList(lsp, "print");
        Assert.Contains("変数", lsp.App.Screen);
        lsp.App.Resize(60, 4);
        lsp.App.Resize(60, 30);
        lsp.App.Type("r");
        Assert.AreEqual(new string(' ', 85) + "pr", lsp.App.Text);
    }
}
