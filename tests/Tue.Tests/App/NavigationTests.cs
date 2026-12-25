using Tue.App;
using Tue.Text;
using Tue.Tests.Editing;

namespace Tue.Tests.App;

[TestClass]
public class NavigationTests
{
    static readonly string Long = string.Join('\n', Enumerable.Range(1, 60).Select(i => $"line {i}"));

    static TestApp Start() => new(("a.txt", Long), ("b.txt", Long), ("c.txt", Long));

    static (string Title, int Line) Here(TestApp app) => (app.Workbench.ActiveTab!.Title, app.Editor.Caret.Line);

    static void GoTo(TestApp app, int line)
    {
        app.Press("ctrl+g");
        app.Type(line.ToString());
        app.Press("enter");
    }

    [TestMethod]
    public void Goes_back_and_forward_through_files_and_far_moves()
    {
        using var app = Start();
        app.Open("a.txt");
        GoTo(app, 41);
        // Near moves only shift the place.
        app.Press("down", "down");
        app.Open("b.txt");
        app.Press("alt+left");
        Assert.AreEqual(("a.txt", 42), Here(app));
        app.Press("alt+left");
        Assert.AreEqual(("a.txt", 0), Here(app));
        app.Press("alt+left");
        Assert.Contains("戻る場所がありません", app.Screen);
        app.Press("alt+right", "alt+right");
        Assert.AreEqual(("b.txt", 0), Here(app));
        app.Press("alt+right");
        Assert.Contains("進む場所がありません", app.Screen);
    }

    [TestMethod]
    [DataRow(0, 20)]
    [DataRow(1, 45)]
    public void Several_carets_are_at_the_place_of_the_main_one(int main, int line)
    {
        using var app = Start();
        app.Open("a.txt");
        app.Editor.Select(Selections.Of([Selection.At(new(20, 0)), Selection.At(new(45, 0))], main));
        app.Tick();
        app.Open("b.txt");
        app.Press("alt+left");
        Assert.AreEqual(("a.txt", line), Here(app));
        app.Press("alt+left");
        Assert.AreEqual(("a.txt", 0), Here(app));
        app.Press("alt+right", "alt+right");
        Assert.AreEqual(("b.txt", 0), Here(app));
    }

    [TestMethod]
    [DataRow(0, 20)]
    [DataRow(1, 45)]
    public void Goes_to_the_last_edit_and_back(int main, int line)
    {
        using var app = Start();
        app.Open("a.txt");
        app.Press("ctrl+k", "ctrl+q");
        Assert.Contains("まだ編集していません", app.Screen);
        app.Editor.Select(Selections.Of([Selection.At(new(20, 0)), Selection.At(new(45, 0))], main));
        app.Type("x");
        app.Open("b.txt");
        GoTo(app, 31);
        app.Press("ctrl+k", "ctrl+q");
        Assert.AreEqual(("a.txt", line), Here(app));
        Assert.AreEqual(Selection.At(new(line, 1)), app.Editor.Selections);
        app.Press("alt+left");
        Assert.AreEqual(("b.txt", 30), Here(app));
    }

    [TestMethod]
    public void A_new_place_ends_the_way_forward()
    {
        using var app = Start();
        app.Open("a.txt");
        app.Open("b.txt");
        app.Press("alt+left");
        app.Open("c.txt");
        app.Press("alt+right");
        Assert.AreEqual(("c.txt", 0), Here(app));
        app.Press("alt+left");
        Assert.AreEqual(("a.txt", 0), Here(app));
    }

    [TestMethod]
    public void Places_follow_edits_and_files_that_move()
    {
        using var app = Start();
        app.Open("a.txt");
        GoTo(app, 31);
        app.Press("ctrl+home", "enter", "enter", "alt+left");
        Assert.AreEqual(("a.txt", 32), Here(app));
        app.Open("b.txt");
        File.Move(app.PathOf("a.txt"), app.PathOf("moved.txt"));
        app.Workbench.OnPathRenamed(app.PathOf("a.txt"), app.PathOf("moved.txt"));
        app.Press("alt+left");
        Assert.AreEqual(("moved.txt", 32), Here(app));
    }

    [TestMethod]
    public void Opens_closed_files_again_and_leaves_out_deleted_ones()
    {
        using var app = Start();
        app.Open("a.txt");
        app.Open("b.txt");
        app.Open("c.txt");
        File.Delete(app.PathOf("b.txt"));
        app.Press("ctrl+pageup", "ctrl+w", "ctrl+pageup", "ctrl+w");
        Assert.AreEqual("c.txt", Here(app).Title);
        app.Press("alt+left");
        Assert.AreEqual("a.txt", Here(app).Title);
    }

    [TestMethod]
    public void Returns_to_the_group_of_the_place()
    {
        using var app = Start();
        app.Open("a.txt");
        app.Press("ctrl+\\");
        app.Open("b.txt");
        app.Press("alt+left", "alt+left");
        Assert.AreEqual(app.Workbench.Editors.Groups[0], app.Workbench.Editors.Active);
        app.Press("alt+right", "alt+right");
        Assert.AreEqual((app.Workbench.Editors.Groups[1], "b.txt"), (app.Workbench.Editors.Active, Here(app).Title));
    }

    [TestMethod]
    public void Saves_all_files_and_copies_paths()
    {
        using var app = Start();
        foreach (var file in (string[])["a.txt", "b.txt"])
        {
            app.Open(file);
            app.Type("x");
        }
        app.Press("ctrl+k s");
        app.WaitFor(() => app.Screen.Contains("2 個のファイルを保存しました"), "the message");
        Assert.AreEqual(("xline 1", "xline 1"), (app.Read("a.txt").Split('\n')[0], app.Read("b.txt").Split('\n')[0]));
        app.Press("ctrl+k p");
        Assert.AreEqual(app.PathOf("b.txt"), app.Workbench.Copied);
        app.Workbench.Commands["file.copyRelativePath"].Run();
        Assert.AreEqual("b.txt", app.Workbench.Copied);
    }

    [TestMethod]
    public void The_field_for_a_folder_also_takes_a_file()
    {
        using var app = Start();
        app.Press("ctrl+o", "ctrl+a");
        app.Type(app.PathOf("c.txt"));
        app.Press("enter");
        Assert.AreEqual("c.txt", Here(app).Title);
        app.Workbench.Commands["file.open"].Run();
        app.Tick();
        app.Type("nothing.txt");
        app.Press("enter");
        Assert.Contains("見つかりません", app.Screen);
    }
}
