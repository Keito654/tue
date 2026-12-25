using Tue.App;
using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Tests.App;

[TestClass]
public class ShellTests
{
    const string Settings = ".settings/settings.json";

    static TestApp Start(string settings = "{}", int columns = 60, int rows = 16) => new(columns, rows, (Settings, settings), ("a.txt", "日本語\ntwo"), ("b.txt", "b"), ("c.txt", "c"));

    static void Run(TestApp app, params string[] commands)
    {
        foreach (var id in commands) { app.Workbench.Commands[id].Run(); app.Tick(); }
    }

    /// <summary>Opens files next to each other, and the last one stays selected.</summary>
    static void Open(TestApp app, params string[] files)
    {
        foreach (var file in files)
        {
            app.Open(file);
            app.Workbench.ActiveTab!.IsPreview = false;
        }
        app.Tick();
    }

    static string[] Rows(TestApp app) => [.. app.Screen.Split('\n').Select(row => row.Replace(Path.GetFileName(app.Root), "root      ").TrimEnd())];

    static void AssertRows(TestApp app, int from, string expected) => Assert.AreEqual(expected, string.Join('\n', Rows(app)[from..(from + expected.Split('\n').Length)]), app.Screen);

    static Color? ColorAt(TestApp app, int x, int y) => app.Driver.Screen[x, y].Style.TryGetForeground(out var color) ? color : null;

    static void Drag(TestApp app, (int X, int Y) from, (int X, int Y) to)
        => app.Type($"\e[<0;{from.X + 1};{from.Y + 1}M\e[<32;{to.X + 1};{to.Y + 1}M\e[<0;{to.X + 1};{to.Y + 1}m");

    [TestMethod]
    public void All_parts_share_one_frame()
    {
        using var app = Start(columns: 80, rows: 24);
        Open(app, "a.txt");
        Run(app, "tab.splitRight", "panel.problems", "panel.shorter");
        AssertRows(app, 1, """
            ╭──────────────────────────────╮╭─────────╮             ╭─────────╮
            │ ファイル  検索  変更       ⋮ ││ a.txt ✕ │          ⋮  │ a.txt ✕ │          ⋮
            ├──────────────────────────────┼╯         ╰────────────┬╯         ╰────────────╮
            │⌄ root                        │  1  日本語            │  1  日本語            │
            │  › .settings                 │  2  two               │  2  two               │
            │  a.txt                       │                       │                       │
            │  b.txt                       │                       │                       │
            │  c.txt                       │                       │                       │
            │                              ├───────────────────────┴───────────────────────┤
            │                              │ ターミナル  問題  参照                      ⋮ │
            │                              ├───────────────────────────────────────────────┤
            │                              │ 問題はありません                              │
            """);
    }

    [TestMethod]
    [DataRow("ctrl+k z")]
    [DataRow("escape escape")]
    public void Zen_leaves_only_the_text_until_it_ends(string end)
    {
        using var app = Start("""{ "editor": { "wordWrap": true } }""", columns: 80, rows: 16);
        Open(app, "b.txt", "a.txt");
        Run(app, "panel.problems");
        app.Workbench.Editors.FocusActive();
        app.Press("down");
        var before = app.Screen;
        app.Press("ctrl+k z");
        Assert.Contains("Esc を 2 回押すと戻ります", app.Screen);
        app.Workbench.Info("");
        app.Tick();
        AssertRows(app, 0, $"""
            ╭{new string('─', 78)}╮
            │  1  日本語                                                                   │
            │  2  two                                                                      │
            """);
        Assert.AreEqual($"╰{new string('─', 78)}╯", Rows(app)[15]);
        app.Type("x");
        app.Press("backspace", "ctrl+z", "ctrl+z");
        app.Workbench.Error("だめでした");
        app.Tick();
        Assert.Contains("だめでした", Rows(app)[15], "A message still has its row.");
        app.Workbench.Info("");
        app.Press(end);
        Assert.AreEqual(before, app.Screen);
        Assert.AreEqual("""{ "editor": { "wordWrap": true } }""", app.Read(Settings));
    }

    [TestMethod]
    public void Escape_closes_something_first_and_leaves_Zen_only_when_nothing_is_open()
    {
        using var app = Start();
        Open(app, "a.txt");
        app.Press("ctrl+k z", "ctrl+f");
        app.Type("two");
        app.Press("escape");
        Assert.IsFalse(app.Editor.Selection.IsEmpty, "It closed the find bar, which had selected the match.");
        app.Press("escape");
        Assert.IsTrue(app.Editor.Selection.IsEmpty);
        Assert.DoesNotContain("ファイル(F)", app.Screen);
        app.Press("escape");
        Assert.Contains("ファイル(F)", app.Screen);
    }

    [TestMethod]
    public void The_frame_stays_whole_without_the_sidebar_and_with_a_maximized_panel()
    {
        using var app = Start("""{ "terminal": { "shell": "/bin/sh", "args": ["-c", "printf ready; exec cat"] } }""");
        Open(app, "a.txt");
        Run(app, "sidebar.toggle");
        AssertRows(app, 1, """
             ╭─────────╮
             │ a.txt ✕ │                                             ⋮
            ╭╯         ╰───────────────────────────────────────────────╮
            │  1  日本語                                               │
            """);
        Run(app, "terminal.fullscreen");
        app.WaitFor(() => app.Screen.Contains("ready"), "the terminal");
        AssertRows(app, 1, """
            ╭──────────────────────────────────────────────────────────╮
            │ ターミナル  問題  参照                              +  ⋮ │
            ├────┬─────────────────────────────────────────────────────┤
            │[>1]│ ready                                               │
            """);
        Assert.StartsWith("╰───", Rows(app)[14]);
        Run(app, "sidebar.toggle");
        AssertRows(app, 1, """
            ╭──────────────────────────────┬───────────────────────────╮
            │ ファイル  検索  変更       ⋮ │ ターミナル  問題  »  +  ⋮ │
            ├──────────────────────────────┼────┬──────────────────────┤
            """);
    }

    [TestMethod]
    [DataRow("a.txt", "日本語日本語日本語日本語日本語日本語日本語日本語日本語")]
    [DataRow("a.txt", "a日本語日本語日本語日本語日本語日本語日本語日本語日本語")]
    public void Full_width_text_next_to_the_frame_stays_whole(string path, string text)
    {
        using var app = Start();
        app.Write(path, text + "\n" + text);
        Open(app, path);
        Run(app, "tab.splitRight");
        app.Press("ctrl+home");
        foreach (var key in (string[])["x", "x", "backspace", "down", "end", "x", "home", "delete", "ctrl+z"])
        {
            if (key.Length > 1) app.Press(key); else app.Type(key);
            var drawn = app.Screen;
            // A new size draws everything from the beginning.
            app.Resize(61, 16);
            app.Resize(60, 16);
            Assert.AreEqual(app.Screen, drawn, key);
        }
    }

    [TestMethod]
    [DataRow("日本語日本語日本語日本語日本語日本語")]
    [DataRow("a日本語日本語日本語日本語日本語日本語")]
    public void What_is_hidden_does_not_cut_the_text_in_its_place(string text)
    {
        using var app = Start();
        app.Write("a.txt", string.Join('\n', Enumerable.Repeat(text, 9)));
        Open(app, "a.txt");
        Run(app, "sidebar.toggle");
        AssertStays(((RowList)app.Workbench.Sidebar.Current!.FocusTarget).Redraw);

        Open(app, "b.txt");
        var hidden = app.Editor;
        Run(app, "tab.splitRight");
        Open(app, "a.txt");
        Run(app, "editor.maximizeGroup");
        AssertStays(hidden.Redraw);

        void AssertStays(Action change)
        {
            var drawn = app.Screen;
            change();
            app.Tick();
            Assert.AreEqual(drawn, app.Screen);
        }
    }

    [TestMethod]
    public void Any_size_can_be_drawn()
    {
        using var app = Start();
        Open(app, "a.txt", "b.txt");
        Run(app, "tab.splitRight", "tab.splitDown", "panel.problems");
        foreach (var position in (string[])["panel.dockRight", "panel.dockBottom"])
        {
            Run(app, position);
            for (var size = 40; size > 0; size -= 3)
            {
                app.Resize(size, 16);
                app.Resize(60, size);
                app.Resize(size, size);
            }
        }
        app.Resize(60, 16);
        Assert.Contains("問題はありません", app.Screen);
    }

    [TestMethod]
    public void Only_the_chosen_tab_has_a_box_and_a_cross()
    {
        using var app = Start();
        Run(app, "sidebar.toggle");
        Open(app, "a.txt", "b.txt", "c.txt");
        app.Type("x");
        app.ClickOn("b.txt");
        AssertRows(app, 1, """
                    ╭─────────╮
              a.txt │ b.txt ✕ │ ● c.txt                              ⋮
            ╭───────╯         ╰────────────────────────────────────────╮
            """);
        app.Driver.Click(app.Find("a.txt").X, 2, TerminalMouseButton.Middle);
        app.Tick();
        AssertRows(app, 1, """
             ╭─────────╮
             │ b.txt ✕ │ ● c.txt                                     ⋮
            ╭╯         ╰───────────────────────────────────────────────╮
            """);
        app.ClickOn("✕");
        Assert.AreEqual("c.txt", Path.GetFileName(app.Workbench.ActiveTab!.Document!.Path));
    }

    [TestMethod]
    public void Tabs_that_find_no_room_are_behind_arrows()
    {
        using var app = Start(columns: 40);
        Run(app, "sidebar.toggle");
        Open(app, "a.txt", "b.txt", "c.txt", ".settings/settings.json");
        AssertRows(app, 1, """
                         ╭─────────────────╮
              ‹ t  c.txt │ settings.json ✕ │     ⋮
            ╭────────────╯                 ╰───────╮
            """);
        app.ClickOn("‹");
        Assert.AreEqual("c.txt", app.Workbench.ActiveTab!.Title);
        // The wheel moves the tabs and selects none of them.
        app.Driver.Wheel(10, 2, 1);
        app.Tick();
        app.Driver.Wheel(10, 2, 1);
        app.Tick();
        Assert.AreEqual("c.txt", app.Workbench.ActiveTab!.Title);
        AssertRows(app, 1, """
                              ╭─────────╮
                 a.txt  b.txt │ c.txt ✕ │ se ›   ⋮
            ╭─────────────────╯         ╰──────────╮
            """);
    }

    [TestMethod]
    public void A_tab_moves_where_it_is_dragged()
    {
        using var app = Start();
        Run(app, "sidebar.toggle");
        Open(app, "a.txt", "b.txt", "c.txt");
        Drag(app, app.Find("c.txt"), app.Find("a.txt"));
        CollectionAssert.AreEqual((string[])["c.txt", "a.txt", "b.txt"], app.Workbench.Editors.Active.Tabs.Select(tab => tab.Title).ToArray());
        Assert.AreEqual("c.txt", app.Workbench.ActiveTab!.Title);
    }

    [TestMethod]
    public void The_chosen_tab_is_whole_again_after_it_was_dragged()
    {
        using var app = Start();
        Run(app, "sidebar.toggle");
        string[] names = [.. Enumerable.Range(1, 4).Select(i => $"日本語の名前{i}.txt")];
        foreach (var name in names) app.Write(name, "");
        Open(app, names);
        Run(app, "tab.next");
        var (x, y) = app.Find(names[0]);
        app.Type($"\e[<0;{x + 1};{y + 1}M");
        app.Type($"\e[<32;51;{y + 1}M");
        Assert.DoesNotContain($"{names[0]} ✕ │", Rows(app)[y]);
        app.Type($"\e[<0;51;{y + 1}m");
        Assert.AreEqual(names[0], app.Workbench.ActiveTab!.Title);
        Assert.AreNotEqual(names[0], app.Workbench.Editors.Active.Tabs[0].Title);
        var row = Rows(app)[y];
        Assert.Contains($"│ {names[0]} ✕ │", row);
        app.Resize(61, 16);
        app.Resize(60, 16);
        Assert.AreEqual(Rows(app)[y], row);
    }

    [TestMethod]
    public void A_tab_that_closes_while_it_is_dragged_ends_the_drag()
    {
        using var app = Start();
        Run(app, "sidebar.toggle");
        Open(app, "a.txt", "b.txt", "c.txt");
        var (x, y) = app.Find("c.txt");
        app.Type($"\e[<0;{x + 1};{y + 1}M");
        Run(app, "tab.close");
        app.Type($"\e[<32;{app.Find("a.txt").X + 1};{y + 1}M");
        CollectionAssert.AreEqual((string[])["a.txt", "b.txt"], app.Workbench.Editors.Active.Tabs.Select(tab => tab.Title).ToArray());
    }

    [TestMethod]
    public void Tabs_can_be_a_single_line_or_come_out_under_the_pointer()
    {
        using var app = Start("""{ "editor": { "tabBarStyle": "hidden" } }""");
        Run(app, "sidebar.toggle");
        Open(app, "a.txt");
        const string Line = """
            ╭──────────────────────────────────────────────────────────╮
            │  1  日本語                                               │
            """;
        AssertRows(app, 1, Line);
        app.Workbench.ChangeSettings(("editor.tabBarStyle", "auto-hide"));
        app.Tick();
        AssertRows(app, 1, Line);
        app.Point(20, 1);
        app.WaitFor(() => app.Screen.Contains("a.txt ✕"), "the tabs");
        app.Point(20, 4);
        Thread.Sleep(150);
        app.Tick();
        Assert.Contains("a.txt ✕", app.Screen);
        app.Point(20, 9);
        app.WaitFor(() => !app.Screen.Contains("a.txt ✕"), "the tabs to hide");
        AssertRows(app, 1, Line);
        app.Workbench.ChangeSettings(("editor.tabBarStyle", "extended"));
        app.Tick();
        Assert.Contains("a.txt ✕", app.Screen);
    }

    [TestMethod]
    public void Panels_that_find_no_room_are_in_a_list()
    {
        using var app = Start("""{ "sidebar": { "width": 16 } }""");
        AssertRows(app, 1, """
            ╭────────────────╮╭──────────╮
            │ ファイル  »  ⋮ ││ ようこそ │                           ⋮
            ├────────────────┼╯          ╰─────────────────────────────╮
            """);
        app.ClickOn("»");
        app.ClickOn("検索");
        Assert.AreEqual("search", app.Workbench.Sidebar.Current!.Id);
        AssertRows(app, 2, """
            │ 検索      »  ⋮ ││ ようこそ │                           ⋮
            """);
    }

    [TestMethod]
    [DataRow("label", " ファイル  検索  変更       ⋮")]
    [DataRow("icon", " ⌂  ⌕  ⎇                    ⋮")]
    [DataRow("label-icon", " ⌂ ファイル  ⌕ 検索      »  ⋮")]
    public void The_names_of_panels_can_have_icons(string style, string header)
    {
        using var app = Start($$"""{ "sidebar": { "tabStyle": "{{style}}" } }""");
        Assert.AreEqual(header, Rows(app)[2].Split('│')[1].TrimEnd());
    }

    [TestMethod]
    public void The_order_of_panels_is_a_setting_and_can_be_changed_in_place()
    {
        using var app = Start("""{ "sidebar": { "panelOrder": ["search", "nothing"] } }""");
        Assert.Contains(" 検索  ファイル  変更 ", app.Screen);
        Run(app, "sidebar.movePanelRight");
        Assert.Contains(" 検索  変更  ファイル ", app.Screen);
        Assert.Contains("\"changes\"", app.Read(Settings));
        Run(app, "sidebar.movePanelRight");
        Assert.Contains(" 検索  変更  ファイル ", app.Screen);
    }

    [TestMethod]
    public void The_panel_can_be_on_the_right()
    {
        using var app = Start("""{ "panel": { "position": "right" } }""", columns: 80);
        Open(app, "a.txt");
        Run(app, "sidebar.toggle", "panel.problems");
        AssertRows(app, 1, """
             ╭─────────╮              ╭────────────────────────────────────────────────────╮
             │ a.txt ✕ │            ⋮ │ ターミナル  問題  参照                           ⋮ │
            ╭╯         ╰──────────────┼────────────────────────────────────────────────────┤
            │  1  日本語              │ 問題はありません                                   │
            """);
        Run(app, "panel.dockBottom");
        AssertRows(app, 1, """
            ╭──────────────────────────────────────────────────────────────────────────────╮
            │  1  日本語                                                                   │
            │  2  two                                                                      │
            │                                                                              │
            │                                                                              │
            ├──────────────────────────────────────────────────────────────────────────────┤
            │ ターミナル  問題  参照                                                     ⋮ │
            ├──────────────────────────────────────────────────────────────────────────────┤
            """);
        Assert.Contains("bottom", app.Read(Settings));
    }

    [TestMethod]
    public void A_divider_can_be_dragged_and_lights_up_under_the_pointer()
    {
        using var app = Start(columns: 80, rows: 24);
        Open(app, "a.txt");
        Run(app, "panel.problems");
        var (_, y) = app.Find("ターミナル");
        var plain = ColorAt(app, 50, y - 1);
        app.Point(50, y - 1);
        Assert.AreEqual(plain, ColorAt(app, 50, y - 1));
        app.WaitFor(() => ColorAt(app, 50, y - 1) != plain, "the highlight");
        app.Point(50, y - 4);
        app.WaitFor(() => ColorAt(app, 50, y - 1) == plain, "the highlight to go");
        Drag(app, (50, y - 1), (50, y + 3));
        Assert.AreEqual(y + 4, app.Find("ターミナル").Y);
        Drag(app, (31, 10), (20, 10));
        Assert.AreEqual('│', app.Driver.Screen[20, 10].Text[0]);
        app.Workbench.ChangeSettings(("appearance.highlightDividers", false));
        app.Tick();
        app.Point(20, 10);
        Thread.Sleep(400);
        app.Tick();
        Assert.AreEqual(plain, ColorAt(app, 20, 10));
    }

    [TestMethod]
    public void The_active_one_of_several_groups_is_marked_unless_a_panel_has_the_focus()
    {
        using var app = Start();
        Run(app, "sidebar.toggle");
        Open(app, "a.txt");
        var plain = ColorAt(app, 1, 1);
        Run(app, "tab.splitRight");
        var (left, right) = (ColorAt(app, 1, 1), ColorAt(app, app.Workbench.Editors.Active.Bounds.X, 1));
        Assert.AreEqual(plain, left);
        Assert.AreNotEqual(plain, right);
        Run(app, "focus.editorLeft");
        Assert.AreEqual(right, ColorAt(app, 1, 1));
        Run(app, "command.palette");
        Assert.AreEqual(right, ColorAt(app, 1, 1));
        app.Press("esc");
        Run(app, "panel.problems");
        Assert.AreEqual(plain, ColorAt(app, 1, 1));
        Run(app, "command.palette");
        Assert.AreEqual(plain, ColorAt(app, 1, 1));
        app.Press("esc");
        app.Workbench.Editors.FocusActive();
        app.Tick();
        Assert.AreEqual(right, ColorAt(app, 1, 1));
        app.Workbench.ChangeSettings(("appearance.highlightActiveGroupBorder", false));
        app.Tick();
        Assert.AreEqual(plain, ColorAt(app, 1, 1));
    }

    [TestMethod]
    public void The_pointer_takes_the_shape_of_what_is_below()
    {
        using var app = Start();
        Open(app, "a.txt");
        string Shape() => app.Output[(app.Output.LastIndexOf("\e]22;", StringComparison.Ordinal) + 5)..].Split('\e')[0];
        app.Point(40, 6);
        Assert.AreEqual("text", Shape());
        app.Point(31, 8);
        Assert.AreEqual("ew-resize", Shape());
        app.Point(app.Find("検索").X, 2);
        Assert.AreEqual("pointer", Shape());
        app.Point(10, 12);
        Assert.AreEqual("default", Shape());
        app.Point(40, 6);
        app.Workbench.ChangeSettings(("appearance.pointerShapes", false));
        app.Tick();
        Assert.AreEqual("default", Shape());
        app.Point(31, 8);
        Assert.AreEqual("default", Shape());
    }

    [TestMethod]
    public void The_sidebar_and_the_panel_slide_only_when_asked_to()
    {
        using var app = Start();
        Open(app, "a.txt");
        app.Workbench.Commands["sidebar.toggle"].Run();
        app.Driver.Tick();
        Assert.AreEqual(1, app.Workbench.Editors.Bounds.X);

        app.Workbench.ChangeSettings(("appearance.animations", true), ("appearance.animationDuration", 300));
        app.Tick();
        var steps = new List<int>();
        Run(app, "sidebar.toggle");
        app.WaitFor(() => { steps.Add(app.Workbench.Editors.Bounds.X); return steps[^1] == 32; }, "the sidebar");
        Assert.IsGreaterThan(3, steps.Distinct().Count());
        CollectionAssert.AreEqual(steps.Order().ToArray(), steps);
        // The other direction, before the first one is done.
        Run(app, "panel.problems", "panel.toggle");
        app.WaitFor(() => !app.Workbench.BottomPanels.IsVisible, "the panel to hide");
        Assert.IsFalse(app.Workbench.IsBottomPanelVisible);
    }

    [TestMethod]
    public void A_panel_that_got_less_than_it_wanted_grows_at_the_first_step()
    {
        using var app = Start(columns: 80, rows: 24);
        Open(app, "a.txt");
        Run(app, "panel.problems");
        var top = app.Find("問題  参照").Y;
        Run(app, "panel.taller");
        Assert.AreEqual(top - 1, app.Find("問題  参照").Y);
    }

    [TestMethod]
    public void A_panel_that_slides_in_from_the_right_leaves_the_frame_whole()
    {
        using var app = Start("""{ "panel": { "position": "right" }, "appearance": { "animations": true, "animationDuration": 100 } }""", columns: 90);
        Open(app, "a.txt");
        Run(app, "panel.problems");
        app.WaitFor(() => app.Workbench.Editors.Bounds.Width == 18, "the panel to open");
        foreach (var width in (int[])[57, 18, 57, 18, 57])
        {
            Run(app, "panel.toggle");
            app.WaitFor(() =>
            {
                foreach (var row in app.Shown.Split('\n')[4..^2]) Assert.EndsWith("│", row);
                return app.Workbench.Editors.Bounds.Width == width;
            }, "the panel to slide");
            Assert.AreEqual(app.Screen, app.Shown);
        }
    }

    [TestMethod]
    public void The_menu_bar_can_be_hidden_and_its_menus_still_open()
    {
        using var app = Start();
        app.Press("shift+alt+m");
        Assert.StartsWith("╭──", app.Screen);
        Assert.Contains("Shift+Alt+M で戻せます", app.Screen);
        app.Press("alt+f");
        Assert.Contains("新しいファイル", app.Screen);
        app.Press("escape", "shift+alt+m");
        Assert.Contains("ファイル(F)", app.Screen);
    }

    [TestMethod]
    public void The_status_bar_tells_about_the_file()
    {
        using var app = Start(columns: 100);
        app.Write("d.go", "\tx\r\n");
        Open(app, "a.txt");
        Assert.EndsWith("Ln 1, Col 1   Spaces: 4   UTF-8   LF   Plain Text", Rows(app)[15]);
        Open(app, "d.go");
        app.WaitFor(() => app.Screen.Contains("Go"), "the language");
        Assert.EndsWith("Ln 1, Col 1   Tab Size: 4   UTF-8   CRLF   Go", Rows(app)[15]);
        // What the program has to say comes first.
        app.Workbench.Info(new string('長', 30));
        app.Tick();
        Assert.StartsWith(" " + new string('長', 30), Rows(app)[15]);
        Assert.EndsWith("  Go", Rows(app)[15]);
    }

    [TestMethod]
    public void An_empty_window_offers_commands_to_begin_with()
    {
        using var app = Start(rows: 24);
        Run(app, "sidebar.toggle");
        Assert.Contains("ターミナルのテキストエディタ", app.Screen);
        app.Press("down", "enter");
        Assert.AreEqual("", app.Text);
        Run(app, "tab.close");
        app.ClickOn("コマンドパレット");
        app.WaitFor(() => app.Workbench.Focused is InputBox, "the palette");
    }
}
