using Tue.App;
using Tue.Text;

namespace Tue.Tests.Lsp;

[TestClass]
public class SymbolTests
{
    static string Range(int line, int start, int end) => $$"""{ "start": { "line": {{line}}, "character": {{start}} }, "end": { "line": {{line}}, "character": {{end}} } }""";

    static readonly string Nested = $$"""
        "textDocument/documentSymbol": [
            { "name": "Shop", "kind": 5, "range": {{Range(0, 0, 9)}}, "selectionRange": {{Range(0, 6, 10)}}, "children": [
                { "name": "買う", "kind": 6, "range": {{Range(60, 0, 9)}}, "selectionRange": {{Range(60, 5, 7)}} },
                { "name": "sell", "kind": 6, "range": {{Range(90, 0, 9)}}, "selectionRange": {{Range(90, 5, 9)}} }] },
            { "name": "main", "kind": 12, "range": {{Range(3, 0, 9)}}, "selectionRange": {{Range(3, 5, 9)}} }]
        """;

    static readonly string Text = string.Join('\n', Enumerable.Range(0, 100).Select(i => i switch { 0 => "class Shop", 3 => "func main", 60 => "  𠮟 買う", 90 => "func sell", _ => $"line {i}" }));

    static LspApp Start(string? answers = null, params (string Path, string Text)[] others)
    {
        var lsp = new LspApp(answers ?? Nested, files: [("a.fk", Text), .. others]);
        lsp.Open("a.fk");
        return lsp;
    }

    static void WaitFor(LspApp lsp, string text) => lsp.App.WaitFor(() => lsp.App.Screen.Contains(text), text);

    [TestMethod]
    public void The_text_shows_the_selected_symbol_until_it_is_chosen()
    {
        using var lsp = Start();
        lsp.App.Press("down", "ctrl+k shift+o");
        WaitFor(lsp, "■ main");
        Assert.IsTrue(lsp.App.Find("■ Shop").Y < lsp.App.Find("■ main").Y && lsp.App.Find("■ main").Y < lsp.App.Find("■ 買う").Y);
        StringAssert.Matches(lsp.App.Screen, new("■ 買う +Shop +メソッド"), "It shows what it is and what it is in.");
        Assert.Contains("line 1 ", lsp.App.Screen, "The text does not move before the user does.");
        lsp.App.Type("sell");
        Assert.Contains("func sell", lsp.App.Screen);
        Assert.AreEqual(new Position(1, 0), lsp.App.Editor.Caret);
        lsp.App.Press("enter");
        Assert.AreEqual(new Position(90, 5), lsp.App.Editor.Caret);
        Assert.IsEmpty(lsp.App.Editor.Matches);
        lsp.App.Press("alt+left");
        Assert.AreEqual(new Position(1, 0), lsp.App.Editor.Caret, "The way back does not lead through the ones that were only shown.");
    }

    [TestMethod]
    public void Escape_goes_back_to_where_the_text_was()
    {
        using var lsp = Start();
        lsp.App.Editor.GoTo(new(40, 0));
        lsp.App.Tick();
        var top = lsp.App.Editor.TopRow;
        lsp.App.Press("ctrl+p");
        lsp.App.Type("@");
        WaitFor(lsp, "■ main");
        lsp.App.Press("down");
        Assert.AreNotEqual(top, lsp.App.Editor.TopRow);
        var (_, y) = lsp.App.Find("𠮟 買う");
        Assert.IsGreaterThan(lsp.App.Find("■ sell").Y, y, "The list does not hide the place.");
        lsp.App.Press("escape");
        Assert.AreEqual((top, new Position(40, 0)), (lsp.App.Editor.TopRow, lsp.App.Editor.Caret));
        Assert.IsEmpty(lsp.App.Editor.Matches);
    }

    [TestMethod]
    public void Another_first_character_gives_the_text_back()
    {
        using var lsp = Start();
        lsp.App.Press("ctrl+p");
        lsp.App.Type("@");
        WaitFor(lsp, "■ main");
        lsp.App.Type("sell");
        Assert.IsGreaterThan(0, lsp.App.Editor.TopRow);
        lsp.App.Press("ctrl+a");
        lsp.App.Type("a.fk");
        Assert.AreEqual(0, lsp.App.Editor.TopRow);
        Assert.IsEmpty(lsp.App.Editor.Matches);
    }

    static LspApp StartSlow()
    {
        var lsp = Start(Nested.Replace("\"textDocument/documentSymbol\": [", "\"textDocument/documentSymbol\": { \"#wait\": \"go\", \"then\": [") + "}", others: [("foo1.txt", "1"), ("foo2.txt", "2"), ("foo3.txt", "3")]);
        lsp.App.Press("ctrl+end");
        return lsp;
    }

    static void Answer(LspApp lsp)
    {
        lsp.App.Write(".server/go", "");
        lsp.Idle();
    }

    [TestMethod]
    public void An_answer_after_the_list_was_closed_changes_nothing()
    {
        using var lsp = StartSlow();
        lsp.App.Press("ctrl+k shift+o");
        lsp.App.Type("main");
        lsp.App.Press("escape");
        var before = lsp.App.Screen;
        Answer(lsp);
        Assert.AreEqual(before, lsp.App.Screen);
        Assert.IsEmpty(lsp.App.Editor.Matches);
    }

    [TestMethod]
    [DataRow("@")]
    [DataRow("@main")]
    public void An_answer_that_comes_while_files_are_listed_does_not_move_the_selection(string first)
    {
        using var lsp = StartSlow();
        lsp.App.Press("ctrl+p");
        lsp.App.Type(first);
        lsp.App.Press("ctrl+a");
        lsp.App.Type("foo");
        WaitFor(lsp, "foo3.txt");
        lsp.App.Press("down");
        Answer(lsp);
        lsp.App.Press("enter");
        lsp.App.Tick();
        Assert.AreEqual("foo2.txt", lsp.App.Workbench.ActiveTab!.Title);
    }

    [TestMethod]
    public void An_answer_that_comes_while_files_are_listed_is_there_for_the_next_question()
    {
        using var lsp = StartSlow();
        lsp.App.Press("ctrl+p");
        lsp.App.Type("@");
        lsp.WaitForMessage("textDocument/documentSymbol");
        lsp.App.Press("backspace");
        Answer(lsp);
        lsp.App.Type("@");
        WaitFor(lsp, "■ main");
        Assert.HasCount(1, lsp.Got("textDocument/documentSymbol"));
    }

    [TestMethod]
    public void Symbols_in_one_flat_list_work_too()
    {
        using var lsp = Start($$"""
            "textDocument/documentSymbol": [{ "name": "sell", "kind": 6, "containerName": "Shop", "location": { "uri": "$uri", "range": {{Range(90, 5, 9)}} } }]
            """);
        lsp.App.Press("ctrl+k shift+o");
        WaitFor(lsp, "■ sell");
        lsp.App.Press("enter");
        Assert.AreEqual(new Position(90, 5), lsp.App.Editor.Caret);
    }

    [TestMethod]
    public void The_list_tells_why_it_is_empty()
    {
        using var lsp = Start("\"textDocument/documentSymbol\": []");
        lsp.App.Press("ctrl+k shift+o");
        WaitFor(lsp, "シンボルが見つかりませんでした");
        lsp.App.Press("escape");
        lsp.App.Write("b.txt", "x");
        lsp.App.Open("b.txt");
        lsp.App.Press("ctrl+k shift+o");
        WaitFor(lsp, "使える言語サーバーがありません");
    }
}
