using Tue.Tests.SourceControl;
using Tue.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;

namespace Tue.Tests.Editing;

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
        var cells = Tue.Editing.CellText.Width(text, 4);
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
    public void Folding_inside_a_fold_leaves_the_caret_on_a_visible_line()
    {
        using var app = new TestApp(("a.py", "a\n    b\nc\n"));
        app.Open("a.py");
        app.Press("ctrl+k [", "down");
        app.Type("        ");
        app.Press("ctrl+k [");
        app.Type("x");
        Assert.AreEqual("ax\n    b\n        c\n", app.Text);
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
        app.ClickOn("⟳ すべて");
        Assert.Contains("2 件を置換しました", app.Screen);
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

    [TestMethod]
    [DataRow(4, DisplayName = "Shift")]
    [DataRow(8, DisplayName = "Alt")]
    public void The_wheel_scrolls_sideways_with(int modifier)
    {
        using var app = new TestApp(("a.txt", string.Concat(Enumerable.Repeat(new string('x', 300) + "\n", 100))));
        app.Open("a.txt");
        var (x, y) = app.Find("xxx");
        app.Type($"\e[<{65 + modifier};{x + 1};{y + 1}M");
        Assert.AreEqual((0, 3), (app.Editor.TopRow, app.Editor.LeftCell));
        app.Type($"\e[<{64 + modifier};{x + 1};{y + 1}M");
        Assert.AreEqual((0, 0), (app.Editor.TopRow, app.Editor.LeftCell));
    }

    [TestMethod]
    public void Quick_clicks_step_through_the_matches_one_by_one()
    {
        using var app = new TestApp(("a.txt", "猫 猫 猫 猫 猫"));
        app.Open("a.txt");
        app.Press("ctrl+f");
        app.Type("猫");
        var (x, y) = app.Find("▼");
        foreach (var count in (string[])["2/5", "3/5", "4/5"])
        {
            app.ClickLikeATerminal(x, y);
            StringAssert.Contains(app.Screen, count);
        }
    }

    [TestMethod]
    public void The_count_of_matches_belongs_to_the_visible_file()
    {
        using var app = new TestApp(("a.txt", "猫 猫 猫"), ("b.txt", "猫"));
        app.Open("b.txt");
        app.Open("a.txt");
        app.Press("ctrl+f");
        app.Type("猫");
        StringAssert.Contains(app.Screen, "1/3");
        app.Open("b.txt");
        StringAssert.Contains(app.Screen, "1 件");
    }

    [TestMethod]
    public void A_slow_regular_expression_is_given_up()
    {
        using var app = new TestApp(("a.txt", new string('a', 60) + "!"));
        app.Open("a.txt");
        app.Press("ctrl+f");
        app.ClickOn(".*");
        app.Press("ctrl+f");
        app.Type("(a+)+$");
        StringAssert.Contains(app.Screen, "時間がかかるため中止しました");
        app.Press("enter", "escape");
        app.Type("猫");
        StringAssert.StartsWith(app.Text, "猫");
    }

    [TestMethod]
    [DataRow("葛\U000E0100城", "城")]
    [DataRow("か\u3099ぎ", "ぎ")]
    [DataRow("❤\uFE0Fab", "ab")]
    public void Deleting_a_word_takes_its_marks_along(string text, string rest)
    {
        using var app = new TestApp(("a.txt", text));
        app.Open("a.txt");
        app.Press("ctrl+delete");
        Assert.IsTrue(rest.EndsWith(app.Text), string.Join(' ', app.Text.Select(c => $"{(int)c:X4}")));
    }

    [TestMethod]
    public void Pasting_breaks_lines_only_where_a_file_would()
    {
        using var app = new TestApp(("a.txt", ""));
        app.Open("a.txt");
        app.Workbench.Copy("a\fb\u2028c\u0085d\r\ne");
        app.Press("ctrl+v");
        Assert.AreEqual("a\fb\u2028c\u0085d\ne", app.Text);
    }

    [TestMethod]
    public void An_editor_behind_the_terminal_comes_back_before_it_takes_the_typing()
    {
        using var app = new TestApp((".settings/settings.json", """{ "terminal": { "shell": "/bin/sh" } }"""), ("a.txt", "code"));
        if (OperatingSystem.IsWindows()) return;
        app.Open("a.txt");
        app.Press("ctrl+t");
        app.WaitForText("[>1]");
        app.Workbench.Commands["terminal.fullscreen"].Run();
        app.Tick();
        Assert.IsFalse(app.Screen.Contains("code"));
        app.Workbench.Editors.FocusActive();
        app.Tick();
        app.Type("x");
        StringAssert.Contains(app.Screen, "xcode");
    }

    [TestMethod]
    public void Ctrl_slash_toggles_comments_for_every_key_form_without_typing_slash()
    {
        using var app = new TestApp(("a.cs", "int x = 1;\n"));
        app.Open("a.cs");

        app.Driver.SendKey('\x1f', TerminalModifiers.Ctrl);
        app.Tick();
        Assert.AreEqual("// int x = 1;\n", app.Text);

        app.Driver.SendKey('\x1f', TerminalModifiers.Ctrl | TerminalModifiers.Shift);
        app.Tick();
        Assert.AreEqual("int x = 1;\n", app.Text);

        app.Driver.SendKey('/', TerminalModifiers.Ctrl);
        app.Driver.Backend.PushEvent(new TerminalTextEvent { Text = "/" });
        app.Tick();
        Assert.AreEqual("// int x = 1;\n", app.Text);

        app.Driver.SendKey('\x1f', TerminalModifiers.None);
        app.Tick();
        Assert.AreEqual("int x = 1;\n", app.Text);

        app.Type("a");
        Assert.AreEqual("aint x = 1;\n", app.Text);
    }

    [TestMethod]
    public void Command_slash_toggles_comments_without_typing_slash()
    {
        using var app = new TestApp(("a.cs", "int x = 1;\n"));
        app.Open("a.cs");
        app.Type("\e[47;9u");
        Assert.AreEqual("// int x = 1;\n", app.Text);
        app.Type("\e[47;9u");
        Assert.AreEqual("int x = 1;\n", app.Text);
        app.Type("/");
        Assert.AreEqual("/int x = 1;\n", app.Text);
    }

    [TestMethod]
    public void Comments_are_added_and_removed_without_touching_the_clipboard()
    {
        using var app = new TestApp(("a.cs", "int x;\n// int y;\n"));
        app.Open("a.cs");
        app.Workbench.Copy("猫");
        app.Press("shift+down", "shift+down", "ctrl+k ctrl+c");
        Assert.AreEqual("// int x;\n// // int y;\n", app.Text);
        app.Press("ctrl+k ctrl+u");
        Assert.AreEqual("int x;\n// int y;\n", app.Text);
        app.Press("ctrl+k ctrl+u");
        Assert.AreEqual("int x;\nint y;\n", app.Text);
        Assert.AreEqual("猫", app.Workbench.Copied);
        app.Press("ctrl+c");
        Assert.AreEqual("int x;\nint y;\n", app.Workbench.Copied);
    }

    [TestMethod]
    public void A_shortcut_of_one_stroke_does_nothing_after_the_first_of_two()
    {
        using var app = new TestApp(("a.cs", "int x;\n"));
        app.Open("a.cs");
        app.Type("// ");
        app.Press("ctrl+k ctrl+z");
        Assert.AreEqual("// int x;\n", app.Text);
        app.Press("ctrl+z");
        Assert.AreEqual("int x;\n", app.Text);
        app.Press("ctrl+c");
        Assert.AreEqual("int x;\n", app.Workbench.Copied);
        Assert.AreEqual("int x;\n", app.Text);
    }

    [TestMethod]
    [DataRow("App.config", "<!-- Global -->\n")]
    [DataRow("a.runsettings", "<!-- Global -->\n")]
    [DataRow("a.sln", "# Global\n")]
    [DataRow("a.txt", "Global\n")]
    public void Ctrl_slash_adds_only_a_comment_the_file_type_has(string name, string expected)
    {
        using var app = new TestApp((name, "Global\n"));
        app.Open(name);
        app.Driver.SendKey('\x1f', TerminalModifiers.Ctrl);
        app.Tick();
        Assert.AreEqual(expected, app.Text);
    }

    [TestMethod]
    [DataRow("a.css", "a { }\n", "/* a { } */\n")]
    [DataRow("a.html", "<p>\n", "<!-- <p> -->\n")]
    public void Line_comment_keys_use_block_comments_where_the_file_type_has_only_those(string name, string text, string commented)
    {
        using var app = new TestApp((name, text));
        app.Open(name);
        foreach (var (keys, expected) in ((string, string)[])[("ctrl+/", commented), ("ctrl+/", text), ("ctrl+k ctrl+c", commented), ("ctrl+k ctrl+c", commented), ("ctrl+k ctrl+u", text), ("ctrl+k ctrl+u", text)])
        {
            app.Press(keys);
            Assert.AreEqual(expected, app.Text, keys);
        }
    }

    [TestMethod]
    [DataRow("\eA")]
    [DataRow("\e[97;4u")]
    [DataRow("\e[97;6u")]
    public void The_block_comment_key_toggles_without_typing_a_letter(string key)
    {
        using var app = new TestApp(("a.cs", "int x;\n"));
        app.Open("a.cs");
        app.Type(key);
        app.Type("値");
        Assert.AreEqual("/* 値 */int x;\n", app.Text);
        app.Type(key);
        Assert.AreEqual("値int x;\n", app.Text);
        app.Press("alt+a");
        Assert.AreEqual("値int x;\n", app.Text);
        app.Press("ctrl+a", "ctrl+c");
        Assert.AreEqual("値int x;\n", app.Workbench.Copied);
        app.Press("ctrl+home");
        app.Type("猫" + key);
        Assert.AreEqual("猫/*  */値int x;\n", app.Text);
    }

    [TestMethod]
    public void Single_stroke_printable_shortcut_drops_its_trailing_text()
    {
        using var app = new TestApp(("a.txt", "first"), ("b.txt", "second"));
        app.Open("a.txt");
        app.Workbench.ActiveTab!.IsPreview = false;
        app.Open("b.txt");
        app.Workbench.ActiveTab!.IsPreview = false;
        app.Open("a.txt");

        app.Driver.SendKey('.', TerminalModifiers.Alt);
        app.Driver.Backend.PushEvent(new TerminalTextEvent { Text = "." });
        app.Tick();
        Assert.AreEqual("b.txt", app.Workbench.ActiveTab!.Title);
        Assert.AreEqual("second", app.Text);

        app.Driver.SendKey(',', TerminalModifiers.Alt);
        app.Driver.Backend.PushEvent(new TerminalTextEvent { Text = "," });
        app.Tick();
        Assert.AreEqual("a.txt", app.Workbench.ActiveTab!.Title);
        Assert.AreEqual("first", app.Text);
    }
}
