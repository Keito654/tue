using Tue.App;
using Tue.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Tests.Lsp;

[TestClass]
public class ProblemTests
{
    static string Problem(int line, int start, int end, int severity, string message)
        => $$"""{ "range": { "start": { "line": {{line}}, "character": {{start}} }, "end": { "line": {{line}}, "character": {{end}} } }, "severity": {{severity}}, "message": "{{message}}", "source": "fake" }""";

    static string Published(string uri, params string[] problems) => $$"""{ "textDocument/publishDiagnostics": { "uri": "{{uri}}", "diagnostics": [{{string.Join(",", problems)}}] } }""";

    static Style StyleOf(TestApp app, string text, int cell = 0) => app.Find(text) is var (x, y) ? app.Driver.Screen[x + cell, y].Style : default;
    static bool IsMarked(Style style, Color color) => style.TryGetForeground(out var found) && found == color && style.TextStyle.HasFlag(TextStyle.Underline);

    [TestMethod]
    public void Problems_are_marked_counted_and_listed()
    {
        using var lsp = new LspApp($"\"#notify\": {Published("$uri", Problem(0, 4, 7, 1, "bad name\\nmore"), Problem(1, 3, 3, 2, "end missing"), Problem(2, 0, 3, 4, "only a hint"))}", files: ("a.fk", "𠮟a foo b\nabc\nxyz"));
        lsp.Open("a.fk");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("エラー 1  警告 1"), "the problems");
        Assert.IsTrue(IsMarked(StyleOf(lsp.App, "foo"), Palette.Danger));
        Assert.IsTrue(IsMarked(StyleOf(lsp.App, "foo", 2), Palette.Danger));
        Assert.IsFalse(IsMarked(StyleOf(lsp.App, "foo", 3), Palette.Danger));
        Assert.IsTrue(IsMarked(StyleOf(lsp.App, "abc", 3), Palette.Warning));
        Assert.IsTrue(IsMarked(StyleOf(lsp.App, "xyz"), Palette.Muted));
        Assert.IsTrue(StyleOf(lsp.App, "2  abc").TryGetForeground(out var number) && number == Palette.Warning);

        lsp.App.Press("f8");
        Assert.Contains("bad name more", lsp.App.Screen);
        Assert.AreEqual(new Position(0, 4), lsp.App.Editor.Caret);
        lsp.App.Press("f8");
        Assert.AreEqual(new Position(1, 3), lsp.App.Editor.Caret);
        Assert.Contains("end missing", lsp.App.Screen);
        lsp.App.Press("f8");
        Assert.AreEqual(new Position(0, 4), lsp.App.Editor.Caret);
        lsp.App.Press("shift+f8");
        Assert.AreEqual(new Position(1, 3), lsp.App.Editor.Caret);

        lsp.App.ClickOn("エラー 1");
        Assert.Contains("a.fk:2  end missing", lsp.App.Screen);
        Assert.DoesNotContain("only a hint", lsp.App.Screen);
        lsp.App.Press("enter");
        Assert.AreEqual(new Position(0, 4), lsp.App.Editor.Caret);
    }

    [TestMethod]
    [DataRow("ctrl+k shift+m")]
    [DataRow("ctrl+shift+m")]
    public void The_key_opens_the_panel_goes_to_it_and_closes_it(string key)
    {
        using var app = new TestApp(KeyEncoding.Kitty, ("a.txt", "one"));
        app.Open("a.txt");
        app.Press(key);
        Assert.Contains("問題はありません", app.Screen);
        app.Press("ctrl+1");
        Assert.AreEqual(app.Editor, app.Workbench.Focused);
        app.Press(key);
        Assert.IsTrue(app.Workbench.IsBottomPanelVisible);
        Assert.AreNotEqual(app.Editor, app.Workbench.Focused);
        app.Press(key);
        Assert.IsFalse(app.Workbench.IsBottomPanelVisible);
        Assert.AreEqual(app.Editor, app.Workbench.Focused);
    }

    [TestMethod]
    public void The_panel_below_follows_the_problems()
    {
        using var lsp = new LspApp($"\"#notify\": {Published("$uri", Problem(0, 0, 3, 2, "later"), Problem(1, 1, 3, 1, "bad"))}", files: ("a.fk", "foo\nabc"));
        lsp.App.Workbench.Commands["panel.problems"].Run();
        lsp.App.Tick();
        string[] Rows() => lsp.App.RowsOf(lsp.App.Workbench.BottomPanels.Current!.View);
        Assert.AreEqual(" 問題はありません", Rows()[0]);
        lsp.Open("a.fk");
        lsp.App.WaitFor(() => Rows()[0].Contains("a.fk"), "the problems");
        CollectionAssert.AreEqual((string[])[" a.fk:2  bad", " a.fk:1  later", ""], Rows()[..3]);
        Assert.Contains("2 件", lsp.App.Screen);
        lsp.App.Workbench.Commands["panel.problems"].Run();
        lsp.App.Press("enter");
        Assert.AreEqual((lsp.App.Editor, new Position(1, 1)), (lsp.App.Workbench.Focused, lsp.App.Editor.Caret));
        Assert.IsTrue(lsp.App.Workbench.IsBottomPanelVisible);
    }

    [TestMethod]
    public void Problems_move_with_the_text_until_the_next_report()
    {
        using var lsp = new LspApp("\"textDocument/diagnostic\": { \"kind\": \"full\", \"items\": [" + Problem(0, 0, 3, 1, "bad") + "] }", LspApp.AllFeatures + ", \"diagnosticProvider\": { \"identifier\": \"x\" }", files: ("a.fk", "foo bar"));
        lsp.Open("a.fk");
        lsp.App.WaitFor(() => IsMarked(StyleOf(lsp.App, "foo"), Palette.Danger), "the problem");
        lsp.App.Press("enter");
        Assert.IsTrue(IsMarked(StyleOf(lsp.App, "foo"), Palette.Danger));
        lsp.App.WaitFor(() => !IsMarked(StyleOf(lsp.App, "foo"), Palette.Danger), "the next report");
        Assert.AreEqual("x", (string?)lsp.Got("textDocument/diagnostic").First()["params"]!["identifier"]);
    }

    [TestMethod]
    public void Problems_of_files_that_are_not_open_are_listed_and_open_there()
    {
        using var lsp = new LspApp($"\"#notify\": {Published("$root/dir/%E6%97%A5%20b.fk", Problem(1, 1, 2, 1, "elsewhere"))}", files: [("a.fk", ""), ("dir/日 b.fk", "x\nyz")]);
        lsp.Open("a.fk");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("エラー 1"), "the problem");
        lsp.App.Press("f8");
        Assert.Contains("このファイルに問題はありません", lsp.App.Screen);
        lsp.App.Press("ctrl+k shift+m", "enter");
        Assert.AreEqual("x\nyz", lsp.App.Text);
        Assert.AreEqual(new Position(1, 1), lsp.App.Editor.Caret);
        Assert.IsTrue(IsMarked(StyleOf(lsp.App, "yz", 1), Palette.Danger));
        Assert.Contains("エラー 1", lsp.App.Screen);
    }

    [TestMethod]
    public void An_old_report_about_lines_that_are_gone_moves_into_the_text()
    {
        using var lsp = new LspApp($"\"#notify\": {Published("$root/b.fk", Problem(500, 1, 2, 1, "old"))}", files: [("a.fk", ""), ("b.fk", "x\nyz")]);
        lsp.Open("a.fk");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("エラー 1"), "the problem");
        Assert.AreEqual(new Position(1, 1), lsp.App.Workbench.OpenFile(lsp.App.PathOf("b.fk"))!.Document.Problems.Single().Span.Start);
    }

    [TestMethod]
    public void The_scroll_bar_shows_where_errors_are()
    {
        using var lsp = new LspApp($"\"#notify\": {Published("$uri", Problem(150, 0, 1, 2, "warning"), Problem(150, 0, 1, 1, "error"))}", files: ("a.fk", string.Join('\n', Enumerable.Range(0, 200))));
        lsp.Open("a.fk");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("エラー 1"), "the problems");
        var (screen, bar) = (lsp.App.Driver.Screen, lsp.App.Editor.Bounds);
        var marked = Enumerable.Range(0, screen.Height).Where(y => screen[bar.Right - 1, y].Style is var style && (style.TryGetForeground(out var color) && color == Palette.Danger || style.TryGetBackground(out color) && color == Palette.Danger));
        Assert.AreEqual(bar.Y + 150 * bar.Height / 200, marked.Single());
    }
}
