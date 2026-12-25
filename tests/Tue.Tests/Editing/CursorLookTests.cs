using Tue.App;
using Tue.Text;
using XenoAtom.Terminal.UI.Styling;
using static Tue.Tests.Editing.MarkedText;

namespace Tue.Tests.Editing;

[TestClass]
public class CursorLookTests
{
    /// <summary>Compares the rows of the editor. A cell that is selected is written as #, a caret that the terminal does not show as |, and a caret in a selection as @.</summary>
    static void AssertLooks(TestApp app, params string[] rows)
    {
        var (left, top) = app.Find("0:");
        Assert.AreEqual(string.Join('\n', rows), string.Join('\n', rows.Select((row, y) => string.Concat(Enumerable.Range(left, row.Length).Select(x => Mark(x, top + y))))));

        char Mark(int x, int y)
        {
            var style = app.Driver.Screen[x, y].Style;
            var isSelected = style.TryGetBackground(out var background) && background == Palette.Selection;
            return (isSelected, style.TextStyle.HasFlag(TextStyle.Invert)) switch { (true, true) => '@', (true, _) => '#', (_, true) => '|', _ => '.' };
        }
    }

    [TestMethod]
    public void Every_selection_and_caret_is_shown()
    {
        using var app = Opened("0:^界a| b\n^2\n3|3\n|44\n5|");
        AssertLooks(app,
            "..###...",
            "##......",
            "#|......",
            "|.......",
            ".|......");

        app.Press("shift+left");
        AssertLooks(app,
            "..##....",
            "##......",
            "|.@.....",
            "........",
            "@.......");
    }

    [TestMethod]
    public void The_terminal_shows_the_main_caret()
    {
        using var app = Opened("0:a|\nb|b\n");
        AssertLooks(app, "....", ".|..");
        var (left, top) = app.Find("0:");
        Assert.AreEqual((left + 3, top), app.Cursor);
        app.Press("ctrl+f");
        AssertLooks(app, "....", "....");
        app.Press("escape");
        AssertLooks(app, "....", ".|..");
    }

    [TestMethod]
    public void Carets_in_wide_text_tabs_and_wrapped_rows_are_in_their_cells()
    {
        using (var app = Opened("0:|\n|界x\n\t|\ta\n"))
            AssertLooks(app, "...........", "||.........", "....||||...");

        using var wrapped = Opened("0:|" + new string('x', 300) + "\n", """{ "editor": { "wordWrap": true } }""");
        var width = Enumerable.Range(1, 300).First(column => wrapped.Editor.Rows.RowOf(new Position(0, column)) == 1);
        wrapped.Select(Selection.At(default), Selection.At(new(0, width)), new(new(0, width + 2), new(0, width + 4)));
        AssertLooks(wrapped, new string('.', 8), "|.##|...");
    }

    [TestMethod]
    public void Touching_selections_are_both_shown()
    {
        using var app = Opened("0:|\nabcdef\n");
        app.Select(Selection.At(new(0, 0)), new(new(1, 0), new(1, 2)), new(new(1, 2), new(1, 4)));
        AssertLooks(app, "......", "##@#|.");
    }

    [TestMethod]
    public void Every_line_with_a_caret_is_a_current_line()
    {
        using var app = Opened("0:|\na\nb|c|\n^d|\n");
        var (left, top) = app.Find("0:");
        CollectionAssert.AreEqual(new[] { true, false, true, false, false }, Enumerable.Range(top, 5)
            .Select(y => app.Driver.Screen[left + 20, y].Style.TryGetBackground(out var background) && background == Palette.CurrentLine).ToArray());
    }

    [TestMethod]
    public void A_caret_shows_in_an_inverted_selection()
    {
        using var inverted = Opened("0:|\nabcd\nabcd", """{ "editor": { "selectionStyle": "invert" } }""");
        inverted.Select(Selection.At(default), new(new(1, 1), new(1, 3)), new(new(2, 3), new(2, 1)));
        // The caret in an inverted selection is the cell that is not inverted.
        AssertLooks(inverted, ".....", ".|||.", "..|..");
    }

    [TestMethod]
    public void Every_selection_can_reach_the_end_of_the_screen()
    {
        using var full = Opened("0:|\n^ab\n|cd", """{ "editor": { "fullLineSelection": true } }""");
        AssertLooks(full, "......", "######", "|.....");
    }

    [TestMethod]
    public void The_empty_line_at_the_end_shows_while_any_caret_is_on_it()
    {
        using var app = Opened("a|\nb|", """{ "editor": { "showTrailingNewline": false } }""");
        app.Press("enter");
        Assert.AreEqual("a\n|\nb\n|", app.Marked());
        Assert.AreEqual(4, app.Editor.Rows.Count);
        app.Press("escape");
        Assert.AreEqual("a\n|\nb\n", app.Marked());
        Assert.AreEqual(3, app.Editor.Rows.Count);
    }
}
