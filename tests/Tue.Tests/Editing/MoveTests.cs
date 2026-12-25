using Tue.App;
using Tue.Text;
using static Tue.Tests.Editing.MarkedText;

namespace Tue.Tests.Editing;

[TestClass]
public class MoveTests
{
    [TestMethod]
    public void A_selection_grows_and_shrinks_again()
    {
        using var app = Opened("f(one, t|wo)\ng(th|ree)");
        app.Press("shift+alt+right");
        Assert.AreEqual("f(one, ^two|)\ng(^three|)", app.Marked());
        app.Press("shift+alt+right");
        Assert.AreEqual("f(^one, two|)\ng^(three)|", app.Marked());
        app.Press("shift+alt+right", "shift+alt+right", "shift+alt+right", "shift+alt+right");
        Assert.AreEqual("^f(one, two)\ng(three)|", app.Marked());
        app.Press("shift+alt+left", "shift+alt+left", "shift+alt+left", "shift+alt+left", "shift+alt+left", "shift+alt+left", "shift+alt+left");
        Assert.AreEqual("f(one, t|wo)\ng(th|ree)", app.Marked());
        app.Press("shift+alt+right", "right", "shift+alt+left");
        Assert.AreEqual("f(one, two|)\ng(three|)", app.Marked());
    }

    [TestMethod]
    public void MacOS_has_its_own_keys_to_grow_a_selection()
    {
        using var app = new TestApp(KeyEncoding.Kitty, isMac: true, 100, 30, _ => { }, ("a.cs", "(a b)"));
        app.Open("a.cs");
        app.Press("right", "ctrl+shift+right", "ctrl+shift+right");
        Assert.AreEqual("(^a b|)", app.Marked());
        app.Press("ctrl+shift+left");
        Assert.AreEqual("(^a| b)", app.Marked());
        app.Press("shift+alt+right");
        Assert.AreEqual("(^a b|)", app.Marked());
    }

    [TestMethod]
    public void Every_caret_goes_to_its_bracket()
    {
        using var app = Opened("|(a)\n[b|]\n{\n  c|\n}");
        app.Press("ctrl+k m");
        Assert.AreEqual("(a|)\n|[b]\n{\n  c\n|}", app.Marked());
    }

    [TestMethod]
    public void Selects_from_an_anchor_that_moves_with_the_text()
    {
        using var app = Opened("one\ntw|o\nthree");
        app.Press("ctrl+k ctrl+b", "ctrl+home");
        app.Type("x");
        app.Press("enter", "ctrl+end", "ctrl+k ctrl+k");
        Assert.AreEqual("x\none\ntw^o\nthree|", app.Marked());
        app.Press("ctrl+k ctrl+k");
        app.Find("選択の起点がありません");
        app.Press("ctrl+k ctrl+b", "escape");
        Assert.AreEqual("x\none\ntw^o\nthree|", app.Marked());
        app.Press("ctrl+home", "ctrl+k ctrl+k");
        Assert.AreEqual("|x\none\ntwo\nthree", app.Marked());
    }

    [TestMethod]
    public void The_text_scrolls_under_the_caret()
    {
        using var app = Opened(string.Join('\n', Enumerable.Range(1, 200)));
        app.Press("ctrl+down", "ctrl+down");
        Assert.AreEqual((2, default(Position)), (app.Editor.TopRow, app.Editor.Caret));
        app.Press("ctrl+up");
        Assert.AreEqual(1, app.Editor.TopRow);
        app.Press("alt+pagedown");
        Assert.AreEqual((app.Editor.Bounds.Height, default(Position)), (app.Editor.TopRow, app.Editor.Caret));
        app.Press("alt+pageup", "alt+pageup");
        Assert.AreEqual(0, app.Editor.TopRow);
    }

    [TestMethod]
    public void Goes_back_to_the_last_edit()
    {
        using var app = new TestApp(("a.cs", string.Join('\n', Enumerable.Range(1, 200))), ("b.cs", "b"));
        app.Open("a.cs");
        app.Press("ctrl+k ctrl+q");
        app.Find("まだ編集していません");
        app.Editor.GoTo(new(150, 1));
        app.Type("x");
        app.Press("ctrl+home");
        app.Open("b.cs");
        app.Press("ctrl+k ctrl+q");
        Assert.AreEqual(app.PathOf("a.cs"), app.Editor.Document.Path);
        Assert.AreEqual(new Position(150, 2), app.Editor.Caret);
        app.Find("1x51");
        app.Press("ctrl+z", "ctrl+home", "ctrl+k ctrl+q");
        Assert.AreEqual(new Position(150, 1), app.Editor.Caret);
    }

    [TestMethod]
    public void Finds_the_word_at_the_caret_without_the_find_bar()
    {
        using var app = Opened("f|oo bar\nfoo\nbar foo");
        app.Press("ctrl+f3");
        Assert.AreEqual("foo bar\n^foo|\nbar foo", app.Marked());
        app.Press("ctrl+k ctrl+g");
        Assert.AreEqual("foo bar\nfoo\nbar ^foo|", app.Marked());
        app.Press("ctrl+shift+f3", "ctrl+shift+f3");
        Assert.AreEqual("^foo| bar\nfoo\nbar foo", app.Marked());
        app.Press("ctrl+home", "end", "ctrl+f3");
        Assert.AreEqual("foo bar\nfoo\n^bar| foo", app.Marked());
        app.Type("x");
        Assert.AreEqual("foo bar\nfoo\nx| foo", app.Marked());
    }
}
