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
}
