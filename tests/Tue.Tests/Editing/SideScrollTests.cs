using Tue.App;
using Tue.Editing;
using Tue.Markdown;
using Tue.Tests.SourceControl;
using Tue.Text;
using XenoAtom.Terminal.UI;

namespace Tue.Tests.Editing;

[TestClass]
public class SideScrollTests
{
    /// <summary>An editor with 22 cells for text and 11 rows.</summary>
    static TestApp Opened(string text, string path = "a.txt")
    {
        var app = new TestApp(30, 17, (path, text));
        app.Workbench.ShowSidebar(false);
        app.Open(path);
        Assert.AreEqual((22, 11), (app.Editor.TextWidth, app.Editor.Bounds.Height));
        return app;
    }

    static string Xs(int count) => new('x', count);
    static string Lines(int count) => string.Join('\n', Enumerable.Range(1, count).Select(i => $"line {i}"));

    static (int X, int Y) BarOf(EditorView view) => (view.Bounds.Right - 1 - view.TextWidth, view.Bounds.Bottom - 1);

    /// <summary>The first and the last cell of the thumb, counted from where the text starts. Null when no bar shows.</summary>
    static (int First, int Last)? Thumb(TestApp app, EditorView? view = null)
    {
        view ??= app.Editor;
        var (left, y) = BarOf(view);
        var cells = Enumerable.Range(left, view.TextWidth).Select(x => app.Driver.Screen[x, y]).ToArray();
        if (cells.All(cell => cell.Text != "▄")) return null;
        Assert.IsTrue(cells.All(cell => cell.Text == "▄" && cell.Style.TryGetBackground(out var back) && back == Palette.Background), app.Screen);
        int[] beside = [.. Enumerable.Range(view.Bounds.X, left - view.Bounds.X), left + view.TextWidth];
        foreach (var x in beside) Assert.AreEqual((" ", Palette.Base), (app.Driver.Screen[x, y].Text, app.Driver.Screen[x, y].Style), app.Screen);
        bool[] isThumb = [.. cells.Select(cell => cell.Style.TryGetForeground(out var color) && color == Palette.ScrollThumb)];
        var (first, last) = (Array.IndexOf(isThumb, true), Array.LastIndexOf(isThumb, true));
        Assert.IsTrue(first >= 0 && isThumb[first..(last + 1)].All(is_ => is_), "The thumb is in one piece.");
        return (first, last);
    }

    static void AssertBar(TestApp app, bool shows, string message = "") => Assert.AreEqual(shows, Thumb(app) is not null, $"{message}\n{app.Screen}");

    static void AssertCursorIsAboveTheBar(TestApp app, string under)
    {
        Assert.IsNotNull(Thumb(app), app.Screen);
        Assert.IsNotNull(app.Cursor, app.Screen);
        var (x, y) = app.Cursor.Value;
        Assert.AreEqual(under, app.Driver.Screen[x, y].Text, app.Screen);
        Assert.IsLessThan(app.Editor.Bounds.Bottom - 1, y);
    }

    static void Mouse(TestApp app, int kind, int x, int y, char end = 'M') => app.Type($"\e[<{kind};{x + 1};{y + 1}{end}");

    [TestMethod]
    [DataRow("xxxxxxxxxxxxxxxxxxxxx", false)]
    [DataRow("xxxxxxxxxxxxxxxxxxxxxx", true)]
    [DataRow("あいうえおかきくけこ", false)]
    [DataRow("あいうえおかきくけこさ", true)]
    [DataRow("\t\t\t\t\tx", false)]
    [DataRow("\t\t\t\t\txx", true)]
    public void The_bar_shows_only_below_a_line_that_does_not_fit(string line, bool shows)
    {
        using var app = Opened("one\n" + line + "\nthree");
        AssertBar(app, shows);
        app.Editor.GoTo(new(1, line.Length));
        app.Tick();
        Assert.IsNotNull(app.Cursor, "The caret after the last character shows.");
        Assert.AreEqual(shows, app.Editor.LeftCell > 0);
    }

    [TestMethod]
    public void The_bar_goes_with_the_last_line_that_needs_it()
    {
        using var app = Opened("def f():\n    " + Xs(40) + "\nend\n", path: "a.py");
        AssertBar(app, true);
        app.Press("ctrl+k [");
        Assert.Contains("⋯", app.Screen);
        AssertBar(app, false, "folded");
        app.Press("ctrl+k [");
        AssertBar(app, true, "unfolded");

        app.Press("alt+z");
        AssertBar(app, false, "wrapped");
        app.Press("alt+z");
        AssertBar(app, true, "not wrapped");

        app.Resize(80, 17);
        AssertBar(app, false, "wider");
        app.Resize(30, 17);
        AssertBar(app, true, "narrower");

        app.Press("down", "ctrl+k k");
        AssertBar(app, false, "deleted");
        app.Press("ctrl+z");
        AssertBar(app, true, "undone");
        app.Press("home", "enter");
        AssertBar(app, true, "moved down");
        app.Press("shift+end", "backspace");
        AssertBar(app, false, "emptied");
        app.Driver.SendPaste("a\n" + Xs(30) + "\nb");
        app.Tick();
        AssertBar(app, true, "pasted");
    }

    [TestMethod]
    public void The_bar_goes_by_how_wide_a_tab_is_now()
    {
        using var app = Opened("\t\t\t\tx");
        AssertBar(app, false);
        app.Editor.Document.Indentation = app.Editor.Document.Indentation with { Size = 8 };
        app.Press("right");
        AssertBar(app, true);
    }

    [TestMethod]
    public void The_text_comes_back_when_the_long_line_goes_while_it_is_scrolled()
    {
        using var app = Opened("one\ntwo\n" + Xs(100));
        app.Press("ctrl+end");
        Assert.DoesNotContain("two", app.Screen);
        app.Press("ctrl+k k");
        CollectionAssert.AreEqual(new[] { "  1  one", "  2  two", "" }, app.RowsOf(app.Editor)[..3]);
        app.Type(Xs(22));
        Assert.AreEqual(new Position(1, 25), app.Editor.Caret);
        Assert.AreEqual(10, app.Editor.LeftCell, "Seven cells are free after the caret. The view is not back where it was.");
        app.Resize(80, 17);
        Assert.AreEqual("  1  one", app.RowsOf(app.Editor)[0], "Everything fits.");
    }

    [TestMethod]
    public void The_bar_spans_the_text_and_its_thumb_follows_the_view()
    {
        using var app = Opened("one\n" + Xs(100));
        Assert.AreEqual((0, 3), Thumb(app));
        app.Press("down", "end");
        Assert.AreEqual((18, 21), Thumb(app));
        app.Editor.GoTo(new(1, 50));
        app.Tick();
        Assert.IsTrue(Thumb(app) is (> 3, < 18), $"{Thumb(app)}");
        app.Press("home");
        Assert.AreEqual((0, 3), Thumb(app));
    }

    [TestMethod]
    public void Clicking_and_dragging_the_bar_scrolls()
    {
        using var app = Opened("START\n" + Xs(96) + "END!");
        var (left, y) = BarOf(app.Editor);
        app.Press("down", "end");
        var end = app.Editor.LeftCell;
        app.Press("ctrl+home");
        var caret = app.Editor.Caret;

        app.Driver.Click(left + 11, y);
        app.Tick();
        Assert.IsTrue(app.Editor.LeftCell > 30 && app.Editor.LeftCell < 60, $"{app.Editor.LeftCell}");
        app.Driver.Click(left, y);
        app.Tick();
        Assert.AreEqual(0, app.Editor.LeftCell);

        Mouse(app, 0, left, y);
        Mouse(app, 32, left + 11, y - 5);
        Assert.IsTrue(app.Editor.LeftCell > 30 && app.Editor.LeftCell < 60, "Only the column of the pointer counts.");
        Mouse(app, 32, left + 40, y);
        Assert.AreEqual(end, app.Editor.LeftCell);
        Assert.Contains("END!", app.Screen);
        Assert.AreEqual(21, Thumb(app)!.Value.Last);
        Mouse(app, 32, 0, y);
        Assert.Contains("START", app.Screen);
        Mouse(app, 0, 0, y, 'm');
        Mouse(app, 35, left + 20, y);
        Assert.AreEqual((0, caret, 0), (app.Editor.LeftCell, app.Editor.Caret, app.Editor.TopRow));
    }

    [TestMethod]
    public void Clicking_beside_the_bar_scrolls_nowhere()
    {
        using var app = Opened(Lines(30) + "\n" + Xs(100));
        var (left, y) = BarOf(app.Editor);
        app.Driver.Click(left + 11, y);
        app.Tick();
        var before = (app.Editor.TopRow, app.Editor.LeftCell);
        Assert.IsGreaterThan(0, before.LeftCell);
        foreach (var x in new[] { app.Editor.Bounds.X, left - 1, left + app.Editor.TextWidth })
        {
            app.Driver.Click(x, y);
            app.Tick();
            Assert.AreEqual(before, (app.Editor.TopRow, app.Editor.LeftCell), $"{x}");
        }
    }

    [TestMethod]
    public void The_wheel_stops_at_the_end_of_the_longest_line()
    {
        using var app = Opened("one\n" + Xs(96) + "END!");
        app.Press("down", "end");
        var end = app.Editor.LeftCell;
        app.Press("ctrl+home");
        var (x, y) = (app.Editor.Bounds.X + 10, app.Editor.Bounds.Y + 1);
        for (var i = 0; i < 60; i++) Mouse(app, 65 + 8, x, y);
        Assert.AreEqual(end, app.Editor.LeftCell);
        Assert.Contains("END!", app.Screen);
        Mouse(app, 64 + 8, x, y);
        Assert.AreEqual(end - 3, app.Editor.LeftCell);

        app.Press("alt+z", "alt+z", "down", "ctrl+k k");
        Mouse(app, 65 + 8, x, y);
        Assert.AreEqual(0, app.Editor.LeftCell, "Text that fits does not scroll.");
    }

    [TestMethod]
    public void Neither_the_last_line_nor_the_caret_is_behind_the_bar()
    {
        using var app = Opened(Xs(40) + "\n" + Lines(30));
        app.Press("ctrl+end");
        Assert.AreEqual(" 31  line 30", app.RowsOf(app.Editor)[9]);
        AssertCursorIsAboveTheBar(app, " ");

        app.Press("ctrl+home");
        for (var i = 0; i < 12; i++)
        {
            app.Press("down");
            AssertCursorIsAboveTheBar(app, "l");
        }
        app.Press("ctrl+home", "pagedown");
        AssertCursorIsAboveTheBar(app, "l");

        app.Editor.ScrollTo(1000, 0);
        app.Tick();
        Assert.AreEqual(" 31  line 30", app.RowsOf(app.Editor)[9]);
    }

    [TestMethod]
    public void The_caret_stays_in_sight_when_the_bar_comes_up_under_it()
    {
        using var app = Opened(Lines(11) + "\n" + Xs(40));
        app.Resize(80, 17);
        app.Editor.GoTo(new(10, 0));
        app.Tick();
        AssertBar(app, false);
        Assert.AreEqual(app.Editor.Bounds.Bottom - 1, app.Cursor!.Value.Y);
        app.Resize(30, 17);
        AssertCursorIsAboveTheBar(app, "l");

        app.Press("ctrl+end", "ctrl+k k", "ctrl+home");
        app.Editor.GoTo(new(10, 0));
        app.Tick();
        AssertBar(app, false);
        Assert.AreEqual(app.Editor.Bounds.Bottom - 1, app.Cursor!.Value.Y);
        app.Editor.Document.Buffer.Replace(TextSpan.At(new(0, 0)), Xs(40));
        app.Tick();
        AssertCursorIsAboveTheBar(app, "l");
    }

    [TestMethod]
    public void The_mouse_reaches_no_text_through_the_bar()
    {
        using var app = Opened(Xs(40) + "\n" + Lines(30));
        app.Editor.GoTo(new(2, 1));
        var (left, y) = BarOf(app.Editor);
        var (selections, screen) = (app.Editor.Selections, app.Screen);
        foreach (var (button, what) in new[] { (1, "middle"), (2, "right"), (12, "Shift+Alt"), (8, "Alt"), (4, "Shift") })
        {
            Mouse(app, button, left, y);
            Mouse(app, button, left, y, 'm');
            Assert.AreEqual(selections, app.Editor.Selections, what);
            Assert.AreEqual(screen, app.Screen, what);
        }
        app.ClickLikeATerminal(left, y);
        app.ClickLikeATerminal(left, y);
        Assert.AreEqual(selections, app.Editor.Selections, "double click");
        app.Point(app.Editor.Bounds.X, y);
        Assert.AreEqual(screen, app.Screen, "pointing");
    }

    [TestMethod]
    public void Both_sides_of_a_diff_have_the_bar_and_stay_level()
    {
        static string Numbered(string last) => string.Concat(Enumerable.Range(1, 40).Select(i => $"line {i}\n")) + last;
        using var app = Repo.Create(100, 20, ("a.txt", Numbered("short\n")));
        app.Write("a.txt", Numbered(Xs(100) + "\n"));
        app.Workbench.ShowSidebar(false);
        var panes = app.Unstaged("a.txt").Panes;
        var (old, @new) = ((EditorView)panes[0], (EditorView)panes[1]);
        app.Workbench.Commands["diff.toggleContext"].Run();
        app.Workbench.Focus(@new);
        app.Press("ctrl+end");
        AssertLevel("at the end");
        app.Press("up", "end");
        Assert.IsGreaterThan(0, @new.LeftCell);
        AssertLevel("at the end of the long line");
        app.Press("ctrl+home", "pagedown");
        AssertLevel("a page further");

        var (left, y) = BarOf(old);
        app.Driver.Click(left + old.TextWidth / 2, y);
        app.Tick();
        Assert.IsGreaterThan(0, old.LeftCell);
        AssertLevel("scrolled with the bar on the other side");

        app.Workbench.Commands["diff.toggleUnified"].Run();
        app.Tick();
        Assert.IsNotNull(Thumb(app, @new));
        app.Workbench.Commands["diff.toggleUnified"].Run();
        app.Press("ctrl+end", "up", "ctrl+k k");
        Assert.IsNull(Thumb(app, old) ?? Thumb(app, @new), app.Screen);

        void AssertLevel(string when)
        {
            Assert.AreEqual((@new.TopRow, @new.LeftCell), (old.TopRow, old.LeftCell), when);
            Assert.IsNotNull(Thumb(app, old), $"{when}\n{app.Screen}");
            Assert.IsNotNull(Thumb(app, @new), $"{when}\n{app.Screen}");
            foreach (var (left, right) in app.RowsOf(old).Zip(app.RowsOf(@new)).Where(rows => rows.First.Contains("line ") && @new.LeftCell == 0)) Assert.AreEqual(left, right, when);
        }
    }

    [TestMethod]
    public void A_removed_line_needs_the_bar_only_where_it_shows()
    {
        using var app = Repo.Create(60, 20, ("a.txt", "one\n" + Xs(80) + "\nthree\n"));
        app.Write("a.txt", "one\nthree\n");
        app.Workbench.ShowSidebar(false);
        var panes = app.Unstaged("a.txt").Panes;
        var (old, @new) = ((EditorView)panes[0], (EditorView)panes[1]);
        Assert.IsNotNull(Thumb(app, old), app.Screen);
        Assert.IsNotNull(Thumb(app, @new), "It keeps the two sides level.");
        app.Workbench.Commands["diff.toggleUnified"].Run();
        app.Tick();
        Assert.IsNotNull(Thumb(app, @new), app.Screen);
        app.Resize(100, 20);
        Assert.IsNull(Thumb(app, @new), "The hidden side has no say.");
        app.Workbench.Commands["diff.toggleUnified"].Run();
        app.Tick();
        Assert.IsNotNull(Thumb(app, @new), app.Screen);
        app.Open("a.txt");
        AssertBar(app, false);
    }

    [TestMethod]
    public void A_diff_stays_level_when_the_bar_comes_up_under_the_caret()
    {
        static string Text(string last) => string.Concat(Enumerable.Range(1, 40).Select(i => $"line {i}\n")) + last + "\n";
        using var app = Repo.Create(140, 20, ("a.txt", Text("old")));
        app.Write("a.txt", Text(Xs(55)));
        app.Workbench.ShowSidebar(false);
        var panes = app.Unstaged("a.txt").Panes;
        var (old, @new) = ((EditorView)panes[0], (EditorView)panes[1]);
        app.Workbench.Commands["diff.toggleContext"].Run();
        app.Workbench.Focus(@new);
        PutCaretOnTheLastRow();
        app.Resize(100, 20);
        AssertBarAndLevel();

        app.Resize(140, 20);
        PutCaretOnTheLastRow();
        @new.Document.Buffer.Replace(TextSpan.At(new(2, 0)), Xs(80));
        app.Tick();
        AssertBarAndLevel();

        void PutCaretOnTheLastRow()
        {
            app.Press("ctrl+home");
            @new.GoTo(new(@new.Bounds.Height - 1, 0));
            app.Tick();
            Assert.IsNull(Thumb(app, @new), app.Screen);
            Assert.AreEqual((0, @new.Bounds.Bottom - 1), (@new.TopRow, app.Cursor!.Value.Y));
        }

        void AssertBarAndLevel()
        {
            Assert.IsNotNull(Thumb(app, old), app.Screen);
            Assert.IsNotNull(Thumb(app, @new), app.Screen);
            Assert.AreEqual((1, 1), (old.TopRow, @new.TopRow));
            Assert.AreEqual(@new.Bounds.Bottom - 2, app.Cursor!.Value.Y);
        }
    }

    [TestMethod]
    public void A_diff_stays_level_when_it_gets_wider_and_narrower_again()
    {
        using var app = Repo.Create(90, 16, ("a.txt", "one\ntwo\nthree\n"));
        app.Write("a.txt", $"one\ntwo\n{Xs(153)}\n");
        app.Workbench.ShowSidebar(false);
        var panes = app.Unstaged("a.txt").Panes;
        var (old, @new) = ((EditorView)panes[0], (EditorView)panes[1]);
        app.Workbench.Focus(@new);
        @new.GoTo(new(2, 153));
        app.Tick();
        var narrow = @new.LeftCell;
        app.Resize(160, 16);
        app.Press("left");
        Assert.IsLessThan(narrow, @new.LeftCell);
        app.Resize(90, 16);
        Assert.AreEqual(@new.LeftCell, old.LeftCell, app.Screen);
    }

    [TestMethod]
    public void A_diff_stays_level_when_the_bar_goes_at_the_end_of_the_text()
    {
        static string Text(string last) => string.Concat(Enumerable.Range(1, 30).Select(i => $"line {i}\n")) + last;
        using var app = Repo.Create(90, 16, ("a.txt", Text("old")));
        app.Write("a.txt", Text(Xs(153)));
        app.Workbench.ShowSidebar(false);
        var panes = app.Unstaged("a.txt").Panes;
        var (old, @new) = ((EditorView)panes[0], (EditorView)panes[1]);
        app.Workbench.Commands["diff.toggleContext"].Run();
        app.Workbench.Focus(@new);
        app.Press("ctrl+end");
        Assert.IsNotNull(Thumb(app, @new), app.Screen);
        app.Workbench.Commands["options.toggleDiffWordWrap"].Run();
        app.Tick();
        Assert.IsNull(Thumb(app, @new), app.Screen);
        Assert.AreEqual(@new.TopRow, old.TopRow, app.Screen);
    }

    [TestMethod]
    public void A_diff_stays_level_when_its_context_goes_at_the_end_of_the_text()
    {
        static string Text(string last) => string.Concat(Enumerable.Range(1, 40).Select(i => $"line {i}\n")) + last + "\n";
        using var app = Repo.Create(100, 20, ("a.txt", Text("old")));
        app.Write("a.txt", Text("new"));
        app.Workbench.ShowSidebar(false);
        var panes = app.Unstaged("a.txt").Panes;
        var (old, @new) = ((EditorView)panes[0], (EditorView)panes[1]);
        app.Workbench.Focus(@new);
        for (var i = 0; i < 4; i++)
        {
            app.Workbench.Commands["diff.toggleContext"].Run();
            app.Press("ctrl+end");
            app.Workbench.Commands["diff.toggleContext"].Run();
            app.Tick();
            Assert.AreEqual(@new.TopRow, old.TopRow, $"{i}\n{app.Screen}");
            app.Workbench.Commands["diff.toggleContext"].Run();
            app.Tick();
            Assert.AreEqual(@new.TopRow, old.TopRow, $"{i}\n{app.Screen}");
            app.Press(i % 2 == 0 ? "pageup" : "up");
        }
    }

    [TestMethod]
    public void The_pointer_does_not_reach_a_gap_behind_the_bar()
    {
        static string Text(string at5) => string.Concat(Enumerable.Range(1, 60).Select(i => (i == 5 ? at5 : $"line {i}") + "\n"));
        using var app = Repo.Create(100, 30, ("a.txt", Text("old")));
        app.Write("a.txt", Text(Xs(100)));
        app.Workbench.ShowSidebar(false);
        app.Unstaged("a.txt");
        var gap = app.Find("› ⋯ 53 行 ⋯").Y;
        app.Resize(100, 30 - (app.Editor.Bounds.Bottom - 1 - gap));
        Assert.IsNotNull(Thumb(app), app.Screen);
        Assert.AreEqual(gap, BarOf(app.Editor).Y);
        Assert.DoesNotContain("53 行", app.Screen);
        app.Point(BarOf(app.Editor).X + 3, gap);
        app.Driver.Click(BarOf(app.Editor).X, gap);
        app.Tick();
        app.Resize(100, 30);
        var (x, y) = app.Find("⋯ 53 行 ⋯");
        Assert.IsTrue(Palette.CollapsedRowHover.TryGetBackground(out var hovered) && app.Driver.Screen[x, y].Style.TryGetBackground(out var back) && back != hovered);
    }

    [TestMethod]
    [DataRow("", false)]
    [DataRow("```\n", true)]
    public void A_preview_has_the_bar_for_wide_code_but_not_for_text(string fence, bool shows)
    {
        using var app = Opened($"# 題\n\n{fence}START{string.Concat(Enumerable.Repeat("、日本語", 20))}END\n{fence}", path: "a.md");
        app.Press("ctrl+k shift+v");
        app.WaitFor(() => app.Workbench.ActiveTab is PreviewTab && app.Text.Contains("END"), "the preview");
        AssertBar(app, shows);
    }

    [TestMethod]
    public void The_three_views_of_a_conflict_share_the_bar()
    {
        using var app = Repo.Conflict("a.txt", "1\n二\n3\n", "1\nours\n3\n", "1\ntheirs\n3\n");
        app.Workbench.ShowSidebar(false);
        EditorView[] views = [.. app.OpenConflict("a.txt").Panes.Cast<EditorView>()];
        var result = views[^1];
        AssertBars(false);
        app.Workbench.Focus(result);
        app.Press("ctrl+home");
        app.Type(Xs(120));
        AssertBars(true);
        Assert.IsGreaterThan(0, result.LeftCell);
        Assert.AreEqual((result.LeftCell, result.LeftCell), (views[0].LeftCell, views[1].LeftCell));
        app.Press("ctrl+k k");
        AssertBars(false);
        app.Type(Xs(result.TextWidth - 1 - result.Document.Buffer[0].Length));
        AssertBars(false);
        app.Press("home");
        app.Type("y");
        Assert.AreEqual(0, result.LeftCell);
        AssertBars(true);
        app.Press("backspace");
        AssertBars(false);

        void AssertBars(bool show)
        {
            foreach (var view in views) Assert.AreEqual(show, Thumb(app, view) is not null, app.Screen);
        }
    }

    [TestMethod]
    public void The_sides_of_a_conflict_follow_when_the_bar_comes_up_under_the_caret_of_the_result()
    {
        var shared = Xs(100) + "\n" + Lines(40) + "\n";
        using var app = Repo.Conflict("a.txt", shared + "base\n", shared + "ours\n", shared + "theirs\n");
        app.Workbench.ShowSidebar(false);
        app.Resize(250, 30);
        EditorView[] views = [.. app.OpenConflict("a.txt").Panes.Cast<EditorView>()];
        var result = views[^1];
        app.Workbench.Focus(result);
        app.Press("ctrl+home");
        result.GoTo(new(result.Bounds.Height - 1, 0));
        app.Tick();
        Assert.IsNull(Thumb(app, result), app.Screen);
        Assert.AreEqual((0, result.Bounds.Bottom - 1), (result.TopRow, app.Cursor!.Value.Y));
        app.Resize(180, 30);
        Assert.IsNotNull(Thumb(app, result), app.Screen);
        CollectionAssert.AreEqual(new[] { 1, 1, 1 }, views.Select(view => view.TopRow).ToArray());
        Assert.AreEqual(result.Bounds.Bottom - 2, app.Cursor!.Value.Y);
    }

    [TestMethod]
    public void The_bar_of_a_conflict_comes_when_one_side_gets_narrower()
    {
        using var app = Repo.Conflict("a.txt", "1\n二\n3\n", $"1\n{Xs(30)}\n3\n", $"1\n{Xs(30)}y\n3\n");
        app.Workbench.ShowSidebar(false);
        EditorView[] views = [.. app.OpenConflict("a.txt").Panes.Cast<EditorView>()];
        foreach (var view in views) Assert.IsNull(Thumb(app, view), app.Screen);
        var (x, y) = (views[0].Bounds.Right, views[0].Bounds.Y + 3);
        Mouse(app, 0, x, y);
        Mouse(app, 32, x - 25, y);
        Mouse(app, 0, x - 25, y, 'm');
        Assert.IsLessThan(30, views[0].TextWidth);
        foreach (var view in views) Assert.IsNotNull(Thumb(app, view), app.Screen);
    }
}
