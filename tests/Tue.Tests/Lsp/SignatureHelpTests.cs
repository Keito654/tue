using Tue.App;
using XenoAtom.Terminal.UI;

namespace Tue.Tests.Lsp;

[TestClass]
public class SignatureHelpTests
{
    const string Label = "add(値: int, b: int) -> int";
    static string Answer(int parameter, string label = Label) => $$"""{ "signatures": [{ "label": "other()" }, { "label": "{{label}}", "parameters": [{ "label": [4, 10] }, { "label": "b: int" }] }], "activeSignature": 1, "activeParameter": {{parameter}} }""";

    static LspApp Start(string? answer = null, string text = "")
    {
        var lsp = new LspApp($"\"textDocument/signatureHelp\": {answer ?? Answer(0)}", files: ("a.fk", text));
        lsp.Open("a.fk");
        return lsp;
    }

    static void WaitForHint(LspApp lsp, string label = Label) => lsp.App.WaitFor(() => lsp.App.Screen.Contains(label), "the hint");

    static string Marked(LspApp lsp)
    {
        var (x, y) = lsp.App.Find(Label);
        var screen = lsp.App.Driver.Screen;
        return string.Concat(Enumerable.Range(x, 27).Where(at => !screen[at, y].IsWideContinuation && screen[at, y].Style.TryGetBackground(out var color) && Palette.PopupSelectedRow.TryGetBackground(out var selected) && color == selected).Select(at => screen[at, y].Text));
    }

    [TestMethod]
    public void It_opens_after_a_parenthesis_and_marks_the_parameter()
    {
        using var lsp = Start(text: "\n\n\n\n");
        lsp.App.Press("down", "down", "down", "down");
        lsp.App.Type("add(");
        WaitForHint(lsp);
        Assert.Contains($"│{Label}│", lsp.App.Screen);
        Assert.AreEqual(lsp.App.Cursor!.Value.Y - 2, lsp.App.Find(Label).Y, "It opens above the line.");
        Assert.AreEqual("値: int", Marked(lsp));
        var question = lsp.Got("textDocument/signatureHelp").Single()["params"]!["context"]!;
        Assert.AreEqual((2, "("), ((int?)question["triggerKind"], (string?)question["triggerCharacter"]));
        lsp.App.Press("escape");
        Assert.DoesNotContain(Label, lsp.App.Screen);
        lsp.App.Type("1");
        lsp.Idle();
        Assert.DoesNotContain(Label, lsp.App.Screen, "Escape closes it until the next call.");
    }

    [TestMethod]
    [DataRow(false, "", DisplayName = "before the next question")]
    [DataRow(true, "", DisplayName = "before its answer")]
    [DataRow(true, "2", DisplayName = "before its answer, and typing goes on")]
    public void Escape_closes_it_also_while_more_is_typed(bool isAsked, string more)
    {
        using var lsp = Start($$"""{ "#wait": "go", "then": {{Answer(0)}} }""");
        lsp.App.Write(".server/go", "");
        lsp.App.Type("add(");
        WaitForHint(lsp);
        File.Delete(lsp.App.PathOf(".server/go"));
        lsp.App.Type("1");
        if (isAsked) lsp.WaitForMessage("textDocument/signatureHelp", 2);
        lsp.App.Press("escape");
        lsp.App.Type(more);
        lsp.App.Write(".server/go", "");
        lsp.Idle();
        Assert.DoesNotContain(Label, lsp.App.Screen);
        lsp.App.Type(",");
        WaitForHint(lsp);
    }

    [TestMethod]
    public void Typing_goes_on_and_a_closing_parenthesis_ends_it()
    {
        using var lsp = Start(Answer(1));
        lsp.App.Type("add(");
        WaitForHint(lsp);
        Assert.AreEqual("b: int", Marked(lsp));
        lsp.App.Type("12");
        lsp.WaitForMessage("textDocument/signatureHelp", 2);
        Assert.AreEqual(3, (int?)lsp.Got("textDocument/signatureHelp").Last()["params"]!["context"]!["triggerKind"]);
        Assert.Contains(Label, lsp.App.Screen);
        lsp.App.Type(")");
        Assert.DoesNotContain(Label, lsp.App.Screen);
        Assert.AreEqual("add(12)", lsp.App.Text);
    }

    [TestMethod]
    [DataRow("left")]
    [DataRow("home")]
    public void Moving_the_caret_closes_it(string key)
    {
        using var lsp = Start();
        lsp.App.Type("add(");
        WaitForHint(lsp);
        lsp.App.Press(key);
        Assert.DoesNotContain(Label, lsp.App.Screen);
    }

    [TestMethod]
    public void The_command_works_without_the_setting()
    {
        using var lsp = Start(text: "add(1)");
        lsp.App.Workbench.ChangeSettings(("autocomplete.signatureHelp", false));
        lsp.App.Press("end", "left");
        lsp.App.Type("(");
        lsp.Idle();
        Assert.IsEmpty(lsp.Got("textDocument/signatureHelp"));
        lsp.App.Press("ctrl+k shift+i");
        WaitForHint(lsp);
    }

    [TestMethod]
    public void The_command_tells_when_there_is_nothing()
    {
        using var lsp = Start("null", "x");
        lsp.App.Press("ctrl+k shift+i");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("呼び出す関数の説明はありません"), "the message");
    }

    [TestMethod]
    public void It_stays_beside_the_completions()
    {
        using var lsp = new LspApp($"\"textDocument/signatureHelp\": {Answer(0)}, \"textDocument/completion\": [{{ \"label\": \"alpha\" }}]", files: ("a.fk", "\n\n\n\n"));
        lsp.Open("a.fk");
        lsp.App.Press("down", "down", "down", "down");
        lsp.App.Type("add(a");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("■ alpha") && lsp.App.Screen.Contains(Label), "both");
        lsp.App.Press("escape");
        Assert.DoesNotContain("■ alpha", lsp.App.Screen);
        Assert.Contains(Label, lsp.App.Screen);
        lsp.App.Press("escape");
        Assert.DoesNotContain(Label, lsp.App.Screen);
    }

    [TestMethod]
    public void A_long_signature_goes_on_in_the_next_row()
    {
        var label = $"call({string.Join(", ", Enumerable.Range(1, 12).Select(i => $"argument{i}: int"))})";
        using var lsp = Start($$"""{ "signatures": [{ "label": "{{label}}", "parameters": [{ "label": "argument1: int" }, { "label": "argument12: int" }] }], "activeParameter": 1 }""");
        lsp.App.Type("(");
        WaitForHint(lsp, "argument12: int");
        Assert.IsGreaterThan(lsp.App.Find("argument1: int").Y, lsp.App.Find("argument12: int").Y);
    }
}
