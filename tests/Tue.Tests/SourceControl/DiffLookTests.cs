using Tue.App;
using XenoAtom.Terminal.UI;

namespace Tue.Tests.SourceControl;

[TestClass]
public class DiffLookTests
{
    static readonly string Words = string.Join(' ', Enumerable.Range(1, 30).Select(i => $"word{i}"));

    static string Text(string nine, string twelve) => string.Concat(Enumerable.Range(1, 20).Select(i => (i switch { 9 => nine, 12 => twelve, _ => $"line {i}" }) + "\n"));

    static TestApp Changed(string editor, (string Nine, string Twelve)? old = null, (string Nine, string Twelve)? @new = null, int rows = 30)
    {
        var (before, after) = (old ?? ("old", "two"), @new ?? ("new", "zwei"));
        var app = Repo.Create(100, rows, ("a.txt", Text(before.Nine, before.Twelve)));
        app.Write("a.txt", Text(after.Nine, after.Twelve));
        Change(app, editor);
        app.Unstaged("a.txt");
        app.Workbench.ShowSidebar(false);
        app.Tick();
        return app;
    }

    static void Change(TestApp app, string editor)
    {
        app.Write(".settings/settings.json", $$"""{ "editor": { {{editor}} } }""");
        app.Workbench.ChangeSettings();
        app.Tick();
    }

    static Color? Foreground(TestApp app, int x, int y) => app.Driver.Screen[x, y].Style.TryGetForeground(out var color) ? color : null;
    static Color? Background(TestApp app, int x, int y) => app.Driver.Screen[x, y].Style.TryGetBackground(out var color) ? color : null;

    static string Line(TestApp app, int y) => app.RowsOf(app.Workbench.Editors)[y - app.Workbench.Editors.Bounds.Y];
    static string[] Sides(TestApp app, int y) => [.. Line(app, y).Split('│').Select(side => side.TrimEnd())];

    [TestMethod]
    public void Changed_lines_have_signs_and_colors_as_set()
    {
        using var app = Changed("");
        var (x, y) = app.Find("two");
        var right = app.Find("zwei").X;
        Assert.DoesNotContain("−", Line(app, y));
        Assert.AreEqual((Color?)Palette.Text, Foreground(app, x, y));
        Assert.AreEqual((Color?)Palette.LineNumber, Foreground(app, x - 3, y));
        Assert.AreEqual((Color?)Palette.RemovedLine, Background(app, x - 3, y));

        Change(app, "\"diffSigns\": true, \"diffHighContrast\": true, \"diffColorGutterNumbers\": true, \"diffGutterHighlight\": false");
        Assert.AreEqual(("−", "+"), (app.Driver.Screen[x - 1, y].Text, app.Driver.Screen[right - 1, y].Text));
        foreach (var at in new[] { x, x - 1, x - 3 }) Assert.AreEqual((Color?)Palette.RemovedMark, Foreground(app, at, y));
        foreach (var at in new[] { right, right - 1, right - 3 }) Assert.AreEqual((Color?)Palette.AddedMark, Foreground(app, at, y));
        Assert.AreEqual((Color?)Palette.Background, Background(app, x - 3, y));
        Assert.AreEqual((Color?)Palette.Text, Foreground(app, x, y - 1), "Lines without a change keep their colors.");

        Change(app, "\"diffSigns\": true, \"diffSignsColor\": false");
        Assert.AreEqual((Color?)Palette.LineNumber, Foreground(app, x - 1, y));

        app.ClickOn("上下");
        Assert.AreEqual((app.Find("−two").X, app.Find("−two").Y + 1), app.Find("+zwei"));
    }

    [TestMethod]
    public void The_patch_of_a_commit_has_the_same_contrast()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "one\n"));
        app.Workbench.OpenTab(Tue.SourceControl.PatchTab.Create(app.Workbench, new("abc", "abc", "me", DateTimeOffset.Now, "x"), null, "+x", "diff --git a/a.txt b/a.txt\n@@ -1 +1 @@\n-old\n+new\n same"));
        app.Tick();
        var (x, y) = app.Find("+x");
        Assert.AreEqual(Background(app, x, y - 1), Background(app, x, y));
        Assert.AreEqual((Color?)Palette.AddedMark, Foreground(app, app.Find("+1 −1").X, app.Find("+1 −1").Y));
        (x, y) = app.Find("-old");
        Change(app, "\"diffHighContrast\": true");
        Assert.AreEqual((Color?)Palette.RemovedMark, Foreground(app, x + 1, y));
        Assert.AreEqual((Color?)Palette.AddedMark, Foreground(app, x + 1, y + 1));
    }

    [TestMethod]
    public void Hidden_lines_stand_out_as_set_and_under_the_pointer()
    {
        using var app = Changed("");
        var (x, y) = app.Find("› ⋯ 5 行 ⋯");
        var right = Line(app, y).LastIndexOf('›');
        Assert.AreEqual("› ⋯ 5 行 ⋯", Sides(app, y)[1].Trim());
        Assert.AreEqual((Color?)Palette.Muted, Foreground(app, x, y));
        Assert.AreEqual((Color?)Palette.Background, Background(app, x, y));

        app.Point(right + 10, y);
        Assert.IsTrue(Palette.CollapsedRowHover.TryGetBackground(out var hovered));
        Assert.AreEqual((hovered, hovered), (Background(app, x, y), Background(app, right, y)), "Both sides belong together.");
        app.Point(right + 10, y + 1);
        Assert.AreEqual((Color?)Palette.Background, Background(app, x, y));

        Change(app, "\"diffEmphasizeCollapsedRows\": true");
        Assert.IsTrue(Palette.CollapsedRow.TryGetBackground(out var emphasized));
        Assert.AreEqual(emphasized, Background(app, x, y));
    }

    [TestMethod]
    public void Changes_show_in_the_scroll_bar_when_set()
    {
        using var app = Changed("\"diffContext\": \"full\"", rows: 14);
        IEnumerable<int> Marked() => Enumerable.Range(0, app.Driver.Screen.Height).Where(y => Foreground(app, 98, y) == Palette.ModifiedMark || Foreground(app, 99, y) == Palette.ModifiedMark);
        Assert.IsEmpty(Marked());
        Change(app, "\"diffContext\": \"full\", \"diffScrollbarGitMarks\": true");
        Assert.IsNotEmpty(Marked());
    }

    [TestMethod]
    public void Long_lines_go_on_below_and_both_sides_stay_level()
    {
        using var app = Changed("\"diffWordWrap\": true, \"diffSigns\": true", (Words, "short"), (Words + " new", Words));
        var y = app.Find("−word1").Y;
        Assert.StartsWith("  9 −word1 ", Sides(app, y)[0]);
        Assert.StartsWith("  9 +word1 ", Sides(app, y)[1]);
        Assert.StartsWith("     word", Sides(app, y + 1)[0], "The number and the sign show once.");
        Assert.Contains("word30 new", app.Screen);
        var twelve = app.Find("−short").Y;
        Assert.StartsWith(" 12 +word1 ", Sides(app, twelve)[1]);
        Assert.AreEqual("", Sides(app, twelve + 1)[0]);
        Assert.AreEqual((" 13  line 13", " 13  line 13"), (Sides(app, app.Find("line 13").Y)[0], Sides(app, app.Find("line 13").Y)[1]));

        app.Resize(140, 30);
        Assert.IsLessThan(twelve, app.Find("−short").Y);
        Assert.AreEqual((" 13  line 13", " 13  line 13"), (Sides(app, app.Find("line 13").Y)[0], Sides(app, app.Find("line 13").Y)[1]));

        app.ClickOn("上下");
        Assert.StartsWith("  9 −word1 ", Line(app, app.Find("−word1").Y));
        Assert.StartsWith("     word", Line(app, app.Find("−word1").Y + 1));
        Assert.AreEqual((Color?)Palette.RemovedLine, Background(app, 60, app.Find("−word1").Y + 1));

        Change(app, "");
        Assert.AreEqual(app.Find("line 10").Y - 1, app.Find("word1 ").Y + 1);
    }

    [TestMethod]
    public void Rows_that_continue_a_line_line_up_with_its_indentation_on_both_sides()
    {
        using var app = Changed("\"diffWordWrap\": true", ("  " + Words, "short"), ("    " + Words, "short"));
        var y = app.Find("word1 ").Y;
        Assert.StartsWith("  9    word1 ", Sides(app, y)[0]);
        Assert.StartsWith("  9      word1 ", Sides(app, y)[1]);
        Assert.MatchesRegex("^       word", Sides(app, y + 1)[0]);
        Assert.MatchesRegex("^         word", Sides(app, y + 1)[1]);
        Assert.AreEqual((Color?)Palette.RemovedLine, Background(app, app.Find("word1 ").X, y + 1));

        app.ClickOn("上下");
        y = app.Find("word1 ").Y;
        Assert.StartsWith("  9    word1 ", Line(app, y));
        Assert.MatchesRegex("^       word", Line(app, y + 1));
        Assert.AreEqual(((Color?)Palette.RemovedLine, (Color?)Palette.RemovedLine), (Background(app, 6, y + 1), Background(app, 60, y + 1)));
        y = app.Find("  9      word1 ").Y;
        Assert.MatchesRegex("^         word", Line(app, y + 1));
    }

    [TestMethod]
    public void A_click_beside_a_long_line_goes_to_the_line_above()
    {
        using var app = Changed("\"diffWordWrap\": true", (Words, "short"), (Words, Words));
        var (x, y) = app.Find("short");
        app.Driver.Click(x + 2, y + 2);
        app.Tick();
        Assert.AreEqual((x + 2, y), app.Cursor);
        app.Press("down");
        Assert.AreEqual((x + 2, app.Find("line 13").Y), app.Cursor);
        app.Press("up");
        Assert.AreEqual((x + 2, y), app.Cursor);
    }

    [TestMethod]
    public void Typing_past_the_edge_wraps_the_line_in_a_diff()
    {
        using var app = Changed("\"diffWordWrap\": true", ("", "two"), ("", "zwei"));
        app.ClickOn("line 10");
        app.Editor.GoTo(new(9, 0));
        app.Tick();
        foreach (var word in Words.Split(' ')) app.Type(word + " ");
        Assert.AreEqual((app.Find("line 10").X, app.Find("line 10").Y), app.Cursor);
        Assert.HasCount(2, Line(app, app.Find("line 11").Y).Split("line 11")[1..]);
    }

    [TestMethod]
    public void Scrolled_sides_stay_level_when_the_lines_wrap_differently()
    {
        using var app = Changed("\"diffWordWrap\": true, \"diffContext\": \"full\"", (Words, "short"), (Words + " new", Words), rows: 14);
        void AreLevel(string when) => Assert.AreEqual(1, app.Workbench.ActiveTab!.Panes.Cast<Tue.Editing.EditorView>().Select(view => view.TopRow).Distinct().Count(), when);
        app.Workbench.Commands["view.scrollDown"].Run();
        app.Workbench.Commands["view.scrollDown"].Run();
        app.Tick();
        Assert.IsGreaterThan(0, app.Editor.TopRow);
        AreLevel("scrolled");
        app.Resize(160, 14);
        AreLevel("wider");
        app.Resize(70, 14);
        AreLevel("narrower");
        Change(app, "\"diffWordWrap\": false, \"diffContext\": \"full\"");
        AreLevel("without wrapping");
    }
}
