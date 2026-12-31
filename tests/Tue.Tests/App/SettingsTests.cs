using System.Text.Json.Nodes;
using Tue.Settings;

namespace Tue.Tests.App;

[TestClass]
public class SettingsTests
{
    const string Settings = ".settings/settings.json";

    static TestApp With(string settings) => new((Settings, settings), ("a.txt", "あ"));

    static void AssertBecomes(string before, string after, params (string Key, JsonNode? Value)[] changes)
    {
        using var app = With(before);
        Assert.IsTrue(app.Workbench.ChangeSettings(changes), app.Screen);
        Assert.AreEqual(after, app.Read(Settings));
    }

    [TestMethod]
    public void Changing_a_setting_keeps_everything_else_in_the_file()
    {
        const string before = """
            // 手で書いた設定
            {
                "future": { "x": [1, 2] }, // 知らない項目
                "editor": {
                    "wordWrap": false, /* 折り返し */
                    "tabSize": 2 // 幅
                    // "lineNumbers": false
                }
            }
            """;
        const string after = """
            // 手で書いた設定
            {
                "future": { "x": [1, 2] }, // 知らない項目
                "editor": {
                    "wordWrap": true, /* 折り返し */
                    "tabSize": 2, // 幅
                    "indentGuides": true
                    // "lineNumbers": false
                },
                "terminal": {
                    "padding_x": 0
                }
            }
            """;
        AssertBecomes(before, after, ("editor.wordWrap", true), ("editor.indentGuides", true), ("terminal.padding_x", 0));
    }

    [TestMethod]
    [DataRow("{}", "{\n  \"theme\": \"nord\"\n}")]
    [DataRow("{\n}\n", "{\n  \"theme\": \"nord\"\n}\n")]
    [DataRow("{\n  // なし\n}\n", "{\n  \"theme\": \"nord\"\n  // なし\n}\n")]
    [DataRow("{ \"editor\": {} }", "{ \"editor\": {}, \"theme\": \"nord\" }")]
    [DataRow("{\r\n\t\"editor\": {},\r\n}\r\n", "{\r\n\t\"editor\": {},\r\n\t\"theme\": \"nord\",\r\n}\r\n")]
    [DataRow("{ \"editor\": {}, /* , */ }", "{ \"editor\": {}, \"theme\": \"nord\", /* , */ }")]
    [DataRow("{\n  \"editor\": {}\n  ,\n}", "{\n  \"editor\": {}\n  ,\n  \"theme\": \"nord\",\n}")]
    [DataRow("\uFEFF{ \"theme\": \"a\", \"theme\": \"b\" }", "{ \"theme\": \"a\", \"theme\": \"nord\" }")]
    [DataRow("/* {\"theme\": \"x\"} */ {}", "/* {\"theme\": \"x\"} */ {\n  \"theme\": \"nord\"\n}")]
    [DataRow("// see {docs}\n{\n}\n", "// see {docs}\n{\n  \"theme\": \"nord\"\n}\n")]
    public void A_new_setting_follows_the_layout_of_the_file(string before, string after) => AssertBecomes(before, after, ("theme", "nord"));

    [TestMethod]
    public void A_section_that_is_on_one_line_stays_on_one_line()
        => AssertBecomes("{ \"editor\": { \"tabSize\": 2 } }", "{ \"editor\": { \"tabSize\": 2, \"autoClosing\": { \"quotes\": true } } }", ("editor.autoClosing.quotes", true));

    [TestMethod]
    [DataRow("""{ "theme": "nord", "theme": "", "editor": { "languageOverrides": { "markdown": { "wordWrapColumn": 40 } } } }""", """{ "theme": "nord", "theme": "", "editor": { "languageOverrides": { "markdown": { "wordWrapColumn": 60 } } } }""")]
    [DataRow("""{ "editor": { }, "editor": { "languageOverrides": { "markdown": { }, "markdown": { "wordWrapColumn": 40 } } } }""", """{ "editor": { }, "editor": { "languageOverrides": { "markdown": { }, "markdown": { "wordWrapColumn": 60 } } } }""")]
    [DataRow("""{ "editor": { "tabSize": 2, "tabSize": 4 } }""", """{ "editor": { "tabSize": 2, "tabSize": 4, "languageOverrides": { "markdown": { "wordWrapColumn": 60 } } } }""")]
    public void The_settings_of_a_language_change_also_when_a_name_is_there_twice(string before, string after)
        => AssertBecomes(before, after, ("editor.languageOverrides.markdown.wordWrapColumn", 60));

    [TestMethod]
    public void The_first_change_creates_the_file_with_nothing_but_that_change()
    {
        using var app = new TestApp();
        app.Workbench.ChangeSettings(("editor.tabSize", 4), ("editor.gutterStyle", "compact"));
        Assert.IsFalse(File.Exists(app.PathOf(Settings)));

        app.Workbench.ChangeSettings(("editor.tabSize", 4), ("editor.gutterStyle", "extended"));

        Assert.AreEqual("{\n  \"editor\": {\n    \"gutterStyle\": \"extended\"\n  }\n}\n", app.Read(Settings).ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void A_value_goes_back_to_the_default_in_place()
        => AssertBecomes("{ \"editor\": { \"tabSize\": 2 } }", "{ \"editor\": { \"tabSize\": 4 } }", ("editor.tabSize", 4));

    [TestMethod]
    public void A_changed_setting_acts_at_once()
    {
        using var app = With("{}");
        app.Write("long.txt", new string('x', 300) + "END");
        app.Open("long.txt");
        Assert.DoesNotContain("END", app.Screen);

        app.Workbench.ChangeSettings(("editor.wordWrap", true));
        app.Tick();

        Assert.Contains("END", app.Screen);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" \t\r\n")]
    [DataRow("\uFEFF\n")]
    public void An_empty_file_is_one_without_settings(string empty)
    {
        using var app = With(empty);
        Assert.DoesNotContain("settings.json", app.Screen);
        Assert.IsTrue(app.Workbench.ChangeSettings(("theme", "nord")), app.Screen);
        Assert.AreEqual("nord", app.Workbench.Settings.Theme);
        Assert.AreEqual("nord", (string?)JsonNode.Parse(app.Read(Settings))!["theme"]);
    }

    [TestMethod]
    [DataRow("{ \"editor\": { ")]
    [DataRow("[]")]
    [DataRow("null")]
    [DataRow("""{ "terminal": { "shell": "\ud800" } }""")]
    [DataRow("""{ "\ud800": 1, "editor": { "tabSize": "2" } }""")]
    public void A_broken_file_is_not_written(string broken)
    {
        using var app = With(broken);
        Assert.IsFalse(app.Workbench.ChangeSettings(("theme", "nord")));
        app.Tick();

        Assert.AreEqual(broken, app.Read(Settings));
        Assert.Contains("settings.json に書けません", app.Screen);
    }

    [TestMethod]
    [DataRow("""{ "editor": { "tabBarStyle": "wide", "tabSize": 2 }, "theme": "nord" }""", "editor.tabBarStyle \"wide\"")]
    [DataRow("""{ "editor": { "gutterStyle": 0, "tabSize": 2 }, "theme": "nord" } // 0 is not a name""", "editor.gutterStyle 0")]
    [DataRow("""{ "editor": { "wordWrap": "はい", "tabSize": 2 }, "theme": "nord" }""", "editor.wordWrap \"はい\"")]
    [DataRow("""{ "editor": { "tabSize": 2, "autoClosing": null }, "theme": "nord" }""", "editor.autoClosing null")]
    [DataRow("""{ "editor": { "tabSize": 2, "encoding": "utf-9" }, "theme": "nord" }""", "editor.encoding \"utf-9\"")]
    [DataRow("""{ "editor": { "tabSize": 2 }, "theme": "nord", "terminal": 5 }""", "terminal 5")]
    [DataRow("""{ "editor": { "tabSize": 2 }, "theme": "nord", "appearance": { "overrides": { "close": null, "more": "M" } } }""", "appearance.overrides.close null")]
    [DataRow("""{ "editor": { "tabSize": 2 }, "theme": "nord", "terminal": { "args": "-l" } }""", "terminal.args \"-l\"")]
    [DataRow("""{ "editor": { "tabSize": 2 }, "theme": "nord", "markdown": { "previewCommand": [] } }""", "markdown.previewCommand []")]
    [DataRow("""{ "editor": { "tabSize": 2 }, "theme": "nord", "markdown": { "previewCommand": ["", "-"] } }""", "markdown.previewCommand [\"\",\"-\"]")]
    [DataRow("""{ "editor": { "tabSize": 2 }, "theme": "nord", "markdown": { "previewCommand": ["tmv", null] } }""", "markdown.previewCommand [\"tmv\",null]")]
    [DataRow("""{ "editor": { "tabSize": 2 }, "theme": "nord", "lsp": { "servers": { "good": { "command": ["x"], "languages": { ".x": "x" } }, "bad": { "command": "x" } } } }""", "lsp.servers.bad {\"command\":\"x\"}")]
    [DataRow("""{ "editor": { "tabSize": "2", "tabSize": 2 }, "theme": 3, "theme": "nord", "sidebar": { "width": 1.5 } }""", "editor.tabSize \"2\"、theme 3、sidebar.width 1.5")]
    public void A_value_that_cannot_be_used_leaves_the_others_alone_and_is_named(string settings, string named)
    {
        using var app = With(settings);
        Assert.Contains($"settings.json に使えない値があります: {named}", app.Screen);
        var used = app.Workbench.Settings;
        var standard = new AppSettings();
        Assert.AreEqual((2, "nord"), (used.Editor.TabSize, used.Theme));
        Assert.AreEqual(standard.Editor with { TabSize = 2 }, used.Editor);
        Assert.AreEqual((standard.Sidebar.Width, standard.Terminal.Scrollback), (used.Sidebar.Width, used.Terminal.Scrollback));
        Assert.HasCount(settings.Contains("good") ? 1 : 0, used.Lsp.Servers);

        Assert.IsTrue(app.Workbench.ChangeSettings(("editor.lineNumbers", false)), app.Screen);
        Assert.IsFalse(app.Workbench.Settings.Editor.LineNumbers);
        Assert.AreEqual(2, app.Workbench.Settings.Editor.TabSize);
        Assert.Contains(named.Split(' ')[^1], app.Read(Settings).Replace(" ", ""), "What the user wrote stays.");
        app.Tick();
        Assert.Contains(named, app.Screen);
    }

    [TestMethod]
    public void A_value_that_cannot_be_used_can_be_replaced()
        => AssertBecomes("{ \"editor\": { \"gutterStyle\": \"wide\" }, \"terminal\": 5 }", "{ \"editor\": { \"gutterStyle\": \"minimal\" }, \"terminal\": { \"scrollback\": 7 } }", ("editor.gutterStyle", "minimal"), ("terminal.scrollback", 7));

    [TestMethod]
    public void Settings_of_ttt_that_mean_the_default_say_nothing()
    {
        using var app = With("""{ "theme": "", "appearance": { "overrides": { "pinned": "x", "submenu": "›", "reload": "ab" } }, "plugins": {} }""");
        Assert.AreEqual(new AppSettings().Theme, app.Workbench.Settings.Theme);
        foreach (var name in (string[])["テーマ", "overrides", "settings.json"]) Assert.DoesNotContain(name, app.Screen.Split('\n')[^1]);
    }

    [TestMethod]
    [DataRow("editor.borderStyle", "\"wavy\"")]
    [DataRow("editor.borderStyle", "2")]
    [DataRow("editor.tabSize", "\"4\"")]
    [DataRow("editor.mouseScrollLines", "100")]
    [DataRow("editor.noSuchThing", "true")]
    public void A_value_that_the_setting_does_not_take_is_refused(string key, string value)
    {
        using var app = With("{}");
        Assert.IsFalse(app.Workbench.ChangeSettings((key, JsonNode.Parse(value))));
        Assert.AreEqual("{}", app.Read(Settings));
    }

    [TestMethod]
    public void A_file_without_write_permission_stays_as_it_is()
    {
        if (!OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess) Assert.Inconclusive("Root writes to every file.");
        using var app = With("{}");
        File.SetAttributes(app.PathOf(Settings), FileAttributes.ReadOnly);
        try
        {
            Assert.IsFalse(app.Workbench.ChangeSettings(("theme", "nord")));
            Assert.AreEqual("{}", app.Read(Settings));
            Assert.HasCount(1, Directory.GetFiles(app.PathOf(".settings")));
        }
        finally { File.SetAttributes(app.PathOf(Settings), FileAttributes.Normal); }
    }

    [TestMethod]
    public void A_linked_file_is_written_where_it_is()
    {
        using var app = new TestApp(100, 30, root =>
        {
            File.WriteAllText(Path.Combine(root, "dotfiles.json"), "{}");
            Directory.CreateDirectory(Path.Combine(root, ".settings"));
            try { File.CreateSymbolicLink(Path.Combine(root, Settings), Path.Combine(root, "dotfiles.json")); }
            catch (IOException) when (OperatingSystem.IsWindows()) { Assert.Inconclusive("Links need a privilege on Windows."); }
        });

        app.Workbench.ChangeSettings(("theme", "nord"));

        Assert.IsNotNull(new FileInfo(app.PathOf(Settings)).LinkTarget);
        Assert.Contains("nord", app.Read("dotfiles.json"));
    }

    [TestMethod]
    [DataRow("editor.cursorStyle", "\"\"")]
    [DataRow("editor.cursorStyle", "\"bar\"")]
    [DataRow("appearance.icons", "\"nerd-font\"")]
    [DataRow("appearance.colorDepth", "\"256\"")]
    [DataRow("editor.tabBarStyle", "\"auto-hide\"")]
    [DataRow("sidebar.tabStyle", "\"label-icon\"")]
    [DataRow("editor.autoSurround.extraPairs", "[[\"«\",\"»\"]]")]
    [DataRow("appearance.overrides", "{\"panel-explorer\":\"E\"}")]
    public void Takes_the_values_of_ttt(string key, string value)
    {
        using var app = With("{}");
        Assert.IsTrue(app.Workbench.ChangeSettings((key, JsonNode.Parse(value))), app.Screen);
    }
}
