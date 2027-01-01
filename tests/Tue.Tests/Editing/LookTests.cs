using Tue.App;
using Tue.Editing;
using Tue.Tests.SourceControl;
using Tue.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Tests.Editing;

[TestClass]
public class LookTests
{
    const int Left = 1, Top = 4;

    static TestApp Opened(string editor, string text, string path = "a.txt", int columns = 40)
    {
        var app = new TestApp(columns + 2, 17, (".settings/settings.json", Settings(editor)), (path, text));
        app.Workbench.ShowSidebar(false);
        app.Open(path);
        return app;
    }

    static string Settings(string editor) => $$"""{ "editor": { {{editor}} } }""";

    static void Change(TestApp app, string editor)
    {
        app.Write(".settings/settings.json", Settings(editor));
        app.Workbench.ChangeSettings();
        app.Tick();
    }

    static Style StyleAt(TestApp app, int column, int row) => app.Driver.Screen[Left + column, Top + row].Style;
    static Color? Foreground(TestApp app, int column, int row) => StyleAt(app, column, row).TryGetForeground(out var color) ? color : null;
    static Color? Background(TestApp app, int column, int row) => StyleAt(app, column, row).TryGetBackground(out var color) ? color : null;

    static string Selected(TestApp app, int row) => string.Join(' ', Enumerable.Range(0, app.Editor.Bounds.Width).Where(column => Background(app, column, row) == Palette.Selection));

    [TestMethod]
    [DataRow("minimal", " 1 one", " 1⌄one", " 1›one")]
    [DataRow("compact", "  1  one", "  1⌄ one", "  1› one")]
    [DataRow("extended", "   1   one", "   1 ⌄ one", "   1 › one")]
    public void The_gutter_style_sets_the_columns(string style, string idle, string pointed, string folded)
    {
        using var app = Opened($"\"gutterStyle\": \"{style}\"", "one\n  two\nthree");
        Assert.AreEqual(idle, app.Rows()[0]);
        app.Point(Left, Top + 3);
        Assert.AreEqual(pointed, app.Rows()[0], "Open folds show while the pointer is over the gutter.");
        app.Point(Left + 20, Top + 3);
        Assert.AreEqual(idle, app.Rows()[0]);
        app.Driver.Click(Left + pointed.IndexOf('⌄'), Top);
        app.Point(Left + 20, Top + 3);
        Assert.StartsWith(folded, app.Rows()[0]);
        Assert.Contains("three", app.Rows()[1]);
    }

    [TestMethod]
    [DataRow("minimal", "one")]
    [DataRow("compact", " one")]
    [DataRow("extended", " one")]
    public void Without_line_numbers_only_a_margin_stays(string style, string row)
    {
        using var app = Opened($"\"gutterStyle\": \"{style}\", \"lineNumbers\": false", "one\n  two");
        Assert.AreEqual(row, app.Rows()[0]);
        Assert.AreEqual((Left + row.Length - 3, Top), app.Cursor);
    }

    [TestMethod]
    public void Changes_are_marked_in_the_gutter_and_in_the_scroll_bar_unless_turned_off()
    {
        using var app = TestGit.AppWithCommit(("a.txt", string.Concat(Enumerable.Range(1, 150).Select(i => $"line {i}\n"))));
        app.Workbench.ShowSidebar(false);
        app.Open("a.txt");
        app.Press("ctrl+k k", "down", "end");
        app.Type("!");
        app.WaitFor(() => app.Editor.Document.Marks.Contains(LineMark.Modified), "the marks");
        var last = app.Editor.Bounds.Width - 1;
        app.Editor.ScrollTo(100, 0);
        app.Tick();
        bool IsMarked() => Foreground(app, last, 0) == Palette.ModifiedMark || Background(app, last, 0) == Palette.ModifiedMark;
        Assert.IsTrue(IsMarked());
        app.Driver.Click(Left + last, Top);
        app.Tick();
        Assert.AreEqual(0, app.Editor.TopRow, "A click on a mark goes to it.");
        Assert.StartsWith("⌄  1", app.Rows()[0]);
        Assert.AreEqual((Color?)Palette.RemovedMark, Foreground(app, 0, 0));
        Assert.StartsWith("▎  2", app.Rows()[1]);
        Assert.AreEqual((Color?)Palette.ModifiedMark, Foreground(app, 0, 1));

        Change(app, "\"scrollbarGitMarks\": false");
        app.Editor.ScrollTo(100, 0);
        app.Tick();
        Assert.IsFalse(IsMarked());
        app.Editor.ScrollTo(0, 0);
        Change(app, "\"gitGutter\": false");
        Assert.StartsWith("   2", app.Rows()[1]);
        app.Editor.ScrollTo(100, 0);
        app.Tick();
        Assert.IsFalse(IsMarked());
    }

    [TestMethod]
    public void Indent_guides_stand_at_every_level_and_stress_the_block_of_the_caret()
    {
        const string text = "if a\n    if b\n        c\n\n        d\ne";
        using var app = Opened("", text);
        Assert.DoesNotContain("│", string.Concat(app.Rows()));
        Change(app, "\"indentGuides\": true");
        CollectionAssert.AreEqual(new[] { "  1  if a", "  2  │   if b", "  3  │   │   c", "  4  │   │", "  5  │   │   d", "  6  e" }, app.Rows()[..6]);
        app.Editor.GoTo(new(2, 0));
        app.Tick();
        Assert.AreEqual((Color?)Palette.IndentGuide, Foreground(app, 5, 2));
        foreach (var row in new[] { 2, 3, 4 }) Assert.AreEqual((Color?)Palette.IndentGuideActive, Foreground(app, 9, row));
        app.Editor.GoTo(new(1, 0));
        app.Tick();
        foreach (var row in new[] { 1, 2, 3, 4 }) Assert.AreEqual((Color?)Palette.IndentGuideActive, Foreground(app, 5, row));
        Change(app, "\"indentGuides\": true, \"highlightFirstIndentGuide\": false");
        Assert.AreEqual((Color?)Palette.IndentGuide, Foreground(app, 5, 1));
        app.Press("ctrl+a");
        Assert.AreEqual((Color?)Palette.Selection, Background(app, 5, 1), "A selection shows behind the guides.");
        Assert.AreEqual(text, app.Editor.Copied.Text);
    }

    [TestMethod]
    public void Brackets_get_a_color_by_depth()
    {
        using var app = Opened("\"bracketPairColorization\": true, \"syntaxHighlight\": false", "a(b[c{d}e]f) \"(\" 'x' // )\n(あ)");
        var colors = Palette.Brackets;
        Assert.IsGreaterThan(2, colors.Count);
        var row = app.Rows()[0];
        foreach (var (bracket, depth) in new[] { ('(', 0), ('[', 1), ('{', 2), ('}', 2), (']', 1), (')', 0) })
            Assert.AreEqual(colors[depth], Foreground(app, row.IndexOf(bracket), 0), bracket.ToString());
        Assert.AreEqual((Color?)Palette.Text, Foreground(app, row.IndexOf('"') + 1, 0), "Not in a string.");
        Assert.AreEqual((Color?)Palette.Text, Foreground(app, row.LastIndexOf(')'), 0), "Not in a comment.");
        app.Editor.GoTo(new(1, 1));
        app.Press("backspace");
        app.Editor.GoTo(new(0, 0));
        app.Tick();
        Assert.AreEqual(colors[0], Foreground(app, 7, 1), "A bracket that nothing opened is at the outermost level.");
        Change(app, "\"syntaxHighlight\": false");
        Assert.AreEqual((Color?)Palette.Text, Foreground(app, row.IndexOf('('), 0));
    }

    [TestMethod]
    public void A_selection_covers_the_line_break_or_the_whole_row()
    {
        using var app = Opened("", "one\n\n日本\nend");
        app.Editor.GoTo(new(0, 1), new(2, 1));
        app.Tick();
        Assert.AreEqual("6 7 8", Selected(app, 0));
        Assert.AreEqual("5", Selected(app, 1));
        Assert.AreEqual("5 6", Selected(app, 2));
        Change(app, "\"fullLineSelection\": true");
        Assert.AreEqual(string.Join(' ', Enumerable.Range(6, 33)), Selected(app, 0));
        Assert.AreEqual(string.Join(' ', Enumerable.Range(5, 34)), Selected(app, 1));
        Assert.AreEqual("5 6", Selected(app, 2));
    }

    [TestMethod]
    public void A_selection_can_swap_the_colors_instead()
    {
        using var app = Opened("\"selectionStyle\": \"invert\"", "one");
        app.Editor.GoTo(new(0, 0), new(0, 2));
        app.Tick();
        Assert.AreEqual("", Selected(app, 0));
        Assert.AreEqual("110", string.Concat(Enumerable.Range(5, 3).Select(x => StyleAt(app, x, 0).TextStyle.HasFlag(TextStyle.Invert) ? 1 : 0)));
    }

    [TestMethod]
    public void The_found_text_stands_out_from_its_selection()
    {
        using var app = Opened("\"selectionStyle\": \"invert\"", "one two", columns: 80);
        app.Press("ctrl+f");
        app.Type("two");
        app.Press("enter");
        Assert.AreEqual(new Selection(new(0, 4), new(0, 7)), app.Editor.Selection);
        var (x, y) = app.Find("one two");
        var style = app.Driver.Screen[x + 4, y].Style;
        Assert.IsTrue(style.TryGetBackground(out var color) && color == (Palette.ActiveMatchText.TryGetBackground(out var match) ? match : default));
        Assert.IsFalse(style.TextStyle.HasFlag(TextStyle.Invert));
    }

    [TestMethod]
    public void The_empty_line_at_the_end_can_be_hidden()
    {
        using var app = Opened("\"showTrailingNewline\": false", "one\ntwo\n");
        CollectionAssert.AreEqual(new[] { "  1  one", "  2  two", "" }, app.Rows()[..3]);
        app.Press("ctrl+end");
        Assert.AreEqual(new Position(1, 3), app.Editor.Caret);
        app.Press("right", "down");
        Assert.AreEqual(new Position(1, 3), app.Editor.Caret);
        app.Press("enter");
        CollectionAssert.AreEqual(new[] { "  1  one", "  2  two", "  3", "" }, app.Rows()[..4]);
        app.Type("x");
        app.Press("ctrl+z", "ctrl+z");
        Assert.AreEqual("one\ntwo\n", app.Text);
        app.Press("ctrl+y");
        Assert.AreEqual((new Position(2, 0), (Left + 5, Top + 2)), (app.Editor.Caret, app.Cursor));
        app.Press("up");
        CollectionAssert.AreEqual(new[] { "  1  one", "  2  two", "  3" }, app.Rows()[..3], "The line that was added is followed by another.");
        app.Press("ctrl+z", "ctrl+s");
        Assert.AreEqual("one\ntwo\n", app.Read("a.txt"));
        Change(app, "\"showTrailingNewline\": true");
        Assert.AreEqual("  3", app.Rows()[2]);
    }

    [TestMethod]
    public void Highlighting_can_be_turned_off_and_on()
    {
        using var app = Opened("\"syntaxHighlight\": false", "return 1", "a.py");
        Assert.AreEqual((Color?)Palette.Text, Foreground(app, 5, 0));
        Change(app, "\"syntaxHighlight\": true");
        app.WaitFor(() => Foreground(app, 5, 0) != Palette.Text, "the colors");
        Change(app, "\"syntaxHighlight\": false");
        Assert.AreEqual((Color?)Palette.Text, Foreground(app, 5, 0));
    }

    [TestMethod]
    public void The_wheel_moves_by_as_many_rows_as_set()
    {
        using var app = Opened("\"mouseScrollLines\": 7", new string('\n', 100));
        app.Driver.Wheel(10, 5, -1);
        app.Tick();
        Assert.AreEqual(7, app.Editor.TopRow);
        app.Driver.Wheel(10, 5, 1);
        app.Tick();
        Assert.AreEqual(0, app.Editor.TopRow);
    }

    [TestMethod]
    public void Lines_wrap_at_a_column_and_inside_words()
    {
        const string text = "The quick brown fox";
        using var app = Opened("\"wordWrap\": true, \"wordWrapColumn\": 12", text);
        CollectionAssert.AreEqual(new[] { "  1  The quick", "     brown fox", "" }, app.Rows()[..3]);
        Change(app, "\"wordWrap\": true, \"wordWrapColumn\": 12, \"wordWrapBreak\": \"character\"");
        CollectionAssert.AreEqual(new[] { "  1  The quick br", "     own fox", "" }, app.Rows()[..3]);
        Change(app, "\"wordWrap\": true, \"wordWrapColumn\": 200");
        CollectionAssert.AreEqual(new[] { "  1  The quick brown fox", "" }, app.Rows()[..2]);
        app.Resize(22, 17);
        CollectionAssert.AreEqual(new[] { "  1  The quick", "     brown fox", "" }, app.Rows()[..3], "The edge still ends a row.");
    }

    /// <summary>The text starts at column 5. The rows are "  one two " and, two cells to the right, "three four".</summary>
    const string Indented = "  one two three four", Wrapped = "\"wordWrap\": true, \"wordWrapColumn\": 12";

    [TestMethod]
    public void The_indentation_of_a_continued_row_looks_like_the_line_and_not_like_its_text()
    {
        using var app = Opened(Wrapped, Indented + "\nnext");
        CollectionAssert.AreEqual(new[] { "  1    one two", "       three four", "  2  next" }, app.Rows()[..3]);
        Assert.AreEqual((Color?)Palette.CurrentLine, Background(app, 5, 1));
        app.Editor.GoTo(new(0, 6), new(0, 15));
        app.Tick();
        Assert.AreEqual("11 12 13 14", Selected(app, 0));
        Assert.AreEqual("7 8 9 10 11", Selected(app, 1));
        Change(app, Wrapped + ", \"fullLineSelection\": true");
        Assert.AreEqual(string.Join(' ', Enumerable.Range(11, 28)), Selected(app, 0));
        Assert.AreEqual("7 8 9 10 11", Selected(app, 1));

        app.Editor.GoTo(new(1, 0));
        app.Editor.SetMatches([new(new(0, 8), new(0, 13)), new(new(0, 16), new(0, 18))], 1);
        app.Tick();
        Assert.IsTrue(Palette.MatchText.TryGetBackground(out var match) & Palette.ActiveMatchText.TryGetBackground(out var active));
        Assert.AreEqual("7 8 9", string.Join(' ', Enumerable.Range(0, 38).Where(x => Background(app, x, 1) == match)));
        Assert.AreEqual("13 14", string.Join(' ', Enumerable.Range(0, 38).Where(x => Background(app, x, 1) == active)));
    }

    [TestMethod]
    public void Indent_guides_go_on_beside_a_continued_row()
    {
        using var app = Opened(Wrapped + ", \"indentGuides\": true", "if a\n    if b\n        one two three\nend");
        CollectionAssert.AreEqual(new[] { "  1  if a", "  2  │   if b", "  3  │   │   one", "     │   │   two", "     │   │   thre", "     │   │   e", "  4  end" }, app.Rows()[..7]);
        app.Editor.GoTo(new(2, 13));
        app.Tick();
        foreach (var row in new[] { 2, 3, 4, 5 }) Assert.AreEqual((Color?)Palette.IndentGuideActive, Foreground(app, 9, row));
        app.Editor.SetMatches([new(new(2, 0), new(2, 8))], 0);
        app.Tick();
        CollectionAssert.AreEqual(new[] { "  3          one", "     │   │   two" }, app.Rows()[2..4]);
        app.Editor.SetMatches([], -1);
        Change(app, Wrapped.Replace("12", "9") + ", \"indentGuides\": true");
        CollectionAssert.AreEqual(new[] { "  2  │   if b", "  3  │   │", "     one two", "     three" }, app.Rows()[1..5], $"Without room there is no indentation:\n{app.Screen}");
    }

    [TestMethod]
    public void The_scroll_commands_move_by_half_the_height_or_as_many_rows_as_set()
    {
        using var app = Opened("", new string('\n', 100));
        app.Workbench.Commands["view.scrollDown"].Run();
        Assert.AreEqual(app.Editor.Bounds.Height / 2, app.Editor.TopRow);
        Assert.AreEqual(0, app.Editor.Caret.Line);
        Change(app, "\"scrollLines\": 3");
        app.Workbench.Commands["view.scrollDown"].Run();
        app.Workbench.Commands["view.scrollDown"].Run();
        app.Workbench.Commands["view.scrollUp"].Run();
        Assert.AreEqual(app.Editor.Bounds.Height / 2 + 3, app.Editor.TopRow);
    }

    [TestMethod]
    public void The_terminal_gets_the_shape_of_the_cursor_only_when_one_is_set()
    {
        using var app = Opened("", "text");
        Assert.DoesNotContain(" q", app.Output);
        foreach (var (style, sent) in new[] { ("block", "\e[1 q"), ("underline", "\e[3 q"), ("bar", "\e[5 q"), ("", "\e[0 q") })
        {
            Change(app, $"\"cursorStyle\": \"{style}\"");
            Assert.EndsWith(sent, app.Output[..(app.Output.LastIndexOf(" q") + 2)]);
        }
    }

    [TestMethod]
    public void The_author_of_the_line_shows_behind_it()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "one\ntwo\n"));
        app.Open("a.txt");
        app.WaitFor(() => app.Screen.Contains("山田 太郎"), "the author in the status bar");
        Assert.DoesNotContain("one   ⎇", app.Screen);
        Change(app, "\"inlineBlame\": true");
        Assert.Contains("one   ⎇  山田 太郎, ", app.Screen);
        app.Press("down");
        Assert.DoesNotContain("one   ⎇", app.Screen);
        app.WaitFor(() => app.Screen.Contains("two   ⎇  山田 太郎, "), "the author of the next line");
        app.Type("x");
        app.WaitFor(() => app.Screen.Contains("xtwo   ⎇  未コミット"), "that the line is changed");
        Change(app, "\"inlineBlame\": false");
        Assert.DoesNotContain("two   ⎇", app.Screen);
    }

    [TestMethod]
    public void The_current_line_keeps_its_color_in_the_group_that_was_used_last()
    {
        using var app = new TestApp(100, 20, ("a.txt", "\n\n\n\n\none"));
        app.Open("a.txt").GoTo(new(5, 0));
        app.Workbench.SplitActive(sideBySide: true);
        app.Tick();
        var (left, y) = app.Find("one");
        var right = app.Screen.Split('\n')[y].LastIndexOf("one");
        (Color?, Color?) Numbers() => (Foreground(app, left - 4 - Left, y - Top), Foreground(app, right - 4 - Left, y - Top));
        (Color?, Color?) Shown() => (Background(app, left - Left, y - Top), Background(app, right - Left, y - Top));
        Assert.AreEqual((Palette.Background, Palette.CurrentLine), Shown());
        Assert.AreEqual((Palette.LineNumber, Palette.Text), Numbers());
        app.Press("ctrl+f");
        app.Type("zzz");
        Assert.AreEqual((Palette.Background, Palette.CurrentLine), Shown(), "While searching.");
        app.Press("esc");
        app.Workbench.Commands["sidebar.focus"].Run();
        app.Tick();
        Assert.IsFalse(app.Editor.HasFocus);
        Assert.AreEqual((Palette.Background, Palette.CurrentLine), Shown(), "While the sidebar has the focus.");
        Assert.AreEqual((Palette.LineNumber, Palette.Text), Numbers());
        app.Driver.Click(left, y);
        app.Tick();
        Assert.AreEqual((Palette.CurrentLine, Palette.Background), Shown());
        Assert.AreEqual((Palette.Text, Palette.LineNumber), Numbers());
    }
}
