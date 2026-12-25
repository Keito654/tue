using Tue.App;
using Tue.Editing;
using Tue.Tests.SourceControl;
using Tue.Text;

namespace Tue.Tests.Editing;

[TestClass]
public class FindBarTests
{
    /// <summary>One file without the sidebar, in an editor with this many columns.</summary>
    static TestApp Opened(string text, int columns = 60, params (string Path, string Text)[] files)
    {
        var app = new TestApp(columns + 2, 19, [("a.txt", text), .. files]);
        app.Workbench.ShowSidebar(false);
        app.Open("a.txt");
        return app;
    }

    [TestMethod]
    public void The_box_lies_over_the_text_without_moving_it()
    {
        using var app = Opened("main main\nmain\nmain");
        app.Press("ctrl+f");
        app.Type("main");
        CollectionAssert.AreEqual(new[]
        {
            "  1  main main     ╭──────────────────────────────────────╮",
            "  2  main          │ › main           Aa ab .*  1/4 ▲ ▼ ✕ │",
            "  3  main          ╰──────────────────────────────────────╯",
        }, app.Rows()[..3]);
        app.Press("enter");
        Assert.Contains("2/4 ▲ ▼ ✕", app.Screen);
        app.Type("x");
        Assert.Contains("Aa ab .*  0/0 ✕", app.Screen);
        app.Press("backspace");
        app.ClickOn("▲");
        Assert.Contains("1/4", app.Screen);
        app.ClickOn("Aa");
        app.Press("ctrl+a");
        app.Type("MAIN");
        Assert.Contains("0/0", app.Screen);
        var (x, y) = app.Find("0/0 ✕");
        app.Driver.Click(x + 4, y);
        app.Tick();
        Assert.DoesNotContain("╭", string.Concat(app.Rows()));
        Assert.AreEqual("  1  main main", app.Rows()[0]);
        app.Type("!");
        Assert.Contains("!", app.Text);
    }

    [TestMethod]
    [DataRow("ctrl+f")]
    [DataRow("ctrl+r")]
    public void The_word_at_the_caret_goes_into_the_field(string key)
    {
        using var app = Opened("one two\n+ two\ntwo");
        app.Editor.GoTo(new(1, 4));
        app.Press(key);
        Assert.MatchesRegex("[›⌄] two .* 2/3 ▲", app.Screen);
        app.Press("escape");
        Assert.AreEqual(Selection.At(new(1, 4)), app.Editor.Selection, "The caret stays where it was.");
        app.Press(key, "enter");
        Assert.AreEqual(new Position(2, 0), app.Editor.Selection.Span.Start);
        app.Press("escape");
        app.Editor.GoTo(new(0, 4));
        app.Press(key);
        Assert.Contains("1/3", app.Screen);
        app.Press("enter");
        Assert.Contains("2/3", app.Screen);
        app.Press("escape");
        app.Editor.GoTo(new(0, 1));
        app.Press(key);
        Assert.MatchesRegex("[›⌄] one .* 1/1 ▲", app.Screen);
        app.Press("escape");
        app.Editor.GoTo(new(1, 0));
        app.Press(key);
        Assert.MatchesRegex("[›⌄] one .* 1 件 ▲", app.Screen, "There is no word here.");
        app.Type("two");
        Assert.MatchesRegex("[›⌄] two .* 2/3 ▲", app.Screen);
    }

    [TestMethod]
    public void What_is_selected_is_no_pattern()
    {
        using var app = Opened("axb a.b");
        app.Press("ctrl+f");
        app.ClickOn(".*");
        app.Press("escape");
        app.Editor.GoTo(new(0, 4), new(0, 7));
        app.Press("ctrl+f");
        Assert.Contains("1/1", app.Screen);
    }

    [TestMethod]
    public void The_arrow_opens_the_row_to_replace()
    {
        using var app = Opened("one one\none");
        app.Press("ctrl+f");
        app.Type("one");
        app.ClickOn("› one");
        CollectionAssert.AreEqual(new[]
        {
            "╭──────────────────────────────────────╮",
            "│ ⌄ one            Aa ab .*  1/3 ▲ ▼ ✕ │",
            "│   置換               ⟳ 置換 ⟳ すべて │",
            "╰──────────────────────────────────────╯",
        }, app.Rows()[..4].Select(row => row[row.IndexOfAny(['╭', '│', '╰'])..]).ToArray());
        app.Type("二");
        app.ClickOn("⟳ 置換");
        Assert.AreEqual("二 one\none", app.Text);
        app.ClickOn("⟳ すべて");
        Assert.AreEqual("二 二\n二", app.Text);
        Assert.Contains("│   2 件を置換しました", app.Screen);
        app.ClickOn("⌄ one");
        Assert.DoesNotContain("すべて", app.Screen);
        app.Type("x");
        Assert.Contains("› onex", app.Screen);
        Assert.AreEqual("二 二\n二", app.Text);
    }

    [TestMethod]
    public void Whole_words_are_found_and_replaced()
    {
        using var app = Opened("cat concat cat_1\nCat 猫cat");
        app.Press("ctrl+f");
        app.Type("cat");
        Assert.Contains("1/5", app.Screen);
        app.Press("alt+w");
        Assert.Contains("1/2", app.Screen);
        app.ClickOn("Aa");
        Assert.Contains("1/1", app.Screen);
        app.ClickOn("ab");
        Assert.Contains("1/4", app.Screen);
        app.Press("alt+c", "alt+w");
        app.ClickOn("› cat");
        app.Type("dog");
        app.ClickOn("⟳ すべて");
        Assert.AreEqual("dog concat cat_1\ndog 猫cat", app.Text);
    }

    [TestMethod]
    public void A_bad_pattern_says_so_on_its_own_row()
    {
        using var app = Opened("one");
        app.Press("ctrl+f");
        app.ClickOn(".*");
        app.Type("(");
        Assert.Contains("│   正規表現が正しくありません", app.Screen);
        app.Type("o)");
        Assert.DoesNotContain("正規表現", app.Screen);
        Assert.Contains("1/1", app.Screen);
    }

    [TestMethod]
    public void The_composing_text_of_an_ime_appears_at_the_end_of_the_input()
    {
        using var app = Opened("");
        app.Press("ctrl+f");
        var (x, y) = app.Find("› 検索");
        Assert.AreEqual((x + 2, y), app.Cursor);
        app.Type("日本ﾊﾞ");
        Assert.AreEqual((x + 2 + 6, y), app.Cursor);
        app.Type(string.Concat(Enumerable.Repeat("語", 30)));
        var cursor = app.Cursor ?? default;
        Assert.AreEqual(y, cursor.Y);
        Assert.IsLessThan(app.Find("Aa").X, cursor.X);
    }

    [TestMethod]
    public void Wide_characters_at_its_edge_stay_whole()
    {
        using var app = Opened(string.Join('\n', Enumerable.Repeat(string.Concat(Enumerable.Repeat("あ", 40)), 8)));
        var before = app.Rows();
        app.Press("ctrl+f");
        foreach (var key in (string[])["い", "あ"]) app.Type(key);
        app.Press("backspace");
        app.Type("え");
        app.Press("escape");
        CollectionAssert.AreEqual(before, app.Rows(), app.Screen);
        app.Press("ctrl+f");
        var beside = app.Rows()[1].Split('│')[0].Trim();
        app.Type("お");
        Assert.AreEqual(beside, app.Rows()[1].Split('│')[0].Trim());
        Assert.StartsWith("2  あああああ", beside);
    }

    [TestMethod]
    [DataRow(33, "│ › main   Aa ab .*  1/4 ▲ ▼ ✕ │")]
    [DataRow(22, "│ › ain   1/4 ▲ ▼ ✕ │")]
    [DataRow(18, "│ › ain   ▲ ▼ ✕ │")]
    [DataRow(13, "│ › in   ✕ │")]
    public void What_does_not_fit_goes_before_the_text(int columns, string row)
    {
        using var app = Opened("main main\nmain\nmain", columns);
        app.Press("ctrl+f");
        app.Type("main");
        Assert.EndsWith(row, app.Rows()[1]);
    }

    [TestMethod]
    public void Every_group_has_its_own_box()
    {
        using var app = Opened("one\ntwo", 100, ("b.txt", "two"));
        app.Press("ctrl+\\");
        app.Press("ctrl+f");
        app.Type("two");
        var group = app.Workbench.Editors.Active.Bounds;
        var (x, y) = app.Find("› two");
        Assert.AreEqual((group.Right - 1 - 40 + 2, group.Y + TabStrip.Rows + 1), (x, y));
        app.ClickOn("one");
        app.Press("ctrl+f");
        app.Type("one");
        Assert.Contains("› two", app.Rows()[1]);
        Assert.Contains("› one", app.Rows()[1]);
    }

    [TestMethod]
    public void A_match_does_not_hide_under_the_box()
    {
        using var app = Opened(string.Join('\n', Enumerable.Range(0, 60).Select(i => i == 30 ? new string(' ', 40) + "needle" : $"line {i}")));
        app.Editor.ScrollTo(30, 0);
        app.Tick();
        app.Press("ctrl+f");
        app.Type("needle");
        Assert.HasCount(2, app.Screen.Split("needle")[1..], app.Screen);
    }
}
