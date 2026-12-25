using System.Text.Json;
using System.Text.Json.Nodes;
using Tue.App;
using Tue.Editing;
using Tue.Settings;

namespace Tue.Tests.App;

[TestClass]
public class SettingsTabTests
{
    const string Settings = ".settings/settings.json";

    static TestApp Opened(string settings = "{ }", int columns = 130, int rows = 40)
    {
        var app = new TestApp(columns, rows, (Settings, settings), ("a.txt", "text"));
        app.Press("ctrl+k ,");
        return app;
    }

    /// <summary>The default for Markdown is not a setting but an entry of one.</summary>
    static IEnumerable<(string Key, JsonNode? Value)> Leaves(JsonObject section, string prefix = "")
        => section.SelectMany(setting => setting.Value is JsonObject { Count: > 0 } inner && setting.Key != "languageOverrides" ? Leaves(inner, $"{prefix}{setting.Key}.") : [($"{prefix}{setting.Key}", setting.Value)]);

    [TestMethod]
    public void The_table_has_every_setting_once_and_nothing_else()
    {
        var expected = Leaves(SettingsFile.ToJson(new())).Select(setting => setting.Key).Order().ToArray();
        CollectionAssert.AreEqual(expected, SettingTable.Items.Where(item => item is { Kind: not SettingKind.Command, CanBeUnset: false }).Select(item => item.Key).Order().ToArray());
    }

    [TestMethod]
    public void Each_setting_has_the_control_for_its_values()
    {
        foreach (var (key, value) in Leaves(SettingsFile.ToJson(new())))
        {
            var item = SettingTable.Find(key)!;
            Assert.AreEqual(value!.GetValueKind() switch
            {
                JsonValueKind.True or JsonValueKind.False => SettingKind.Toggle,
                JsonValueKind.Number => SettingKind.Number,
                JsonValueKind.String => key == "terminal.shell" ? SettingKind.Text : SettingKind.Choice,
                _ => SettingKind.File,
            }, item.Kind, key);
            if (item.Kind == SettingKind.Number) Assert.IsNull(item.Parse(value.ToString()).Error, key);
            Assert.IsLessThanOrEqualTo(34, CellText.Width(item.Note.Length > 0 ? $"{item.Label} ({item.Note})" : item.Label, 4), item.Label);
        }
    }

    [TestMethod]
    public void The_choices_are_all_that_the_file_takes()
    {
        var types = new Dictionary<string, Type>
        {
            ["appearance.icons"] = typeof(IconSet), ["appearance.scrollbarGlyphs"] = typeof(ScrollbarGlyphs), ["appearance.colorDepth"] = typeof(ColorDepth), ["editor.wordWrapBreak"] = typeof(WordWrapBreak),
            ["editor.cursorStyle"] = typeof(CursorStyle), ["editor.tabBarStyle"] = typeof(TabBarStyle), ["editor.gutterStyle"] = typeof(GutterStyle), ["editor.borderStyle"] = typeof(BorderLines),
            ["editor.selectionStyle"] = typeof(SelectionStyle), ["terminal.selectionStyle"] = typeof(SelectionStyle), ["editor.diffMode"] = typeof(DiffMode), ["editor.diffContext"] = typeof(DiffContext),
            ["sidebar.tabStyle"] = typeof(SidebarTabStyle), ["panel.position"] = typeof(PanelPosition), ["git.fileView"] = typeof(GitFileView), ["editor.encoding"] = typeof(Tue.Text.TextEncoding),
        };
        using var app = new TestApp((Settings, "{ }"));
        foreach (var item in SettingTable.Items.Where(item => item is { Kind: SettingKind.Choice, CanBeUnset: false, Key: not "theme" }))
        {
            // "theme" draws the same borders as "default".
            Assert.HasCount(Enum.GetNames(types[item.Key]).Length - (item.Key == "editor.borderStyle" ? 1 : 0), item.Choices, item.Key);
            foreach (var (value, _) in item.Choices) Assert.IsTrue(app.Workbench.ChangeSettings((item.Key, value)), $"{item.Key}: {value}");
        }
    }

    [TestMethod]
    public void Looks_like_the_form_of_ttt()
    {
        using var app = Opened("""{ "editor": { "borderStyle": "rounded" } }""");
        var (left, top) = app.Find("一般");
        string Row(int y) => string.Concat(Enumerable.Range(left, 130 - left).Where(x => !app.Driver.Screen[x, y].IsWideContinuation).Select(x => app.Driver.Screen[x, y].Text)).TrimEnd(' ', '│');
        Assert.StartsWith("一般  エディタ  Markdown  外観  エクスプローラー  サイドバー  ターミナル  差分  言語サーバー", Row(top));
        Assert.StartsWith("──────────", Row(top + 1));
        Assert.AreEqual("", Row(top + 2));
        Assert.StartsWith("ファイル ──────────", Row(top + 3));
        Assert.MatchesRegex("^  新しいファイルの文字コード +❯ UTF-8 +⌄$", Row(top + 4));
        Assert.MatchesRegex(@"^  ほかで変更されたファイルの読み直し +\[x\]$", Row(top + 5));
        var buttons = app.Find(" 適用 ").Y;
        Assert.EndsWith("キャンセル   適用", Row(buttons));
        Assert.StartsWith("──────────", Row(buttons - 1));

        app.ClickOn("外観");
        Assert.MatchesRegex(@"  色の数 \(再起動後\) +❯ 自動 ", app.Screen);
    }

    [TestMethod]
    public void Changes_wait_until_they_are_applied_and_only_they_are_saved()
    {
        using var app = Opened();
        app.Press("right", "down");
        app.Press("tab");
        // The width of the indentation comes first, then its switches.
        app.Press("space");
        Assert.AreEqual("{ }", app.Read(Settings));
        Assert.IsTrue(app.Workbench.Settings.Editor.InsertSpaces);
        Assert.Contains("適用していない変更: 1 件", app.Screen);
        app.Press("up");
        app.Type("8");
        Assert.Contains("適用していない変更: 2 件", app.Screen);
        // Back to what it was.
        app.Press("down", "down", "space", "space");
        Assert.Contains("適用していない変更: 2 件", app.Screen);
        app.Press("shift+tab", "shift+tab", "shift+tab", "shift+tab", "enter");
        Assert.DoesNotContain("適用していない変更", app.Screen);
        using var saved = JsonDocument.Parse(app.Read(Settings));
        Assert.AreEqual("""{"editor":{"insertSpaces":false,"tabSize":8}}""", JsonSerializer.Serialize(saved));
        Assert.AreEqual((8, false), (app.Workbench.Settings.Editor.TabSize, app.Workbench.Settings.Editor.InsertSpaces));
        Assert.AreEqual("設定", app.Workbench.ActiveTab!.Title);
    }

    [TestMethod]
    public void Markdown_can_follow_the_settings_of_every_file_or_have_its_own()
    {
        using var app = Opened();
        app.ClickOn("Markdown");
        Assert.MatchesRegex("行の折り返し +❯ 折り返す ", app.Screen);
        Assert.MatchesRegex("折り返す桁 .+❯ エディタの設定に合わせる", app.Screen);
        // The default entry has to stay when the first value of the user makes one in the file.
        app.Press("tab", "tab");
        app.Type("60");
        app.Press("ctrl+s");
        Assert.AreEqual((true, 60, WordWrapBreak.Word), app.Workbench.Settings.Editor.WordWrapIn("markdown"));
        Assert.AreEqual((false, 0, WordWrapBreak.Word), app.Workbench.Settings.Editor.WordWrapIn("csharp"));
        app.ClickOn("❯ 折り返す");
        app.ClickOn(" エディタの設定に合わせる ");
        app.ClickOn("❯ 60");
        app.Press("backspace", "ctrl+s");
        Assert.AreEqual((false, 0, WordWrapBreak.Word), app.Workbench.Settings.Editor.WordWrapIn("markdown"));
        Assert.MatchesRegex("行の折り返し +❯ エディタの設定に合わせる", app.Screen);
        app.ClickOn("❯ エディタの設定に合わせる");
        app.ClickOn(" 折り返す ");
        app.Press("ctrl+s");
        Assert.IsTrue(app.Workbench.Settings.Editor.WordWrapIn("markdown").IsOn);
    }

    [TestMethod]
    public void A_choice_opens_a_list_below_it()
    {
        using var app = Opened();
        app.ClickOn("外観");
        app.ClickOn("枠線の種類");
        var (x, y) = app.Find("❯ 角丸");
        Assert.AreEqual("テ", app.Driver.Screen[x + 1, y + 2].Text);
        Assert.AreEqual("角", app.Driver.Screen[x + 1, y + 3].Text);
        app.Press("down", "down", "enter");
        Assert.Contains("❯ 二重線", app.Screen);
        Assert.AreEqual("{ }", app.Read(Settings));
        app.Press("space", "escape");
        Assert.Contains("❯ 二重線", app.Screen);
        app.Press("ctrl+s");
        Assert.AreEqual(BorderLines.Double, app.Workbench.Settings.Editor.BorderStyle);

        app.ClickOn("❯ default-dark");
        app.ClickOn(" dracula ");
        app.ClickOn(" 適用 ");
        Assert.AreEqual("dracula", app.Workbench.Settings.Theme);
    }

    [TestMethod]
    public void A_value_out_of_range_is_refused_and_nothing_is_saved()
    {
        using var app = Opened();
        app.ClickOn("エディタ");
        app.ClickOn("自動インデント");
        app.ClickOn("インデントの幅");
        app.Type("99");
        app.ClickOn("Markdown");
        app.ClickOn(" 適用 ");
        Assert.Contains("インデントの幅: 1 から 16 までの数を入力してください", app.Screen);
        Assert.AreEqual("{ }", app.Read(Settings));
        // The field has the focus again, with its text selected.
        app.Type("2");
        app.Press("ctrl+s");
        Assert.AreEqual((2, false), (app.Workbench.Settings.Editor.TabSize, app.Workbench.Settings.Editor.AutoIndent));
    }

    [TestMethod]
    public void Cancelling_or_closing_drops_the_changes_and_opening_again_keeps_them()
    {
        using var app = Opened();
        app.ClickOn("[x]");
        app.Open("a.txt");
        app.Press("ctrl+k ,");
        Assert.HasCount(2, app.Workbench.Editors.Tabs.ToArray());
        Assert.Contains("適用していない変更: 1 件", app.Screen);
        app.ClickOn(" キャンセル ");
        Assert.AreEqual("a.txt", app.Workbench.ActiveTab!.Title);
        app.Press("ctrl+k ,");
        Assert.DoesNotContain("適用していない変更", app.Screen);
        app.ClickOn("[x]");
        app.Press("escape");
        Assert.Contains("適用していない変更: 1 件", app.Screen);
        app.Press("ctrl+w", "ctrl+k ,");
        Assert.DoesNotContain("適用していない変更", app.Screen);
        Assert.AreEqual("{ }", app.Read(Settings));
    }

    [TestMethod]
    public void Follows_changes_from_elsewhere_and_keeps_its_own()
    {
        using var app = Opened();
        app.ClickOn("エディタ");
        app.ClickOn("自動インデント");
        app.Workbench.ChangeSettings(("editor.tabSize", 3));
        app.Tick();
        Assert.Contains("❯ 3 ", app.Screen);
        Assert.Contains("適用していない変更: 1 件", app.Screen);
        app.Press("ctrl+s");
        Assert.AreEqual((3, false), (app.Workbench.Settings.Editor.TabSize, app.Workbench.Settings.Editor.AutoIndent));
    }

    [TestMethod]
    public void Every_setting_can_be_reached_in_a_small_window()
    {
        using var app = Opened(columns: 80, rows: 16);
        for (var page = 0; page < SettingTable.Pages.Count; page++)
        {
            foreach (var item in SettingTable.Pages[page].Sections.SelectMany(section => section.Items))
            {
                app.Press("down");
                Assert.Contains(CellText.Fit(item.Label, 21)[..^1], app.Screen);
            }
            app.Press("tab", "tab", "tab");
            app.Press("right");
        }
        Assert.Contains("一般", app.Screen);
    }

    [TestMethod]
    public void A_panel_below_leaves_rows_for_the_settings()
    {
        using var app = Opened(columns: 80, rows: 24);
        app.Workbench.Commands["panel.problems"].Run();
        app.Press("shift+f6");
        Assert.AreEqual("設定", app.Workbench.ActiveTab!.Title);
        Assert.Contains("新しいファイルの文字コード"[..8], app.Screen);
        Assert.Contains(" 適用 ", app.Screen);
        app.Press("down");
        Assert.Contains("新しいファイルの文字コード"[..8], app.Screen);
        app.Press("down");
        Assert.Contains("ほかで変更されたファイル"[..8], app.Screen);
        app.Press("space");
        Assert.Contains("適用していない変更"[..5], app.Screen);
        app.Press("end", "up", "home");
        Assert.Contains("新しいファイルの文字コード"[..8], app.Screen);
    }

    [TestMethod]
    public void Any_height_can_be_drawn()
    {
        using var app = Opened(columns: 80, rows: 40);
        app.Workbench.Commands["panel.problems"].Run();
        app.Press("shift+f6");
        foreach (var rows in Enumerable.Range(2, 38).Reverse())
        {
            app.Resize(80, rows);
            app.Press("home", "end", "down", "home", "pagedown", "pageup");
        }
        app.Resize(80, 40);
        Assert.Contains(" 適用 ", app.Screen);
    }

    [TestMethod]
    public void A_click_right_after_the_wheel_goes_to_the_setting_below_the_pointer()
    {
        using var app = Opened();
        var (x, y) = app.Find("[x]");
        app.Type($"\e[<64;{x + 1};{y + 1}M\e[<64;{x + 1};{y + 1}M\e[<0;{x + 1};{y + 1}M\e[<0;{x + 1};{y + 1}m");
        Assert.Contains("適用していない変更: 1 件", app.Screen);
        Assert.AreEqual("[ ]", string.Concat(Enumerable.Range(x, 3).Select(at => app.Driver.Screen[at, y].Text)));
    }

    [TestMethod]
    public void What_the_form_cannot_show_leads_to_the_file()
    {
        using var app = Opened();
        app.ClickOn("言語サーバー");
        app.ClickOn("settings.json で編集");
        Assert.AreEqual("settings.json", app.Workbench.ActiveTab!.Title);
        app.Workbench.Commands["settings.openJson"].Run();
        app.Tick();
        Assert.HasCount(2, app.Workbench.Editors.Tabs.ToArray());
    }

    [TestMethod]
    public void A_theme_that_cannot_be_read_is_not_chosen()
    {
        using var app = new TestApp((Settings, """{ "theme": "nord" }"""), (".settings/themes/broken.json", "{"));
        var before = Palette.Source;
        app.Press("ctrl+k ctrl+t");
        app.Type("broken");
        app.Press("enter");
        Assert.Contains("テーマ「broken」を読めません", app.Screen);
        Assert.AreSame(before, Palette.Source);
        Assert.AreEqual("""{ "theme": "nord" }""", app.Read(Settings));
    }

    [TestMethod]
    public void Choosing_a_theme_shows_each_one_and_escape_brings_the_old_one_back()
    {
        using var app = new TestApp((Settings, "{ }"));
        var before = Palette.Source;
        app.Press("ctrl+k ctrl+t");
        Assert.AreSame(before, Palette.Source);
        app.Press("down");
        Assert.AreNotSame(before, Palette.Source);
        app.Type("dracula");
        var dracula = Palette.Source;
        app.Press("escape");
        Assert.AreEqual("default-dark", app.Workbench.Settings.Theme);
        Assert.AreEqual(before["default.bg"], Palette.Source["default.bg"]);
        Assert.AreEqual("{ }", app.Read(Settings));

        app.Press("ctrl+k ctrl+t");
        app.Type("dracula");
        app.Press("enter");
        Assert.AreEqual("dracula", app.Workbench.Settings.Theme);
        Assert.AreEqual(dracula["default.bg"], Palette.Source["default.bg"]);
        Assert.Contains("\"theme\": \"dracula\"", app.Read(Settings));
    }
}
