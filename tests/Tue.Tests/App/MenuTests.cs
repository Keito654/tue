using Tue.App;
using XenoAtom.Terminal.UI.Controls;

namespace Tue.Tests.App;

[TestClass]
public class MenuTests
{
    static TestApp Rounded(params (string Path, string Text)[] files) => new([(".settings/settings.json", """{ "editor": { "borderStyle": "rounded" } }"""), .. files]);

    /// <summary>The rows of the box whose top left corner is the last one on the screen in that row.</summary>
    static string[] Box(TestApp app, string first)
    {
        var (x, y) = app.Find(first);
        var lines = app.Screen.Split('\n');
        // Wide characters take one character but two cells, so the frame has to be found in cells.
        var left = Enumerable.Range(0, x).Last(at => app.Driver.Screen[at, y].Text == "│");
        var right = Enumerable.Range(x, 100 - x).First(at => app.Driver.Screen[at, y].Text == "│");
        var top = y;
        while (app.Driver.Screen[left, top].Text != "╭") top--;
        var rows = new List<string>();
        for (var row = top; ; row++)
        {
            rows.Add(string.Concat(Enumerable.Range(left, right - left + 1).Where(at => !app.Driver.Screen[at, row].IsWideContinuation).Select(at => app.Driver.Screen[at, row].Text)));
            if (app.Driver.Screen[left, row].Text == "╰") return [.. rows];
        }
    }

    [TestMethod]
    public void A_menu_has_a_frame_that_its_lines_reach_and_keys_on_the_right()
    {
        using var app = Rounded();
        app.Press("alt+f");
        var file = Box(app, "新しいファイル");
        Assert.StartsWith("│ 新しいファイル ", file[1]);
        Assert.EndsWith(" Ctrl+N │", file[1]);
        Assert.MatchesRegex("^│─+│$", file[2]);
        Assert.EndsWith(" Ctrl+S │", file[3]);
        Assert.EndsWith(" Ctrl+Q │", file[^2]);
        Assert.AreEqual(1, app.Find("╭").Y);
    }

    [TestMethod]
    public void Arrow_keys_reach_every_menu_and_submenu()
    {
        using var app = new TestApp(("a.txt", "b\na"));
        app.Open("a.txt");
        app.Press("alt+f", "left");
        Assert.Contains("バージョン情報", app.Screen);
        app.Press("right", "right");
        Assert.Contains("貼り付け", app.Screen);
        // "行" is the first of the submenus.
        app.Press("down", "down", "down", "down", "down", "down", "down");
        Assert.DoesNotContain("行を並べ替え", app.Screen);
        app.Press("right");
        Assert.Contains("行を並べ替え", app.Screen);
        app.Press("left");
        Assert.DoesNotContain("行を並べ替え", app.Screen);
        Assert.Contains("貼り付け", app.Screen);
        app.Press("enter");
        app.Press("up");
        while (!IsSelected(app, "行を並べ替え")) app.Press("up");
        app.Press("enter");
        Assert.AreEqual("a\nb", app.Text);
        app.Type("x");
        Assert.AreEqual(3, string.Concat(app.Text.Split('\n')).Length);
    }

    static bool IsSelected(TestApp app, string text)
    {
        var (x, y) = app.Find(text);
        var screen = app.Driver.Screen;
        return screen[x, y].Style != screen[x, y + 1].Style && screen[x, y].Style != screen[x, y - 1].Style;
    }

    [TestMethod]
    [DataRow("escape")]
    [DataRow("f10")]
    public void F10_goes_to_the_menu_bar_and_back(string back)
    {
        using var app = new TestApp(("a.txt", ""));
        app.Open("a.txt");
        app.Press("f10");
        Assert.DoesNotContain("新しいファイル", app.Screen);
        app.Press("right", "down");
        Assert.Contains("やり直し", app.Screen);
        app.Press("alt+v");
        Assert.Contains("コマンドパレット", app.Screen);
        app.Press(back);
        app.Type("x");
        Assert.AreEqual("x", app.Text);

        app.Press("f10");
        app.Type("o");
        Assert.Contains("外観", app.Screen);
        app.Press("escape");
        Assert.AreEqual("x", app.Text);
    }

    [TestMethod]
    public void The_mouse_opens_submenus_by_pointing_and_closes_with_a_click_elsewhere()
    {
        using var app = new TestApp(("a.txt", "b\na"));
        app.Open("a.txt");
        app.ClickOn("編集(E)");
        var (x, y) = app.Find("元に戻す");
        app.Driver.MoveMouse(x, y);
        app.Tick();
        Assert.DoesNotContain("行を並べ替え", app.Screen);
        (x, y) = app.Find(" 行 ");
        app.Driver.MoveMouse(x + 1, y);
        app.Tick();
        Assert.Contains("行を並べ替え", app.Screen);
        (x, y) = app.Find("表示(V)");
        app.Driver.MoveMouse(x, y);
        app.Tick();
        Assert.DoesNotContain("行を並べ替え", app.Screen);
        Assert.Contains("コマンドパレット", app.Screen);
        app.Driver.Click(90, 25);
        app.Tick();
        Assert.DoesNotContain("コマンドパレット", app.Screen);

        app.ClickOn("編集(E)");
        // As in ttt, the first entry waits for Enter also when the mouse opened the menu.
        Assert.IsTrue(IsSelected(app, "元に戻す"));
        app.ClickOn("編集(E)");
        Assert.DoesNotContain("元に戻す", app.Screen);
        app.ClickOn("オプション(O)");
        (x, y) = app.Find("外観");
        app.Driver.MoveMouse(x, y);
        app.Tick();
        Assert.Contains("メニューバー", app.Screen);
        app.Press("escape", "escape");
        app.ClickOn("編集(E)");
        app.ClickOn(" 行 ");
        app.ClickOn("行を並べ替え");
        Assert.AreEqual("a\nb", app.Text);
    }

    [TestMethod]
    [DataRow(120, 40, "分割 ", 0, "右に分割 ", true)]
    [DataRow(100, 22, "分割 ", 0, "右に分割 ", true)]
    [DataRow(100, 22, "移動 ", 0, "前の場所へ戻る", false)]
    [DataRow(100, 22, "移動 ", 40, "前の場所へ戻る", false)]
    public void A_click_that_opens_a_submenu_does_not_choose_from_it(int columns, int rows, string entry, int at, string first, bool hasRoom)
    {
        using var app = new TestApp(columns, rows, ("a.txt", "a"));
        app.Open("a.txt");
        app.Press("alt+v");
        var (x, y) = app.Find(entry);
        string Row() => app.Screen.Split('\n')[y];
        var before = Row();
        app.Driver.Click(x + at, y);
        app.Tick();
        Assert.Contains(first, app.Screen);
        Assert.HasCount(1, app.Workbench.Editors.Groups);
        // Without room at the sides it opens below or above the entry, as long as there is room for that.
        Assert.AreEqual(hasRoom, Row() == before);
    }

    [TestMethod]
    public void A_menu_that_is_higher_than_the_window_scrolls()
    {
        using var app = new TestApp(60, 12, ("a.txt", ""));
        app.Press("alt+v");
        Assert.DoesNotContain("設定 ", app.Screen);
        app.Press("up");
        Assert.Contains("設定 ", app.Screen);
        Assert.DoesNotContain("コマンドパレット", app.Screen);
        app.Press("down");
        Assert.Contains("コマンドパレット", app.Screen);
    }

    [TestMethod]
    [DataRow("menu")]
    [DataRow("context")]
    [DataRow("choice")]
    [DataRow("submenu")]
    public void A_scrolled_menu_fills_a_window_that_grows(string kind)
    {
        using var app = new TestApp(80, kind == "submenu" ? 8 : 12, (".settings/settings.json", "{ }"), ("a.txt", ""));
        var (first, last) = ("コマンドパレット", "設定 ");
        switch (kind)
        {
            case "menu": app.Press("alt+v"); break;
            case "context": ContextMenu.Show(app.Workbench.Editors, app.Workbench.MenuBar.ItemsOf(app.Workbench.MenuBar.IndexOf('v')), 20, 3); app.Tick(); break;
            case "choice":
                (first, last) = ("aurora", "zenith");
                app.Press("ctrl+k ,");
                app.ClickOn("外観");
                app.Press("down", "enter");
                break;
            case "submenu":
                (first, last) = ("行を上へ移動", "行末の空白を削除");
                app.Press("alt+e", "down", "down", "down", "down", "down", "down", "down", "right");
                break;
        }
        app.Press("end");
        Assert.Contains(last, app.Screen);
        Assert.DoesNotContain(first, app.Screen);
        app.Resize(80, 45);
        Assert.Contains(first, app.Screen);
        Assert.Contains(last, app.Screen);
        // What the pointer is on is what the user sees there.
        var (x, y) = app.Find(first);
        app.Point(x, y);
        Assert.IsTrue(IsSelected(app, first));
        app.Resize(80, 2);
        app.Press("down", "up", "end", "home");
        app.Resize(80, 45);
        Assert.Contains(first, app.Screen);
    }

    static IEnumerable<string> TitlesOf(IEnumerable<MenuItem> items) => items.SelectMany(item => TitlesOf(item.Items).Append(Checks.TextOf(item.Header)));

    [TestMethod]
    public void The_menus_have_everything_that_the_old_ones_had()
    {
        string[] ids =
        [
            "file.new", "workspace.openFolder", "file.save", "file.saveAs", "file.encoding", "tab.close", "editor.quit",
            "editor.undo", "editor.redo", "editor.cut", "editor.copy", "editor.paste", "search.find", "search.replace", "editor.goToLine", "editor.toggleComment", "editor.toggleBlockComment",
            "editor.moveLineUp", "editor.moveLineDown", "editor.deleteLine", "editor.insertLineBelow", "editor.joinLines", "editor.sortLinesAsc", "editor.selectAll", "editor.goToMatchingBracket",
            "changes.nextHunk", "changes.prevHunk", "command.palette", "sidebar.toggle", "tab.splitRight", "tab.splitDown", "focus.nextGroup", "fold.toggle", "fold.collapseAll", "fold.expandAll", "options.toggleWordWrap",
            "settings.open", "view.keybindings", "sidebar.explorer", "explorer.revealActiveFile", "sidebar.search", "sidebar.searchReplace", "sidebar.changes",
            "terminal.toggle", "terminal.fullscreen", "terminal.new", "terminal.newInEditor", "terminal.splitInEditor", "markdown.preview", "markdown.previewRight",
            "editor.autocomplete", "editor.hover", "editor.goToDefinition", "editor.goToImplementation", "editor.goToTypeDefinition", "editor.findReferences", "editor.navigateBack", "editor.rename", "editor.formatDocument",
            "panel.problems", "problems.next", "problems.prev", "lsp.restart",
            "diff.open", "diff.nextHunk", "diff.prevHunk", "diff.toggleUnified", "diff.toggleContext", "merge.incoming", "merge.current", "merge.swap", "merge.neither", "merge.manual", "merge.reset", "merge.complete", "pr.openDiff",
        ];
        using var app = new TestApp();
        var titles = Enumerable.Range(0, app.Workbench.MenuBar.Count).SelectMany(menu => TitlesOf(app.Workbench.MenuBar.ItemsOf(menu))).ToHashSet();
        Assert.IsEmpty(ids.Where(id => !titles.Contains(app.Workbench.Commands[id].Title)).ToArray());
    }

    [TestMethod]
    public void An_option_shows_whether_it_is_on_and_writes_the_settings()
    {
        using var app = new TestApp((".settings/settings.json", "{ }"), ("a.txt", "text"));
        app.Open("a.txt");
        Assert.Contains("  1  text", app.Screen);
        Choose(app, "エディタ", "行番号", "✓ 行番号");
        Assert.DoesNotContain("  1  text", app.Screen);
        Assert.Contains("\"lineNumbers\": false", app.Read(".settings/settings.json"));
        Choose(app, "エディタ", "行番号", "  行番号");
        Assert.Contains("  1  text", app.Screen);
        Assert.Contains("\"lineNumbers\": true", app.Read(".settings/settings.json"));

        app.ClickOn("オプション(O)");
        app.ClickOn("外観");
        Assert.DoesNotContain("二重線", app.Screen);
        app.ClickOn("枠線の種類");
        Assert.Contains("✓ 角丸", app.Screen);
        app.ClickOn("二重線");
        Assert.Contains("\"borderStyle\": \"double\"", app.Read(".settings/settings.json"));
        app.Press("alt+f");
        Assert.Contains("╔═", app.Screen);
    }

    static void Choose(TestApp app, string submenu, string option, string shown)
    {
        app.ClickOn("オプション(O)");
        app.ClickOn(submenu);
        Assert.Contains(shown, app.Screen);
        app.ClickOn(option);
    }

    [TestMethod]
    public void A_key_for_an_option_stands_in_the_menu()
    {
        using var app = new TestApp((".settings/keybindings.json", """{ "options.toggleLineNumbers": "ctrl+k q" }"""), ("a.txt", "text"));
        app.Open("a.txt");
        app.Press("ctrl+k q");
        Assert.DoesNotContain("  1  text", app.Screen);
        app.ClickOn("オプション(O)");
        app.ClickOn("エディタ");
        Assert.MatchesRegex(" 行番号 +Ctrl\\+K Q +│", app.Screen);
    }

    [TestMethod]
    public void A_number_is_asked_for_and_checked()
    {
        using var app = new TestApp((".settings/settings.json", "{ }"));
        void Ask(string number)
        {
            app.ClickOn("オプション(O)");
            app.ClickOn("Markdown");
            app.ClickOn("行の最大の幅…");
            app.Type(number);
            app.Press("enter");
        }
        Ask("0");
        Assert.Contains("1 以上の数を入力してください", app.Screen);
        Assert.AreEqual("{ }", app.Read(".settings/settings.json"));
        Ask("100");
        Assert.AreEqual(100, app.Workbench.Settings.Markdown.WrapWidth);
    }

    [TestMethod]
    public void The_help_menu_has_the_reference_and_the_version()
    {
        using var app = new TestApp((".settings/settings.json", "{ }"));
        app.Press("alt+h");
        app.ClickOn("リファレンス");
        app.WaitFor(() => app.Screen.Contains("キー操作と設定"), "the reference");
        app.Press("alt+h");
        app.ClickOn("バージョン情報");
        Assert.Contains($"バージョン {HelpFeature.Version}", app.Screen);
        Assert.Contains("従来の端末", app.Screen);
    }

    [TestMethod]
    public void A_hidden_menu_bar_shows_while_a_menu_is_open()
    {
        using var app = new TestApp(("a.txt", "text"));
        app.Workbench.MenuBar.MaxHeight = 0;
        app.Tick();
        Assert.DoesNotContain("ファイル(F)", app.Screen);
        app.Press("f10");
        Assert.AreEqual((2, 0), app.Find("ファイル(F)"));
        app.Press("down");
        Assert.AreEqual(1, app.Find("╭──").Y);
        app.Press("escape", "escape");
        Assert.DoesNotContain("ファイル(F)", app.Screen);
    }
}
