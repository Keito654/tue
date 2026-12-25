using Tue.App;

namespace Tue.Tests.App;

[TestClass]
public class DialogTests
{
    const int Top = 2;

    static int? LeftOfBox(TestApp app) => CellsOf(app, Top).FirstOrDefault(cell => cell.Text == "╭") is { Text: not null } corner ? corner.X : null;

    static IEnumerable<(int X, string Text)> CellsOf(TestApp app, int y)
        => Enumerable.Range(0, app.Driver.Screen.Width).Where(x => !app.Driver.Screen[x, y].IsWideContinuation).Select(x => (x, app.Driver.Screen[x, y].Text));

    static string[] Box(TestApp app)
    {
        var left = LeftOfBox(app) ?? throw new AssertFailedException($"No box:\n{app.Screen}");
        var right = CellsOf(app, Top).First(cell => cell.X > left && cell.Text == "╮").X;
        return [.. Enumerable.Range(Top, app.Driver.Screen.Height - Top).TakeWhile(y => "╭│╰".Contains(app.Driver.Screen[left, y].Text))
            .Select(y => string.Concat(CellsOf(app, y).Where(cell => cell.X >= left && cell.X <= right).Select(cell => cell.Text)))];
    }

    static TestApp Rounded(params (string Path, string Text)[] files) => new([(".settings/settings.json", """{ "editor": { "borderStyle": "rounded" } }"""), .. files]);

    [TestMethod]
    public void A_question_is_followed_by_its_answers_on_the_right()
    {
        using var app = Rounded();
        app.Workbench.Choose("Sure?", ("Yes", () => { }));
        app.Tick();
        CollectionAssert.AreEqual(new[]
        {
            "╭" + new string('─', 48) + "╮",
            "│ Sure?" + new string(' ', 42) + "│",
            "│" + new string(' ', 48) + "│",
            // The label of the second one takes two cells for each character.
            "│" + new string(' ', 30) + "Yes   キャンセル  │",
            "╰" + new string('─', 48) + "╯",
        }, Box(app));
        Assert.AreEqual(25, LeftOfBox(app));
    }

    [TestMethod]
    public void A_field_stands_below_the_title_and_both_enter_and_the_button_accept()
    {
        using var app = Rounded();
        var answers = new List<string>();
        foreach (var accept in (Action[])[() => app.Press("enter"), () => app.ClickOn("OK")])
        {
            app.Workbench.Prompt("Name", "old", answers.Add);
            app.Tick();
            var box = Box(app);
            Assert.StartsWith("│ Name ", box[1]);
            Assert.StartsWith("│  ❯ old ", box[3]);
            app.Type("new");
            accept();
            Assert.DoesNotContain("❯", app.Screen);
        }
        CollectionAssert.AreEqual(new[] { "new", "new" }, answers);
    }

    [TestMethod]
    public void A_list_without_a_title_is_as_high_as_its_rows()
    {
        using var app = Rounded();
        new Picker(app.Workbench, Picker.Among([new(("one", Palette.Text)), new(("two", Palette.Text)) { Detail = "right" }], "> ")) { Text = "> " }.Show();
        app.Tick();
        CollectionAssert.AreEqual(new[]
        {
            "╭" + new string('─', 58) + "╮",
            "│ > " + new string(' ', 55) + "│",
            "│" + new string('─', 58) + "│",
            "│ one" + new string(' ', 54) + "│",
            "│ two" + new string(' ', 48) + "right │",
            "╰" + new string('─', 58) + "╯",
        }, Box(app));
        app.Type("tw");
        Assert.HasCount(5, Box(app));
        app.Type("x");
        Assert.Contains("見つかりませんでした", Box(app)[3]);
    }

    [TestMethod]
    public void A_list_tells_which_row_is_selected_and_that_it_was_left()
    {
        using var app = Rounded();
        var told = new List<string>();
        ListRow[] rows = [new(("one", Palette.Text)), new(("two", Palette.Text)), new(("three", Palette.Text))];
        new Picker(app.Workbench, Picker.Among(rows)) { Title = "数", Moved = row => told.Add(row is null ? "-" : row.Left[0].Text), Cancelled = () => told.Add("cancelled") }.Show(selected: 1);
        app.Press("down", "down", "up");
        app.Type("three");
        app.Type("x");
        app.Press("escape");
        CollectionAssert.AreEqual(new[] { "two", "three", "two", "three", "-", "cancelled" }, told);
        Assert.IsNull(LeftOfBox(app));
    }

    [TestMethod]
    [DataRow("a.txt", "src/components/form", "│ a.txt                                src/components/form │")]
    [DataRow("a-file-name-that-is-quite-long.txt", "src/components/form", "│ a-file-name-that-is-quite-long.txt   src/components/form │")]
    [DataRow("a-file-name-that-is-rather-long-too.txt", "src/components/form", "│ a-file-name-that-is-rather-long-too.txt   …mponents/form │")]
    public void A_path_beside_a_name_loses_its_start_when_there_is_no_room(string name, string path, string row)
    {
        using var app = Rounded();
        new Picker(app.Workbench, Picker.Among([new((name, Palette.Text)) { Detail = path }])).Show();
        app.Tick();
        Assert.AreEqual(row, Box(app)[3]);
    }
}
