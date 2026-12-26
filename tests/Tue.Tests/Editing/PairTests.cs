using Tue.App;
using Tue.Text;
using static Tue.Tests.Editing.MarkedText;

namespace Tue.Tests.Editing;

[TestClass]
public class PairTests
{
    static string Settings(string more = "") => $$"""{ "editor": { "autoClosing": { "brackets": true, "quotes": true{{more}} } } }""";

    static TestApp Typed(string text, string typed, string? settings = null, string path = "a.cs")
    {
        var app = Opened(text, settings ?? Settings(), path: path);
        app.WaitFor(() => app.Editor.Document.Highlighter is { IsComplete: true } reader && (reader.HasLanguage || path.EndsWith(".txt")), "the language");
        Type(app, typed);
        return app;
    }

    /// <summary>Types the characters one by one, and Backspace for each &lt;.</summary>
    static void Type(TestApp app, string text)
    {
        foreach (var c in text)
        {
            if (c == '<') app.Press("backspace"); else app.Type(c.ToString());
        }
    }

    static void Check(string text, string typed, string after, string? settings = null, string path = "a.cs")
    {
        using var app = Typed(text, typed, settings, path);
        Assert.AreEqual(after, app.Marked(), $"{text} + {typed}");
    }

    [TestMethod]
    [DataRow("f|", "(", "f(|)")]
    [DataRow("| a", "[", "[|] a")]
    [DataRow("|　", "(", "(|)　")]
    [DataRow("(|)", "{", "({|})")]
    [DataRow("|a", "(", "(|a")]
    [DataRow("|界", "{", "{|界")]
    [DataRow("|;", "(", "(|;")]
    [DataRow("don|", "'", "don'|")]
    [DataRow("設定|", "\"", "設定\"|")]
    [DataRow("_|", "\"", "_\"|")]
    [DataRow("\\|", "\"", "\\\"|")]
    [DataRow("\\\\|", "\"", "\\\\\"|\"")]
    [DataRow("|", "`", "`|")]
    [DataRow("界𠮟|", "[", "界𠮟[|]")]
    [DataRow("s = \"a | b\";", "(", "s = \"a (| b\";")]
    [DataRow("s = \"a\" | + b;", "(", "s = \"a\" (|) + b;")]
    [DataRow("@\"a\n|", "(", "@\"a\n(|")]
    public void A_closer_comes_only_where_it_does_not_disturb(string text, string typed, string after) => Check(text, typed, after);

    [TestMethod]
    [DataRow("([{", "([{|}])")]
    [DataRow("([{}])", "([{}])|")]
    [DataRow("([{<<<", "|")]
    [DataRow("(ab<<<", "|")]
    [DataRow("(abc)", "(abc)|")]
    [DataRow("())", "())|")]
    [DataRow("\"abc\"", "\"abc\"|")]
    [DataRow("\"a\\\"", "\"a\\\"|\"")]
    [DataRow("\"a\\\"b\"", "\"a\\\"b\"|")]
    [DataRow("'abc<<<<", "|")]
    [DataRow("\"abc\"(", "\"abc\"(|)")]
    public void Typing_goes_over_closers_and_backspace_takes_them_along(string typed, string after) => Check("|", typed, after);

    [TestMethod]
    [DataRow("(|)", ")", "()|)")]
    [DataRow("(|)", "<", "|)")]
    [DataRow("\"|\"", "\"", "\"\"|\"")]
    public void Brackets_that_were_there_before_are_only_text(string text, string typed, string after) => Check(text, typed, after);

    [TestMethod]
    [DataRow(", \"skipClosing\": false", "()", "()|)")]
    [DataRow(", \"deletePairs\": false", "(<", "|)")]
    [DataRow(", \"brackets\": false", "(", "(|")]
    [DataRow(", \"brackets\": false", "\"", "\"|\"")]
    [DataRow(", \"quotes\": false", "\"", "\"|")]
    [DataRow(", \"quotes\": false", "(", "(|)")]
    public void Every_part_can_be_turned_off(string setting, string typed, string after) => Check("|", typed, after, Settings(setting));

    [TestMethod]
    public void Closers_in_strings_and_plain_text_are_opt_in()
    {
        Check("s = \"a | b\";", "(", "s = \"a (|) b\";", Settings(", \"inStrings\": true"));
        Check("|", "(", "(|", path: "a.txt");
        Check("|", "()", "()|", Settings(", \"plainText\": true"), "a.txt");
        Check("|", "([\"", "([\"|", "{}");
    }

    [TestMethod]
    public void Pairs_move_with_the_text()
    {
        using var app = Typed("|\nx", "(");
        app.Press("left", "right");
        app.Type("\e[200~界\ny\e[201~");
        Type(app, "[<)");
        Assert.AreEqual("(界\ny)|\nx", app.Marked());
        Type(app, "{");
        app.Press("enter");
        Assert.AreEqual("(界\ny){\n    |\n}\nx", app.Marked());
        app.Press("down", "end", "left");
        Type(app, "}");
        Assert.AreEqual("(界\ny){\n    \n}|\nx", app.Marked());
    }

    [TestMethod]
    public void Pasted_text_is_no_pair()
    {
        using var app = Typed("|", "");
        app.Type("\e[200~(\e[201~");
        Assert.AreEqual("(|", app.Marked());
        app.Type("\e[200~)\e[201~");
        app.Press("left");
        Type(app, ")");
        Assert.AreEqual("()|)", app.Marked());
    }

    [TestMethod]
    public void Undo_takes_a_pair_back_and_forgets_it()
    {
        using var app = Typed("|", "(");
        app.Press("ctrl+z");
        Assert.AreEqual("|", app.Marked());
        app.Press("ctrl+y");
        Type(app, ")");
        Assert.AreEqual("()|)", app.Marked());
        app.Press("ctrl+z", "ctrl+z");
        Type(app, "[<");
        app.Press("ctrl+z");
        Assert.AreEqual("[|]", app.Marked());
    }

    [TestMethod]
    public void Going_over_a_closer_changes_nothing()
    {
        using var app = Typed("|", "(a");
        var version = app.Editor.Document.Buffer.Version;
        Type(app, ")");
        Assert.AreEqual(version, app.Editor.Document.Buffer.Version);
        Type(app, "b");
        app.Press("ctrl+z");
        Assert.AreEqual("(a)|", app.Marked());
    }

    [TestMethod]
    public void An_edit_in_another_pane_forgets_the_pairs()
    {
        using var app = Typed("|", "(");
        var first = app.Editor;
        app.Press("ctrl+\\", "ctrl+end");
        app.Type("x");
        app.Workbench.Focus(first);
        first.Select(Selection.At(new(0, 1)));
        app.Tick();
        app.Type(")");
        Assert.AreEqual("())x", app.Text);
    }

    [TestMethod]
    public void Every_caret_has_its_own_pair()
    {
        using var app = Typed("| \n|value\n| |", "(");
        Assert.AreEqual("(|) \n(|value\n(|) (|)", app.Marked());
        Type(app, ")");
        Assert.AreEqual("()| \n()|value\n()| ()|", app.Marked());
        Type(app, "[<");
        Assert.AreEqual("()| \n()|value\n()| ()|", app.Marked());
        app.Press("ctrl+z");
        Assert.AreEqual("()[|] \n()[|value\n()[|] ()[|]", app.Marked());
    }

    [TestMethod]
    [DataRow("a ^word| b", "((", "a ((^word|)) b")]
    [DataRow("^界𠮟|", "`'", "`'^界𠮟|'`")]
    [DataRow("^one\n二|", "\"", "\"^one\n二|\"")]
    [DataRow("^one|\n^二| |x", "{", "{^one|}\n{^二|} {|x")]
    [DataRow("^word|", ")", ")|")]
    [DataRow("^word|", "%", "%|")]
    [DataRow("^word|", "«", "«^word|»")]
    [DataRow("^word|", "*", "*^word|>")]
    public void Typing_an_opener_surrounds_the_selection(string text, string typed, string after)
    {
        const string settings = """{ "editor": { "autoSurround": { "extraPairs": [["«", "»"], ["*", "*"], ["(", "!"], ["*", ">"]] } } }""";
        Check(text, typed, after, settings, "a.txt");
        using var app = Typed(text, typed, settings, "a.txt");
        foreach (var _ in typed) app.Press("ctrl+z");
        Assert.AreEqual(text, app.Marked(), "Every key is one step.");
    }

    [TestMethod]
    public void Surrounding_keeps_the_caret_at_its_end()
    {
        using var app = Opened("a word");
        app.Editor.Select(new Selection(new(0, 6), new(0, 2)));
        app.Type("(");
        Assert.AreEqual("a (|word^)", app.Marked());
        app.Type("x");
        Assert.AreEqual("a (x|)", app.Marked());
    }

    [TestMethod]
    public void Surrounding_can_be_turned_off() => Check("^word|", "(", "(|", """{ "editor": { "autoClosing": { "brackets": true }, "autoSurround": { "enabled": false } } }""");

    /// <summary>What arrives at once is written here with spaces between it, and with ␣ for a space.</summary>
    [TestMethod]
    [DataRow("|", "f ( a)", "f(a)|")]
    [DataRow("|", "g ( \" b\");", "g(\"b\");|")]
    [DataRow("|", "f(a", "f(a|)")]
    [DataRow("|", "(笑)(", "(笑)(|)")]
    [DataRow("a|\nb|", "(x)[", "a(x)[|]\nb(x)[|]")]
    [DataRow("^word|", "(x", "(x|)")]
    [DataRow("^word|", "x(", "x(|)")]
    [DataRow("^word|", "(\"", "(\"^word|\")")]
    [DataRow("^word|", "👨‍👩‍👧x", "👨‍👩‍👧x|👧")]
    [DataRow("if {\n    |", "};", "if {\n};|")]
    [DataRow("if {\n    |", "a}", "if {\n    a}|")]
    public void Keys_that_arrive_together_make_the_same_pairs(string text, string chunks, string after)
    {
        using var app = Typed(text, "", """{ "editor": { "autoClosing": { "brackets": true, "quotes": true }, "autoSurround": { "extraPairs": [["👨‍👩‍👧", "👧"]] } } }""");
        foreach (var chunk in chunks.Split(' ')) app.Type(chunk);
        Assert.AreEqual(after, app.Marked());
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void Keys_that_arrive_together_do_the_same_as_one_by_one(bool isKitty, bool closes)
    {
        var encoding = isKitty ? KeyEncoding.Kitty : KeyEncoding.Vt;
        (string Name, string Sent)[] keys =
        [
            .. ((string[])["a", "b", "␣", "(", ")", "}", "\"", "あ", "𠮟"]).Select(text => (text, text.Replace('␣', ' '))),
            .. ((string[])["left", "right", "up", "home", "backspace", "enter", "tab", "ctrl+z", "shift+left", "ctrl+d", "alt+up", "ctrl+/"]).Select(key => (key, KeyBytes.Of(key, encoding))),
            ("paste", "\e[200~X\e[201~"),
        ];
        var random = new Random(5);
        (string Name, string Sent)[][] pairs = [.. from first in keys from second in keys select ((string, string)[])[first, second]];
        (string Name, string Sent)[][] triples = [.. Enumerable.Range(0, 200).Select(_ => random.GetItems(keys, 3))];

        var on = closes ? "true" : "false";
        using var app = Opened("", $$"""{ "editor": { "autoClosing": { "brackets": {{on}}, "quotes": {{on}}, "inStrings": true } } }""", encoding);
        // Nothing is closed before the language is there, and it could come between the two that are compared.
        app.WaitFor(() => app.Editor.Document.Highlighter.HasLanguage, "the language");
        foreach (var typed in pairs.Concat(triples))
            Assert.AreEqual(After([.. typed.Select(key => key.Sent)]), After([string.Concat(typed.Select(key => key.Sent))]), string.Join(' ', typed.Select(key => key.Name)));

        string After(string[] reads)
        {
            var buffer = app.Editor.Document.Buffer;
            buffer.Replace(new(default, buffer.End), "one two\n  one\nend");
            buffer.ForgetEdits();
            app.Editor.Select(Selection.At(new(1, 5)));
            foreach (var read in reads) app.Type(read);
            return app.Marked();
        }
    }

    [TestMethod]
    [DataRow("[[\"<!--\", \"-->\"]]")]
    [DataRow("[[\"*\"]]")]
    [DataRow("[[\" \", \"x\"]]")]
    [DataRow("[[\"\", \"x\"]]")]
    [DataRow("[null]")]
    public void Pairs_that_are_not_two_characters_are_refused(string pairs)
    {
        using var app = Opened("^a|", $$"""{ "editor": { "autoSurround": { "extraPairs": {{pairs}} } } }""");
        app.Find("settings.json に使えない値があります: editor.autoSurround.extraPairs ");
    }
}
