using Tue.App;
using Tue.Tests.SourceControl;

namespace Tue.Tests.App;

[TestClass]
public class PointerShapeTests
{
    const string Settings = ".settings/settings.json";

    static void Run(TestApp app, params string[] commands)
    {
        foreach (var id in commands) { app.Workbench.Commands[id].Run(); app.Tick(); }
    }

    static void AssertAll(TestApp app, string shape, int left, int right, int top, int bottom)
    {
        for (var y = top; y < bottom; y++)
            for (var x = left; x < right; x++) Assert.AreEqual(shape, app.PointerAt(x, y), $"({x}, {y})\n{app.Screen}");
    }

    [TestMethod]
    public void A_menu_has_the_hand_only_over_what_can_be_chosen()
    {
        using var app = new TestApp(("a.txt", "a"));
        app.Open("a.txt");
        app.Press("alt+f");
        Assert.AreEqual("pointer", app.PointerAt("新しいファイル"));
        Assert.AreEqual("pointer", app.PointerAt("編集(E)"));
        app.Press("escape", "alt+f");
        Assert.AreEqual("default", app.PointerAt("│───", 2));
        Assert.AreEqual("default", app.PointerAt("╰──"));
        Assert.AreEqual("default", app.PointerAt(80, 20));
        app.Press("escape");
        app.Driver.Click(98, app.Find("a.txt ✕").Y);
        app.Tick();
        Assert.AreEqual("default", app.PointerAt("閉じたタブを開く"));
        Assert.AreEqual("pointer", app.PointerAt("右に分割"));
    }

    [TestMethod]
    public void A_dialog_has_buttons_fields_and_a_border_to_move_it_by()
    {
        using var app = new TestApp(("a.txt", "a"));
        app.Workbench.Prompt("名前", "text", _ => { });
        app.Tick();
        Assert.AreEqual("text", app.PointerAt("text"));
        Assert.AreEqual("pointer", app.PointerAt("キャンセル"));
        Assert.AreEqual("default", app.PointerAt("名前"));
        var (x, y) = app.Find("名前");
        Assert.AreEqual("move", app.PointerAt(x + 2, y - 1));
        Assert.AreEqual("default", app.PointerAt(x - 2, y - 1));
        Assert.AreEqual("default", app.PointerAt(x - 2, y));
        Assert.AreEqual("text", app.PointerAt("text"));
        Assert.AreEqual("default", app.PointerAt(1, 25));
        app.Press("escape");
        app.Workbench.Report("報告", "選べる文");
        app.Tick();
        Assert.AreEqual("text", app.PointerAt("選べる文"));
        Assert.AreEqual("pointer", app.PointerAt("閉じる(C)"));
    }

    [TestMethod]
    public void The_pointer_follows_what_appears_and_goes_while_the_mouse_rests()
    {
        using var app = new TestApp(("a.txt", "a"));
        app.Open("a.txt");
        app.Point(50, 6);
        Assert.AreEqual("text", app.Pointer);
        app.Press("ctrl+p");
        app.WaitForText("│ a.txt  ");
        Assert.AreEqual("pointer", app.PointerAt("│ a.txt", 2));
        app.Point(50, 6);
        app.Press("escape");
        Assert.AreEqual("text", app.Pointer);
        app.Press("alt+f");
        Assert.AreEqual("default", app.Pointer);
        app.Press("escape");
        Assert.AreEqual("text", app.Pointer);
        Run(app, "sidebar.toggle");
        app.Point(1, app.Editor.Bounds.Y);
        Assert.AreEqual("default", app.Pointer);
        Run(app, "sidebar.toggle");
        Assert.AreEqual("pointer", app.Pointer);
    }

    [TestMethod]
    public void The_pointer_follows_a_new_button_under_a_resting_mouse()
    {
        using var app = new TestApp();
        app.Point(1, 29);
        Assert.AreEqual("default", app.Pointer);
        app.Workbench.Post(() =>
        {
            app.Workbench.AddStatus(new StatusItem(() => "新しいボタン", () => { }), left: true);
            app.Workbench.RedrawStatus();
        });
        app.Tick();
        app.Find("新しいボタン");
        Assert.AreEqual("pointer", app.Pointer);
    }

    [TestMethod]
    public void A_list_has_the_hand_over_its_rows()
    {
        using var app = new TestApp([.. Enumerable.Range(10, 40).Select(i => ($"{i}.txt", ""))]);
        var bar = (X: 30, Y: 8);
        Assert.AreEqual("pointer", app.PointerAt("10.txt"));
        Assert.AreEqual("default", app.PointerAt(bar.X, bar.Y));
        app.PressAt(bar.X, bar.Y);
        app.DragTo(bar.X - 10, bar.Y);
        Assert.AreEqual("default", app.Pointer);
        app.ReleaseAt(bar.X - 10, bar.Y);
        Assert.AreEqual("pointer", app.Pointer);
        app.Press("/");
        app.Type("11");
        app.WaitFor(() => !app.Screen.Contains("10.txt"), "the filter");
        Assert.AreEqual("pointer", app.PointerAt("11.txt"));
        Assert.AreEqual("default", app.PointerAt(10, 20));
    }

    [TestMethod]
    public void A_row_of_plain_text_has_no_hand()
    {
        using var app = new TestApp(100, 30, root => TestGit.Run(root, "init"), ("a.txt", "a"));
        app.OpenChanges("まだコミットがありません");
        app.WaitForText("変更 (1)");
        Assert.AreEqual("default", app.PointerAt("まだコミットがありません"));
        Assert.AreEqual("pointer", app.PointerAt("a.txt"));
    }

    [TestMethod]
    public void An_editor_has_text_folds_and_bars()
    {
        using var app = new TestApp(("a.txt", "parent" + new string('x', 200) + "\n  child\n" + string.Join('\n', Enumerable.Range(0, 50))), (Settings, """{ "editor": { "wordWrap": false } }"""));
        app.Open("a.txt");
        var (x, y) = app.Find("parent");
        var (right, bottom) = (app.Editor.Bounds.Right - 1, app.Editor.Bounds.Bottom - 1);
        Assert.AreEqual("text", app.PointerAt(x, y));
        Assert.AreEqual("pointer", app.PointerAt(x - 2, y));
        Assert.AreEqual("default", app.PointerAt(x - 3, y));
        Assert.AreEqual("default", app.PointerAt(x - 2, y + 1));
        Assert.AreEqual("default", app.PointerAt(right, y));
        Assert.AreEqual("default", app.PointerAt(x, bottom));

        app.PressAt(x + 3, y + 1);
        foreach (var (toX, toY) in ((int, int)[])[(x - 3, y + 2), (5, y), (right, y)])
        {
            app.DragTo(toX, toY);
            Assert.AreEqual("text", app.Pointer, $"({toX}, {toY})");
        }
        app.ReleaseAt(right, y);
        Assert.AreEqual("default", app.Pointer);
        app.PressAt(right, y);
        app.DragTo(x + 3, y + 2);
        Assert.AreEqual("default", app.Pointer);
        app.ReleaseAt(x + 3, y + 2);
        Assert.AreEqual("text", app.Pointer);
    }

    [TestMethod]
    public void Collapsed_lines_and_conflicts_have_the_hand()
    {
        var lines = Enumerable.Range(1, 60).Select(i => $"line {i}\n").ToArray();
        using (var app = Repo.Create(("a.txt", string.Concat(lines))))
        {
            app.Write("a.txt", string.Concat(lines).Replace("line 30\n", "new\n"));
            app.Unstaged("a.txt");
            Assert.AreEqual("pointer", app.PointerAt("行 ⋯"));
            Assert.AreEqual("text", app.PointerAt("line 29"));
        }
        using var conflict = Repo.Conflict("a.txt", "1\n2\n3\n", "1\nours\n3\n", "1\ntheirs\n3\n");
        conflict.OpenConflict("a.txt");
        Assert.AreEqual("pointer", conflict.PointerAt("☐ 競合"));
        Assert.AreEqual("text", conflict.PointerAt("theirs"));
    }

    [TestMethod]
    public void The_field_to_find_text_has_buttons()
    {
        using var app = new TestApp(("a.txt", "main main"));
        app.Open("a.txt");
        app.Press("ctrl+f");
        app.Type("main");
        var (x, y) = app.Find("› main");
        foreach (var button in (string[])["› main", "Aa", "ab", ".*", "▲", "▼", "▼ ✕"]) Assert.AreEqual("pointer", app.PointerAt(button, button == "▼ ✕" ? 2 : 0), button);
        Assert.AreEqual("text", app.PointerAt(x + 2, y));
        Assert.AreEqual("default", app.PointerAt("1/2"));
        Assert.AreEqual("default", app.PointerAt(x, y + 1));
        app.PressAt(x + 4, y);
        app.DragTo(app.Find("Aa").X, y);
        Assert.AreEqual("text", app.Pointer);
        app.ReleaseAt(app.Find("Aa").X, y);
        Assert.AreEqual("pointer", app.Pointer);

        app.Press("escape", "ctrl+k f");
        Assert.AreEqual("pointer", app.PointerAt("─ ‹ │", 2));
        Assert.AreEqual("default", app.PointerAt("─ ‹ │"));
    }

    [TestMethod]
    public void A_key_is_recorded_without_any_button()
    {
        using var app = new TestApp(("a.txt", "a"));
        app.Press("ctrl+k ctrl+s");
        Assert.AreEqual("pointer", app.PointerAt("リセット"));
        Assert.AreEqual("default", app.PointerAt("閉じる", -2));
        app.ClickOn("変更  リセット");
        app.Find("新しいキーを押してください");
        Assert.AreEqual("default", app.Pointer);
    }

    [TestMethod]
    public void A_setting_has_the_hand_where_a_click_changes_it()
    {
        using var app = new TestApp(130, 40, (Settings, "{ }"));
        app.Press("ctrl+k ,");
        foreach (var text in (string[])["エディタ", "適用", "キャンセル", "ファイルの読み直し", "[x]"]) Assert.AreEqual("pointer", app.PointerAt(text), text);
        app.ClickOn("エディタ");
        Assert.AreEqual("default", app.PointerAt("インデントの幅"));
    }

    [TestMethod]
    public void The_setting_acts_while_the_mouse_rests()
    {
        using var app = new TestApp(("a.txt", "a"));
        app.Open("a.txt");
        app.Point(app.Find("検索").X, 2);
        Assert.AreEqual("pointer", app.Pointer);
        app.Workbench.ChangeSettings(("appearance.pointerShapes", false));
        app.Tick();
        Assert.AreEqual("default", app.Pointer);
        app.Workbench.ChangeSettings(("appearance.pointerShapes", true));
        app.Tick();
        Assert.AreEqual("pointer", app.Pointer);
    }

    [TestMethod]
    public void Every_divider_shows_which_way_it_moves()
    {
        using (var app = new TestApp(("a.txt", "a")))
        {
            app.Open("a.txt");
            Run(app, "tab.splitRight", "tab.splitDown", "panel.problems");
            var (area, lower, panel) = (app.Workbench.Editors.Bounds, app.Workbench.Editors.Active.Bounds, app.Find("ターミナル").Y);
            AssertAll(app, "ew-resize", 31, 32, area.Y, 28);
            AssertAll(app, "ew-resize", lower.X - 1, lower.X, area.Y, area.Bottom);
            AssertAll(app, "ns-resize", lower.X, lower.Right, lower.Y + 2, lower.Y + 3);
            AssertAll(app, "ns-resize", area.X, area.Right, panel - 1, panel);
            Run(app, "panel.dockRight");
            AssertAll(app, "ew-resize", app.Workbench.BottomPanels.Bounds.X - 1, app.Workbench.BottomPanels.Bounds.X, area.Y, 28);
        }
        using (var app = Repo.Create(("a.txt", "a\n")))
        {
            app.Write("a.txt", "b\n");
            app.Unstaged("a.txt");
            app.Press("ctrl+k c");
            app.WaitForText("変更 (1)");
            var right = app.Editor.Bounds;
            AssertAll(app, "ew-resize", right.X - 1, right.X, right.Y, right.Bottom);
            AssertAll(app, "ns-resize", 1, 31, app.Find("にコミ").Y - 1, app.Find("にコミ").Y);
        }
        using (var app = Repo.Conflict("a.txt", "1\n", "ours\n", "theirs\n"))
        {
            app.OpenConflict("a.txt");
            var (area, (x, top), result) = (app.Workbench.Editors.Bounds, app.Find("│ Current"), app.Find("結果 0/1").Y);
            AssertAll(app, "ew-resize", x, x + 1, top, result - 1);
            AssertAll(app, "ns-resize", area.X, area.Right, result - 1, result);
        }
    }

    [TestMethod]
    public void What_is_dragged_keeps_its_pointer_over_everything_else()
    {
        using var app = new TestApp(("a.txt", "a"));
        app.Open("a.txt");
        Run(app, "tab.splitDown");
        var groups = app.Workbench.Editors.Groups;
        var title = app.Find("a.txt ✕").X;
        app.PressAt(title, groups[1].Bounds.Y + 2);
        app.DragTo(title, groups[0].Bounds.Y);
        Assert.AreEqual("ns-resize", app.Pointer, "where the divider cannot go");
        var tabs = groups[1].Bounds.Y + 1;
        app.DragTo(title, tabs);
        Assert.AreEqual("ns-resize", app.Pointer, "over a tab");
        app.ReleaseAt(title, tabs);
        Assert.AreEqual("pointer", app.Pointer);

        app.PressAt(title, tabs);
        foreach (var (x, y) in ((int, int)[])[(title + 2, tabs), (title, tabs + 1), (31, 10), (5, 5), (title, tabs)])
        {
            app.DragTo(x, y);
            Assert.AreEqual("grabbing", app.Pointer, $"({x}, {y})");
        }
        app.ReleaseAt(title, tabs);
        Assert.AreEqual("pointer", app.Pointer);
    }

    [TestMethod]
    public void The_pointer_lets_go_when_the_release_is_lost()
    {
        using var app = new TestApp();
        app.Workbench.Prompt("名前", "text", _ => { });
        app.Tick();
        var (x, y) = app.Find("text");
        app.PressAt(x, y);
        app.DragTo(x, y + 2);
        Assert.AreEqual("text", app.Pointer);
        Assert.AreEqual("pointer", app.PointerAt("キャンセル"));
    }
}
