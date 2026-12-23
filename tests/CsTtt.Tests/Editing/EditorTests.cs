using CsTtt.Text;
using XenoAtom.Terminal.UI;

namespace CsTtt.Tests.Editing;

[TestClass]
public class EditorTests
{
    [TestMethod]
    public void Shows_the_file_and_saves_what_was_typed()
    {
        using var app = new TestApp(("a.txt", "one\ntwo\n"));
        app.Open("a.txt");
        StringAssert.Contains(app.Screen, "one");
        app.Press("down", "end");
        app.Type("!");
        app.Press("ctrl+s");
        Assert.AreEqual("one\ntwo!\n", app.Read("a.txt"));
    }

    [TestMethod]
    [DataRow("日本語")]
    [DataRow("𠮟る")]
    [DataRow("👨‍👩‍👧")]
    [DataRow("ﾊﾝｶｸ")]
    [DataRow("ﾊﾞﾅﾅ ﾊﾟﾝ")]
    [DataRow("か\u3099")]
    public void Japanese_text_is_stored_drawn_and_followed_by_the_cursor(string text)
    {
        using var app = new TestApp(("a.txt", ""));
        app.Open("a.txt");
        var before = app.Cursor!.Value;
        app.Type(text);
        Assert.AreEqual(text, app.Text);
        app.Find(text);
        var cells = CsTtt.Editing.CellText.Width(text, 4);
        Assert.AreEqual((before.X + cells, before.Y), app.Cursor);
        app.Type("x");
        Assert.AreEqual(text + "x", app.Text);
    }

    [TestMethod]
    public void Backspace_removes_one_visible_character()
    {
        using var app = new TestApp(("a.txt", "日𠮟👨‍👩‍👧"));
        app.Open("a.txt");
        app.Press("end", "backspace");
        Assert.AreEqual("日𠮟", app.Text);
        app.Press("backspace");
        Assert.AreEqual("日", app.Text);
    }

    [TestMethod]
    public void Shortcut_letters_do_not_reach_the_text()
    {
        using var app = new TestApp(("a.txt", "one\ntwo\nthree"));
        app.Open("a.txt");
        app.Press("ctrl+k k");
        Assert.AreEqual("two\nthree", app.Text);
        app.Type("k");
        Assert.AreEqual("ktwo\nthree", app.Text);
    }

    [TestMethod]
    public void Undo_and_redo_restore_text()
    {
        using var app = new TestApp(("a.txt", "x"));
        app.Open("a.txt");
        app.Press("end");
        app.Type("あいう");
        app.Press("ctrl+z");
        Assert.AreEqual("x", app.Text);
        app.Press("ctrl+y");
        Assert.AreEqual("xあいう", app.Text);
    }

    [TestMethod]
    public void Folding_hides_lines_and_the_caret_skips_them()
    {
        using var app = new TestApp(("a.cs", "class A\n{\n    int x;\n    int y;\n}\nclass B;"));
        app.Open("a.cs");
        app.Press("down", "ctrl+k [");
        Assert.IsFalse(app.Screen.Contains("int x"));
        app.Press("down");
        Assert.AreEqual(4, app.Editor.Caret.Line);
        app.Press("ctrl+k 9");
        StringAssert.Contains(app.Screen, "int x");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Deleting_below_a_fold_keeps_the_hidden_lines(bool word)
    {
        using var app = new TestApp(("a.py", "def f():\n    a\n    b\nend\n"));
        app.Open("a.py");
        app.Press("ctrl+k [", "down");
        Assert.AreEqual(3, app.Editor.Caret.Line);
        if (word) app.Editor.DeleteWordLeft(); else app.Press("backspace");
        app.Tick();
        Assert.AreEqual("def f():\n    a\n    bend\n", app.Text);
        StringAssert.Contains(app.Screen, "bend");
    }

    [TestMethod]
    public void Code_is_colored_and_stays_readable()
    {
        using var app = new TestApp(("a.cs", "class A { int 値 = 1; } // メモ"));
        app.Open("a.cs");
        var (x, y) = app.Find("class");
        Color ColorAt(int cell) => app.Driver.Screen[cell, y].Style.TryGetForeground(out var color) ? color : default;
        app.WaitFor(() => ColorAt(app.Find("class").X) != ColorAt(app.Find("値").X), "colors");
        for (; x < app.Find("メモ").X; x++) Assert.AreNotEqual(Color.Rgb(0, 0, 0), ColorAt(x), $"Black text at {x}");
    }

    [TestMethod]
    public void Splitting_shares_the_text()
    {
        using var app = new TestApp(("a.txt", "one"));
        app.Open("a.txt");
        app.Workbench.SplitActive(sideBySide: true);
        app.Tick();
        app.Press("end");
        app.Type("日本");
        Assert.HasCount(2, app.Workbench.Editors.Groups);
        Assert.IsTrue(app.Workbench.Editors.Groups.All(g => g.Current!.Editor!.Document.Buffer[0] == "one日本"));
        app.Press("ctrl+w");
        Assert.HasCount(1, app.Workbench.Editors.Groups);
        Assert.AreEqual("one日本", app.Text);
    }

    [TestMethod]
    public void Find_and_replace_all_accept_japanese()
    {
        using var app = new TestApp(("a.txt", "猫と犬\n猫\n"));
        app.Open("a.txt");
        app.Press("ctrl+r");
        app.Type("猫");
        app.Press("tab");
        app.Type("ねこ");
        app.ClickOn("すべて置換");
        Assert.AreEqual("ねこと犬\nねこ\n", app.Text);
        app.Press("escape");
        app.Type("！");
        StringAssert.Contains(app.Text, "！");
    }

    [TestMethod]
    public void Closing_a_changed_file_asks_first()
    {
        using var app = new TestApp(("a.txt", "one"));
        app.Open("a.txt");
        app.Type("日");
        app.Press("ctrl+w");
        StringAssert.Contains(app.Screen, "変更を保存しますか");
        app.Press("escape");
        Assert.AreEqual("日one", app.Text);
        app.Press("ctrl+w", "enter");
        Assert.AreEqual("日one\n", app.Read("a.txt"));
        Assert.IsNull(app.Workbench.ActiveTab);
    }

    [TestMethod]
    public void Text_changed_on_disk_is_taken_over_unless_edited()
    {
        using var app = new TestApp(("a.txt", "one"));
        app.Open("a.txt");
        app.Write("a.txt", "changed");
        app.Workbench.NotifyFilesChanged();
        Assert.AreEqual("changed", app.Text);
        app.Type("mine ");
        app.Write("a.txt", "changed again");
        app.Workbench.NotifyFilesChanged();
        Assert.AreEqual("mine changed", app.Text);
    }

    [TestMethod]
    public void Mouse_places_the_caret_beside_wide_characters()
    {
        using var app = new TestApp(("a.txt", "あいう"));
        app.Open("a.txt");
        var (x, y) = app.Find("い");
        app.Driver.Click(x, y);
        app.Tick();
        Assert.AreEqual(new Position(0, 1), app.Editor.Caret);
    }
}
