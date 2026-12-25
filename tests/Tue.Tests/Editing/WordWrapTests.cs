using Tue.App;
using Tue.Editing;
using Tue.Tests.SourceControl;
using Tue.Text;

namespace Tue.Tests.Editing;

[TestClass]
public class WordWrapTests
{
    const string On = """{ "editor": { "wordWrap": true } }""", Off = """{ "editor": { "wordWrap": false } }""";

    const string Fox = "The quick brown foxy jumps over the lazy dog";

    /// <summary>An editor with 20 cells for text.</summary>
    static TestApp Opened(string text, string path = "a.txt", string settings = On)
    {
        var app = new TestApp(30, 17, (".settings/settings.json", settings), (path, text));
        app.Workbench.ShowSidebar(false);
        app.Open(path);
        return app;
    }

    static void ChangeSettings(TestApp app, string settings)
    {
        app.Open(".settings/settings.json");
        app.Press("ctrl+a");
        app.Driver.SendPaste(settings);
        app.Press("ctrl+s", "ctrl+w");
        app.Open("a.txt");
    }

    static void AssertRows(TestApp app, params string[] rows) => CollectionAssert.AreEqual(rows, app.RowsOf(app.Editor)[..rows.Length], app.Screen);
    static (Position Caret, int X, int Y) Place(TestApp app) => app.Cursor is var (x, y) ? (app.Editor.Caret, x - app.Editor.Bounds.X - 5, y - app.Editor.Bounds.Y) : throw new AssertFailedException($"No cursor:\n{app.Screen}");

    [TestMethod]
    [DataRow(Fox, "The quick brown foxy", "jumps over the lazy", "dog")]
    [DataRow("see 0123456789012345678901234567890 end", "see", "01234567890123456789", "01234567890 end")]
    [DataRow("あいうえおかきくけこ。さ", "あいうえおかきくけ", "こ。さ")]
    [DataRow("あいうえおかきくけ「こ」", "あいうえおかきくけ", "「こ」")]
    [DataRow("aあいうえおかきくけこ", "aあいうえおかきくけ", "こ")]
    [DataRow("The quick browns fox jumps\tover", "The quick browns fox", "jumps   over")]
    [DataRow("0123456789012345\ttabbed", "0123456789012345", "tabbed")]
    public void Long_lines_continue_on_the_next_row(string text, params string[] rows)
    {
        using var app = Opened(text + "\nnext");
        AssertRows(app, ["  1  " + rows[0], .. rows[1..].Select(row => "     " + row), "  2  next", ""]);
    }

    [TestMethod]
    [DataRow("a.md", "{ }", true)]
    [DataRow("a.txt", "{ }", false)]
    [DataRow("a.md", """{ "editor": { "languageOverrides": { "csharp": { "wordWrap": true } } } }""", true)]
    [DataRow("a.md", """{ "editor": { "languageOverrides": { "markdown": { "wordWrap": false } } } }""", false)]
    [DataRow("a.md", """{ "editor": { "languageOverrides": { "markdown": { } } } }""", false)]
    [DataRow("a.md", """{ "editor": { "wordWrap": true, "languageOverrides": { "markdown": { } } } }""", true)]
    [DataRow("a.md", """{ "editor": { "wordWrap": true, "languageOverrides": { "markdown": { "wordWrap": false } } } }""", false)]
    [DataRow("a.cs", """{ "editor": { "languageOverrides": { "csharp": { "wordWrap": true } } } }""", true)]
    [DataRow("a.log", """{ "editor": { "languageOverrides": { "log": { "wordWrap": true } } } }""", true)]
    public void A_language_can_have_its_own_setting(string path, string settings, bool wraps)
    {
        using var app = Opened(Fox, path, settings);
        app.WaitFor(() => app.RowsOf(app.Editor)[1].Contains("jumps over") == wraps, "the language to be known");
        // The key changes what is on the screen, whichever setting that comes from.
        app.Press("alt+z");
        Assert.AreEqual(!wraps, app.RowsOf(app.Editor)[1].Contains("jumps over"), app.Screen);
        app.Press("alt+z");
        Assert.AreEqual(wraps, app.RowsOf(app.Editor)[1].Contains("jumps over"), app.Screen);
    }

    [TestMethod]
    public void A_language_can_also_wrap_elsewhere_and_surround_with_other_characters()
    {
        using var app = Opened("one two three", "a.md", """{ "editor": { "autoSurround": { "extraPairs": [["%", "%"]] }, "languageOverrides": { "markdown": { "wordWrap": true, "wordWrapColumn": 6, "wordWrapBreak": "character", "autoSurround": { "extraPairs": [["*", "*"]] } } } } }""");
        AssertRows(app, "  1  one tw", "     o thre", "     e");
        app.Press("ctrl+shift+right");
        app.Type("*");
        app.Type("%");
        Assert.AreEqual("*%one%* two three", app.Text);
    }

    [TestMethod]
    public void Only_the_display_changes()
    {
        using var app = Opened(Fox + "\n");
        Assert.IsFalse(app.Editor.Document.IsDirty);
        Assert.AreEqual(Fox + "\n", app.Editor.Copied.Text);
        app.Press("end");
        app.Type("!");
        app.Press("ctrl+s");
        Assert.AreEqual(Fox + "!\n", app.Read("a.txt"));
    }

    [TestMethod]
    public void Lines_stay_on_one_row_by_default()
    {
        using var app = Opened(Fox + "\nnext", settings: "{}");
        AssertRows(app, "  1  The quick brown foxy j", "  2  next", "");
    }

    [TestMethod]
    public void Up_and_down_move_by_one_row_and_keep_the_cell()
    {
        using var app = Opened("one 01234567890123456789 " + Fox);
        AssertRows(app, "  1  one", "     01234567890123456789", "     The quick brown foxy", "     jumps over the lazy", "     dog");
        app.Editor.GoTo(new(0, 22));
        Assert.AreEqual((new Position(0, 22), 18, 1), Place(app));
        (Position, int, int)[] rows = [(new(0, 3), 3, 0), (new(0, 22), 18, 1), (new(0, 43), 18, 2), (new(0, 64), 18, 3), (new(0, 69), 3, 4)];
        app.Press("up");
        Assert.AreEqual(rows[0], Place(app));
        foreach (var row in rows[1..]) { app.Press("down"); Assert.AreEqual(row, Place(app)); }
        foreach (var row in rows[..^1].Reverse()) { app.Press("up"); Assert.AreEqual(row, Place(app)); }
    }

    [TestMethod]
    public void Left_and_right_go_through_the_rows_and_on_to_the_next_line()
    {
        using var app = Opened(Fox + "\nnext");
        app.Editor.GoTo(new(0, 20));
        Assert.AreEqual((new Position(0, 20), 20, 0), Place(app));
        app.Press("right");
        Assert.AreEqual((new Position(0, 21), 0, 1), Place(app));
        app.Press("left");
        Assert.AreEqual((new Position(0, 20), 20, 0), Place(app));
        app.Press("end");
        Assert.AreEqual((new Position(0, 44), 3, 2), Place(app));
        app.Press("right");
        Assert.AreEqual((new Position(1, 0), 0, 3), Place(app));
        app.Press("left");
        Assert.AreEqual((new Position(0, 44), 3, 2), Place(app));
    }

    [TestMethod]
    public void The_mouse_reaches_every_row()
    {
        using var app = Opened("one 01234567890123456789 two\nnext");
        app.ClickOn("two");
        Assert.AreEqual((new Position(0, 25), 0, 2), Place(app));
        app.Driver.Click(21, 4);
        app.Tick();
        Assert.AreEqual((new Position(0, 3), 3, 0), Place(app));
        app.Driver.Click(21, 6);
        app.Tick();
        Assert.AreEqual((new Position(0, 28), 3, 2), Place(app));
    }

    [TestMethod]
    public void A_wrapped_line_folds_from_its_first_row()
    {
        using var app = Opened("def quick_brown_fox(jumps, over):\n    a\n    b\nend", "a.py");
        string[] open = ["  1  def", "     quick_brown_fox(jump", "     s, over):", "  2      a", "  3      b", "  4  end"];
        AssertRows(app, open);
        app.Point(4, 5);
        AssertRows(app, ["  1⌄ def", .. open[1..]]);
        app.Driver.Click(4, 5);
        app.Tick();
        Assert.AreEqual(new Selection(new(0, 0), new(1, 0)), app.Editor.Selection);

        app.Driver.Click(4, 4);
        app.Tick();
        AssertRows(app, "  1› def", "     quick_brown_fox(jump", "     s, over): ⋯ 2 行", "  4  end", "");
        app.Editor.GoTo(new(0, 33));
        app.Press("right");
        Assert.AreEqual((new Position(3, 0), 0, 3), Place(app));
        app.Press("left");
        Assert.AreEqual((new Position(0, 33), 9, 2), Place(app));
    }

    [TestMethod]
    public void Everything_can_be_selected_while_the_last_line_is_folded()
    {
        using var app = Opened("def quick_brown_fox(jumps, over):\n    a", "a.py");
        app.Press("ctrl+k [", "ctrl+a");
        AssertRows(app, "  1› def", "     quick_brown_fox(jump", "     s, over): ⋯ 1 行", "");
        app.Press("backspace");
        Assert.AreEqual("", app.Text);
    }

    [TestMethod]
    public void The_caret_stays_on_its_row_of_the_screen_when_the_width_changes()
    {
        using var app = Opened(string.Concat(Enumerable.Range(0, 1000).Select(i => $"{i:000} ")));
        app.Editor.GoTo(new(0, 2000));
        app.Press("up", "up");
        var (caret, _, y) = Place(app);
        foreach (var columns in new[] { 60, 20, 28 })
        {
            app.Resize(columns + 2, 17);
            Assert.AreEqual((caret, y), (Place(app).Caret, Place(app).Y), $"{columns} columns");
        }
    }

    [TestMethod]
    public void The_top_row_stays_when_the_width_changes_and_the_caret_is_elsewhere()
    {
        using var app = Opened(string.Concat(Enumerable.Range(0, 1000).Select(i => $"{i:000} ")));
        app.Editor.ScrollTo(100, 0);
        app.Tick();
        AssertRows(app, "     500 501 502 503 504");
        app.Resize(50, 17);
        AssertRows(app, "     500 501 502 503 504 505 506 507 508 509");
    }

    [TestMethod]
    public void The_setting_applies_when_it_is_saved()
    {
        using var app = Opened(Fox + "\nnext", settings: Off);
        app.Press("end");
        Assert.IsGreaterThan(0, app.Editor.LeftCell);
        ChangeSettings(app, On);
        Assert.AreEqual((new Position(0, 44), 3, 0), Place(app));
        app.Press("ctrl+home");
        AssertRows(app, "  1  The quick brown foxy", "     jumps over the lazy", "     dog", "  2  next");
        ChangeSettings(app, Off);
        AssertRows(app, "  1  The quick brown foxy j", "  2  next", "");
    }

    [TestMethod]
    public void Alt_z_toggles_every_open_file_until_the_setting_itself_changes()
    {
        string[] wrapped = ["  1  The quick brown foxy", "     jumps over the lazy", "     dog", "  2  next"], unwrapped = ["  1  The quick brown foxy j", "  2  next", ""];
        using var app = Opened(Fox + "\nnext", settings: Off);
        app.Write("b.txt", Fox + "\nnext");
        app.Open("b.txt");
        app.Open("a.txt");
        app.Press("alt+z");
        AssertRows(app, wrapped);
        app.Open("b.txt");
        AssertRows(app, wrapped);
        app.Press("alt+z");
        AssertRows(app, unwrapped);
        app.Open("a.txt");
        AssertRows(app, unwrapped);
        app.Press("alt+z");
        AssertRows(app, wrapped);
        Assert.AreEqual(Off, app.Read(".settings/settings.json"));
        ChangeSettings(app, Off);
        AssertRows(app, wrapped);
        Assert.IsTrue(app.Workbench.ChangeSettings(("editor.lineNumbers", true)));
        app.Tick();
        AssertRows(app, wrapped);
        Assert.IsTrue(app.Workbench.ChangeSettings(("editor.wordWrap", false)));
        app.Tick();
        AssertRows(app, unwrapped);
        app.Press("alt+z");
        ChangeSettings(app, Off.Replace("false", "true"));
        AssertRows(app, wrapped);
        ChangeSettings(app, Off);
        AssertRows(app, unwrapped);
    }

    [TestMethod]
    public void Alt_z_on_a_language_with_its_own_setting_lasts_until_that_one_changes()
    {
        using var app = Opened(Fox, "a.md", "{ }");
        bool Wraps() => app.RowsOf(app.Editor)[1].Contains("jumps over");
        app.WaitFor(Wraps, "the language to be known");
        app.Press("alt+z");
        foreach (var other in new[] { "editor.lineNumbers", "editor.wordWrap" })
        {
            Assert.IsTrue(app.Workbench.ChangeSettings((other, true)));
            app.Tick();
            Assert.IsFalse(Wraps(), other);
        }
        Assert.IsTrue(app.Workbench.ChangeSettings(("editor.languageOverrides.markdown.wordWrap", true)));
        app.Tick();
        Assert.IsTrue(Wraps());
    }

    [TestMethod]
    public void The_view_menu_toggles_it()
    {
        using var app = Opened(Fox + "\nnext", settings: Off);
        app.Resize(62, 33);
        app.Press("alt+v");
        app.ClickOn("右端での折り返しの切り替え");
        app.Resize(30, 17);
        AssertRows(app, "  1  The quick brown foxy", "     jumps over the lazy", "     dog", "  2  next");
    }

    [TestMethod]
    public void Nothing_scrolls_sideways()
    {
        using var app = Opened(Fox + "\nnext");
        app.Editor.ScrollTo(0, 10);
        Assert.AreEqual(0, app.Editor.LeftCell);
        app.Editor.GoTo(new(0, 20));
        Assert.AreEqual(0, app.Editor.LeftCell);
    }

    [TestMethod]
    public void The_cursor_stays_in_sight_while_typing_over_the_edge()
    {
        using var app = Opened("The quick brown foxy");
        app.Press("end");
        Assert.AreEqual((new Position(0, 20), 20, 0), Place(app));
        app.Type(" ");
        Assert.AreEqual((new Position(0, 21), 1, 1), Place(app));
        app.Type("j");
        Assert.AreEqual((new Position(0, 22), 1, 1), Place(app));
    }

    [TestMethod]
    public void Rows_get_shorter_when_the_line_numbers_need_more_room()
    {
        using var app = Opened(Fox + string.Concat(Enumerable.Repeat("\n", 98)));
        AssertRows(app, "  1  The quick brown foxy");
        app.Press("enter", "up");
        AssertRows(app, "   1", "   2  The quick brown", "      foxy jumps over the");
    }

    [TestMethod]
    public void Joining_lines_keeps_the_caret_on_its_row_of_the_screen()
    {
        using var app = Opened(string.Join('\n', Enumerable.Repeat(Fox, 20)));
        app.Editor.GoTo(new(10, 0));
        var y = Place(app).Y;
        app.Press("backspace");
        Assert.AreEqual((new Position(9, 44), 3, y), Place(app));
    }

    [TestMethod]
    public void Pasting_over_a_selection_does_not_scroll()
    {
        using var app = Opened(string.Join('\n', Enumerable.Repeat(Fox, 20)));
        app.Editor.GoTo(new(10, 21), new(10, 26));
        var top = app.Editor.TopRow;
        app.Driver.SendPaste("1\n2\n3");
        app.Tick();
        Assert.AreEqual(top, app.Editor.TopRow);
    }

    [TestMethod]
    public void Found_text_is_marked_on_every_row()
    {
        using var app = Opened("lazy fox " + Fox);
        app.Press("ctrl+f");
        app.Type("lazy");
        // The box would cover it in such a narrow window.
        app.Workbench.Editors.Active.Find.View.IsVisible = false;
        app.Tick();
        var (x, y) = app.Find("the lazy dog");
        var marked = Enumerable.Range(0, 12).Where(i => app.Driver.Screen[x + i, y].Style.TryGetBackground(out var color) && Palette.MatchText.TryGetBackground(out var match) && color == match);
        Assert.AreEqual("4 5 6 7", string.Join(' ', marked));
    }

    [TestMethod]
    public void A_popup_opens_below_its_row_and_follows_it()
    {
        using var app = Opened(Fox + "\nnext");
        app.Editor.GoTo(new(0, 26));
        app.Editor.ShowPopup(new RowList { IsPopup = true, Count = () => 1, Draw = (buffer, _, area, style) => CellText.Write(buffer, area.X + 1, area.Y, "popup", style) }, new(0, 26), 8);
        app.Tick();
        Assert.AreEqual((app.Editor.Bounds.X + 5 + 5, app.Editor.Bounds.Y + 3), app.Find("popup"));
        app.Resize(50, 17);
        Assert.AreEqual((app.Editor.Bounds.X + 5 + 26, app.Editor.Bounds.Y + 2), app.Find("popup"));
    }

    [TestMethod]
    public void Code_in_the_Markdown_preview_still_scrolls_sideways()
    {
        using var app = Opened($"```\n{Fox}\n```\n", "a.md");
        app.Press("ctrl+k shift+v");
        app.WaitFor(() => app.Screen.Contains("The quick") && !app.Screen.Contains("```"), "the preview");
        Assert.DoesNotContain("over", app.Screen);
        app.Press("end");
        Assert.IsGreaterThan(0, app.Editor.LeftCell);
    }
}
