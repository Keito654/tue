using Tue.Text;
using static Tue.Tests.Editing.MarkedText;

namespace Tue.Tests.Editing;

[TestClass]
public class CursorTests
{
    const string Words = "foo Foo food\n日本 foo 日本語\nfoo";

    static Selection From(int line, int anchor, int caret) => new(new(line, anchor), new(line, caret));
    static Selection At(int line, int column) => Selection.At(new(line, column));

    /// <summary>Reports of a mouse in the way that a terminal sends them. The button is 0 for left and 1 for middle, with 4 more for Shift and 8 for Alt.</summary>
    static void Mouse(TestApp app, int button, (int X, int Y) from, params (int X, int Y)[] to)
    {
        app.Type($"\e[<{button};{from.X + 1};{from.Y + 1}M");
        foreach (var (x, y) in to) app.Type($"\e[<{button + 32};{x + 1};{y + 1}M");
        var (lastX, lastY) = to.Length == 0 ? from : to[^1];
        app.Type($"\e[<{button};{lastX + 1};{lastY + 1}m");
    }

    [TestMethod]
    [DataRow(0, DisplayName = "left")]
    [DataRow(1, DisplayName = "middle")]
    [DataRow(2, DisplayName = "right")]
    public void A_press_on_the_tabs_does_nothing_to_the_text_when_the_last_release_got_lost(int button)
    {
        using var app = new TestApp(("a.md", "one two\nthree"), ("b.md", "x"));
        app.Open("b.md");
        app.Open("a.md");
        var (x, y) = app.Find("two");
        app.Type($"\e[<0;{x + 1};{y + 1}M");
        var editor = app.Editor;
        var before = editor.Selections;
        (x, y) = app.Find("b.md");
        app.Type($"\e[<{button};{x + 1};{y + 1}M");
        Assert.AreEqual(before, editor.Selections);
        app.Type($"\e[<32;{x + 1};{y + 4}M");
        Assert.AreEqual(before, editor.Selections);
        app.Type($"\e[<0;{x + 1};{y + 1}m");
        app.ClickLikeATerminal(x, y);
        Assert.AreEqual("x", app.Text);
    }

    [TestMethod]
    public void Ctrl_D_at_a_caret_takes_the_word_and_then_only_the_same_word()
    {
        using var app = Opened(Words);
        app.Press("ctrl+d");
        Assert.AreEqual("^foo| Foo food\n日本 foo 日本語\nfoo", app.Marked());
        app.Press("ctrl+d", "ctrl+d", "ctrl+d");
        Assert.AreEqual("^foo| Foo food\n日本 ^foo| 日本語\n^foo|", app.Marked());
        app.Type("猫");
        Assert.AreEqual("猫| Foo food\n日本 猫| 日本語\n猫|", app.Marked());
        app.Type("x");
        app.Press("ctrl+z");
        Assert.AreEqual("^foo| Foo food\n日本 ^foo| 日本語\n^foo|", app.Marked());
        app.Press("ctrl+y");
        Assert.AreEqual("猫x| Foo food\n日本 猫x| 日本語\n猫x|", app.Marked());
    }

    [TestMethod]
    public void Ctrl_D_with_a_selection_finds_parts_of_words_in_any_case()
    {
        using var app = Opened(Words);
        app.Select(From(0, 0, 3));
        app.Press("ctrl+d", "ctrl+d");
        Assert.AreEqual("^foo| ^Foo| ^foo|d\n日本 foo 日本語\nfoo", app.Marked());
        app.Press("ctrl+k ctrl+d");
        Assert.AreEqual("^foo| ^Foo| food\n日本 ^foo| 日本語\nfoo", app.Marked());
        app.Press("escape");
        app.Press("ctrl+k a");
        Assert.AreEqual("^foo| ^Foo| ^foo|d\n日本 ^foo| 日本語\n^foo|", app.Marked());
    }

    [TestMethod]
    public void Ctrl_D_follows_the_case_setting_of_the_find_bar_and_finds_lines()
    {
        using var app = Opened("a\nb\nA\nb\na\nb");
        app.Press("ctrl+f");
        app.Press("alt+c");
        app.Press("escape");
        app.Editor.Select(new Selection(new(0, 0), new(1, 1)));
        app.Press("ctrl+d");
        Assert.AreEqual("^a\nb|\nA\nb\n^a\nb|", app.Marked());
    }

    [TestMethod]
    public void Ctrl_D_with_carets_on_different_words_selects_the_words()
    {
        using var app = Opened("one two\n  ");
        app.Select(At(0, 1), At(0, 5), At(1, 1));
        app.Press("ctrl+d");
        Assert.AreEqual("^one| ^two|\n | ", app.Marked());
    }

    [TestMethod]
    public void Ctrl_U_goes_back_step_by_step_until_the_text_changes()
    {
        using var app = Opened("a a a");
        app.Press("ctrl+d", "ctrl+d", "ctrl+d", "ctrl+u");
        Assert.AreEqual("^a| ^a| a", app.Marked());
        app.Press("ctrl+u", "ctrl+u");
        Assert.AreEqual("|a a a", app.Marked());
        app.Press("ctrl+u", "end");
        app.Type("b");
        app.Press("ctrl+u");
        Assert.AreEqual("a a ab|", app.Marked());
    }

    [TestMethod]
    public void Carets_are_added_above_and_below_at_the_same_cell()
    {
        using var app = Opened("日本語の行\nab\n\tcd\nefghij");
        app.Select(At(0, 3));
        app.Press("ctrl+alt+down", "ctrl+shift+down", "ctrl+alt+down");
        Assert.AreEqual("日本語|の行\nab|\n\tcd|\nefghij|", app.Marked());
        app.Press("escape", "end", "ctrl+alt+up");
        Assert.AreEqual(1, app.Editor.Selections.Count);
        app.Press("ctrl+end", "ctrl+alt+up", "ctrl+alt+up");
        app.Type("-");
        Assert.AreEqual("日本語の行\nab-|\n\tcd-|\nefghij-|", app.Marked());
    }

    [TestMethod]
    public void Carets_move_and_delete_together_and_become_one_where_they_meet()
    {
        using var app = Opened("one two\nx\nthree four");
        app.Select(At(0, 7), At(2, 10));
        app.Press("ctrl+left", "ctrl+delete");
        Assert.AreEqual("one |\nx\nthree |", app.Marked());
        app.Press("home");
        app.Type("=");
        Assert.AreEqual("=|one \nx\n=|three ", app.Marked());
        app.Press("end", "shift+ctrl+left");
        Assert.AreEqual("=|one ^\nx\n=|three ^", app.Marked());
        app.Press("up");
        Assert.AreEqual("|=one \nx|\n=three ", app.Marked());
        app.Press("up");
        Assert.AreEqual("|=|one \nx\n=three ", app.Marked());
        app.Press("up");
        Assert.AreEqual("|=one \nx\n=three ", app.Marked());
    }

    [TestMethod]
    public void Line_keys_work_at_every_caret_as_one_step()
    {
        using var app = Opened("one\ntwo\nthree\nfour");
        app.Select(At(0, 1), At(2, 2));
        app.Press("ctrl+/");
        Assert.AreEqual("// o|ne\ntwo\n// th|ree\nfour", app.Marked());
        app.Press("ctrl+z", "alt+down");
        Assert.AreEqual("two\no|ne\nfour\nth|ree", app.Marked());
        app.Press("ctrl+z", "tab");
        Assert.AreEqual("o   |ne\ntwo\nth  |ree\nfour", app.Marked());
        app.Press("ctrl+z", "enter");
        Assert.AreEqual("o\n|ne\ntwo\nth\n|ree\nfour", app.Marked());
        app.Press("ctrl+z", "ctrl+k k");
        Assert.AreEqual("t|wo\nfo|ur", app.Marked());
        app.Press("ctrl+z");
        Assert.AreEqual("o|ne\ntwo\nth|ree\nfour", app.Marked());
    }

    [TestMethod]
    public void Copied_selections_go_to_as_many_carets_again()
    {
        using var app = Opened("one two\nthree\n\n");
        app.Select(From(0, 0, 3), new(new(0, 4), new(1, 5)));
        app.Press("ctrl+c");
        Assert.AreEqual("one\ntwo\nthree", app.Workbench.Copied);
        app.Select(At(2, 0), At(3, 0));
        app.Press("ctrl+v");
        Assert.AreEqual("one two\nthree\none|\ntwo\nthree|", app.Marked());
        app.Press("ctrl+z");
        app.Select(At(3, 0));
        app.Press("ctrl+v");
        Assert.AreEqual("one two\nthree\n\none\ntwo\nthree|", app.Marked());
    }

    [TestMethod]
    public void A_text_with_as_many_lines_as_carets_gives_each_caret_a_line()
    {
        using var app = Opened("a\nb\nc");
        app.Select(At(0, 1), At(1, 1), At(2, 1));
        app.Type("\e[200~1\n2\n3\n\e[201~");
        Assert.AreEqual("a1|\nb2|\nc3|", app.Marked());
        app.Type("\e[200~1\n2\e[201~");
        Assert.AreEqual("a11\n2|\nb21\n2|\nc31\n2|", app.Marked());
    }

    [TestMethod]
    public void Lines_without_a_selection_are_copied_and_cut_once_each()
    {
        using var app = Opened("one\ntwo\nthree");
        app.Select(At(0, 1), At(0, 2), At(2, 2));
        app.Press("ctrl+c");
        Assert.AreEqual("one\nthree\n", app.Workbench.Copied);
        app.Press("ctrl+x");
        Assert.AreEqual("|two|", app.Marked());
    }

    [TestMethod]
    public void A_copied_line_is_pasted_above_the_line_of_the_caret()
    {
        using var app = Opened("one\ntwo");
        app.Select(At(0, 1));
        app.Press("ctrl+c", "down", "ctrl+v");
        Assert.AreEqual("one\none\nt|wo", app.Marked());
    }

    [TestMethod]
    public void Selected_lines_get_a_caret_at_their_ends()
    {
        using var app = Opened("one\n日本\n\nfour");
        app.Editor.Select(new Selection(new(0, 1), new(3, 2)));
        app.Press("shift+alt+i");
        Assert.AreEqual("one|\n日本|\n|\nfo|ur", app.Marked());
    }

    [TestMethod]
    public void Alt_click_adds_a_caret_and_takes_it_away_again()
    {
        using var app = Opened("one two\n日本語");
        var (x, y) = app.Find("one two");
        Mouse(app, 8, (x + 4, y + 1));
        Assert.AreEqual("|one two\n日本|語", app.Marked());
        Mouse(app, 8, (x + 7, y));
        Assert.AreEqual("|one two|\n日本|語", app.Marked());
        Thread.Sleep(600);
        Mouse(app, 8, (x + 4, y + 1));
        Assert.AreEqual("|one two|\n日本語", app.Marked());
        Mouse(app, 0, (x + 1, y));
        Assert.AreEqual("o|ne two\n日本語", app.Marked());
    }

    [TestMethod]
    public void Alt_drag_and_alt_double_click_add_a_selection()
    {
        using var app = Opened("one two\nthree four");
        var (x, y) = app.Find("one two");
        Mouse(app, 8, (x + 4, y), (x + 6, y), (x + 7, y));
        Assert.AreEqual("|one ^two|\nthree four", app.Marked());
        Mouse(app, 8, (x + 7, y + 1));
        Mouse(app, 8, (x + 7, y + 1));
        Assert.AreEqual("|one ^two|\nthree ^four|", app.Marked());
        Mouse(app, 8, (x - 4, y + 1));
        Assert.AreEqual("|one ^two|\n^three four|", app.Marked());
    }

    [TestMethod]
    public void Shift_alt_drag_selects_a_block_and_leaves_out_lines_that_are_too_short()
    {
        using var app = Opened("日本語の行です\nab\n0123456789\nxyz123");
        var (x, y) = app.Find("0123456789");
        app.Select(At(0, 2));
        Mouse(app, 12, (x + 6, y + 1));
        Assert.AreEqual("日本^語|の行です\nab\n0123^45|6789\nxyz1^23|", app.Marked());
        Mouse(app, 1, (x + 8, y + 1), (x + 20, y), (x + 6, y));
        Assert.AreEqual("日本語の行です\nab\n012345|67^89\nxyz123|", app.Marked().Replace("^xyz", "xyz"));
        Mouse(app, 1, (x + 30, y), (x + 40, y + 1));
        Assert.AreEqual("日本語の行です\nab\n0123456789|\nxyz123|", app.Marked());
    }

    [TestMethod]
    public void The_keyboard_selects_a_block_too()
    {
        using var app = Opened("abcd\ne\nfghi");
        app.Select(At(0, 2));
        app.Press("ctrl+shift+alt+down", "ctrl+shift+alt+down", "ctrl+shift+alt+right");
        Assert.AreEqual("ab^c|d\ne\nfg^h|i", app.Marked());
        app.Press("ctrl+shift+alt+left", "ctrl+shift+alt+left", "ctrl+shift+alt+up");
        Assert.AreEqual("a|b^cd\ne|\nfghi", app.Marked());
        app.Type("-");
        Assert.AreEqual("a-|cd\ne-|\nfghi", app.Marked());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void A_block_that_starts_on_the_empty_line_at_the_end_goes_on_when_that_line_is_hidden(bool wraps)
    {
        using var app = Opened("aaaaaaa\nbbbbbbb\ncc|c\n", $$"""{ "editor": { "showTrailingNewline": false, "wordWrap": {{(wraps ? "true" : "false")}} } }""");
        var (x, y) = app.Find("aaaaaaa");
        app.Press("ctrl+x");
        Assert.AreEqual("aaaaaaa\nbbbbbbb\n|", app.Marked());
        Mouse(app, 1, (x + 5, y + 2), (x + 3, y + 1), (x + 3, y), (x + 2, y));
        Assert.AreEqual("aa|aaa^aa\nbb|bbb^bb\n", app.Marked());
        app.Press("ctrl+shift+alt+right");
        Assert.AreEqual("aaa|aa^aa\nbbb|bb^bb\n", app.Marked());
    }

    [TestMethod]
    public void Escape_leaves_the_first_selection_and_then_its_caret()
    {
        using var app = Opened("a a");
        app.Press("ctrl+d", "ctrl+d", "escape");
        Assert.AreEqual("^a| a", app.Marked());
        app.Press("escape");
        Assert.AreEqual("a| a", app.Marked());
    }

    [TestMethod]
    public void Added_carets_go_past_folded_lines()
    {
        using var app = Opened("if {\n    x\n}\nend");
        app.Press("ctrl+k [", "ctrl+alt+down");
        app.Type("-");
        Assert.AreEqual("-|if {\n    x\n-|}\nend", app.Marked());
    }

    [TestMethod]
    public void Added_carets_keep_their_cell_in_wrapped_lines()
    {
        var wide = string.Concat(Enumerable.Repeat("長い行 ", 40));
        using var app = Opened($"{wide}\nab\n{wide}", """{ "editor": { "wordWrap": true } }""");
        app.Select(At(0, 120));
        app.Press("ctrl+alt+down", "ctrl+alt+down");
        CollectionAssert.AreEqual(new[] { At(0, 120), At(1, 2), At(2, 120) }, app.Editor.Selections.ToArray());
    }

    [TestMethod]
    public void Alt_enter_in_the_find_bar_selects_every_match()
    {
        using var app = new TestApp(Tue.App.KeyEncoding.Kitty, ("a.cs", "猫と猫\nねこ猫"));
        app.Open("a.cs");
        app.Press("ctrl+f");
        app.Type("猫");
        app.Press("alt+enter");
        app.Type("犬");
        Assert.AreEqual("犬|と犬|\nねこ犬|", app.Marked());
    }

    [TestMethod]
    [DataRow(10_000, false)]
    [DataRow(10_001, true)]
    public void Matches_that_are_left_out_are_not_kept_secret(int matches, bool isTold)
    {
        const string message = "先頭の 10,000 件だけを選びました。すべて変えるには置換 (Ctrl+R) を使ってください";
        using var app = Opened(string.Concat(Enumerable.Repeat("foo\n", matches)));
        app.Press("ctrl+k a");
        Assert.HasCount(10_000, app.Editor.Selections);
        Assert.AreEqual(isTold, app.Screen.Contains(message));
        app.Press("escape", "ctrl+f");
        app.Workbench.Info("");
        app.Press("ctrl+k a");
        Assert.HasCount(10_000, app.Editor.Selections);
        Assert.AreEqual(isTold, app.Screen.Contains(message), "From the box to search in.");
    }

    [TestMethod]
    public void The_terminal_shows_the_main_caret_or_one_that_can_be_seen()
    {
        using var app = Opened(string.Join('\n', Enumerable.Range(0, 100).Select(i => $"行{i}")));
        app.Select(At(50, 1), At(2, 1), At(51, 0));
        app.Editor.ScrollTo(45, 0);
        app.Tick();
        var main = app.Find("行50");
        Assert.AreEqual((main.X + 2, main.Y), app.Cursor);
        app.Editor.ScrollTo(0, 0);
        app.Tick();
        var other = app.Find("行2");
        Assert.AreEqual((other.X + 2, other.Y), app.Cursor);
        app.Type("x");
        Assert.AreEqual(0, app.Editor.TopRow);
        Assert.AreEqual("行x2", app.Editor.Document.Buffer[2]);
    }

    [TestMethod]
    public void The_status_bar_counts_the_carets()
    {
        using var app = Opened("a a a");
        app.Press("ctrl+d", "ctrl+d", "ctrl+d");
        app.Find("(3 カーソル)");
    }

    [TestMethod]
    [DataRow(0, 1, "^one| two\n^one| two")]
    [DataRow(1, 3, "^one| two\n^one| two")]
    [DataRow(1, 5, "one two\none t|wo")]
    public void A_right_click_keeps_the_selections_that_it_hits(int line, int column, string after)
    {
        using var app = Opened("^one| two\n^one| two");
        var (x, y) = app.Find("one two");
        app.Type($"\e[<2;{x + column + 1};{y + line + 1}M\e[<2;{x + column + 1};{y + line + 1}m");
        Assert.AreEqual(after, app.Marked());
        app.Find("コピー");
    }
}
