using System.Text.Json.Nodes;
using Tue.App;
using Tue.Editing;
using Tue.Settings;
using Tue.SourceControl;
using Tue.Tests.SourceControl;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Tests.App;

[TestClass]
public class ThemeTests
{
    const string Settings = ".settings/settings.json";
    const string Markdown = "# 見出し\n\n本文と `code` と [link](https://example.com)\n\n```\nblock\n```\n";
    const string Code = "namespace A;\n\n// メモ\npublic class B(int x)\n{\n    string s = \"文字\" + x;\n}\n";

    /// <summary>Every row with its text and then its colors. The name of the test's folder is left out.</summary>
    static string Look(TestApp app)
    {
        var screen = app.Driver.Screen;
        return string.Join('\n', app.Screen.Replace(Path.GetFileName(app.Root), "").Split('\n').Take(screen.Height)
            // Who wrote a line appears in the status bar only after git has answered.
            .Select((text, y) => $"{(y < screen.Height - 1 ? text : "")}|{string.Join(' ', Enumerable.Range(0, screen.Width).Select(x => $"{Short(ColorsOf(app, x, y))} {screen[x, y].Style.TextStyle}"))}"));
    }

    static string Short((Color? Text, Color? Background) colors)
    {
        return $"{Name(colors.Text)}/{Name(colors.Background)}";
        static string Name(Color? color) => color is { IsRgbLike: true } c ? $"#{c.R:x2}{c.G:x2}{c.B:x2}{c.A:x2}" : $"{color?.Kind} {color?.Index}";
    }

    static (Color? Text, Color? Background) ColorsOf(TestApp app, string text) => app.Find(text) is var (x, y) ? ColorsOf(app, x, y) : default;

    static (Color? Text, Color? Background) ColorsOf(TestApp app, int x, int y)
    {
        var style = app.Driver.Screen[x, y].Style;
        return (style.TryGetForeground(out var color) ? color : null, style.TryGetBackground(out var background) ? background : null);
    }

    static TextStyle StyleAt(TestApp app, string text) => app.Find(text) is var (x, y) ? app.Driver.Screen[x, y].Style.TextStyle : default;

    static Color Hex(string color) => Palette.Parse(color);

    /// <summary>The colors of code come from the background, line by line.</summary>
    static void WaitForColors(TestApp app)
    {
        app.Tick();
        app.WaitFor(() => app.Workbench.ActiveTab switch
        {
            null => true,
            DiffTab diff => diff.Panes.Cast<EditorView>().All(side => IsColored(side.Document)),
            var tab => tab.Document is not { } document || IsColored(document),
        }, "the language");

        static bool IsColored(Document document) => document.Highlighter is { LanguageName: not "Plain Text", IsComplete: true };
    }

    static void WaitForGit(TestApp app, string file, Color color) => app.WaitFor(() => ColorsOf(app, file).Text == color, $"git to color {file}");

    static void Open(TestApp app, string what)
    {
        // Git does not know the settings.
        WaitForGit(app, ".settings", Palette.Success);
        switch (what)
        {
            case "code":
                app.Open("a.cs");
                app.WaitFor(() => app.Screen.Split('\n')[^1].Contains(", init"), "the last commit of the line");
                break;
            case "markdown":
                app.Open("a.md");
                app.Workbench.Commands["markdown.preview"].Run();
                app.WaitFor(() => app.Screen.Contains("link (https://example.com)"), "the preview");
                break;
            case "diff":
                app.Write("a.cs", Code.Replace("int x", "long y"));
                // Otherwise the explorer notices the change at some point within its next two seconds.
                app.Workbench.NotifyFilesChanged();
                WaitForGit(app, "a.cs", Palette.Warning);
                app.Unstaged("a.cs");
                break;
            case "palette": app.Workbench.Commands["command.palette"].Run(); break;
            case "menu": app.Workbench.Commands["menu.f"].Run(); break;
            case "dialog": app.Workbench.Choose("本当に?", ("はい", () => { })); break;
        }
        WaitForColors(app);
    }

    static void WaitForLook(TestApp app, string expected)
    {
        try { app.WaitFor(() => Look(app) == expected, "the look"); }
        // The message of the wait shows the text alone, and most often a color is what differs.
        catch (AssertFailedException) { foreach (var (row, now) in expected.Split('\n').Zip(Look(app).Split('\n'))) Assert.AreEqual(row, now); throw; }
    }

    [TestMethod]
    [DataRow("code")]
    [DataRow("markdown")]
    [DataRow("diff")]
    [DataRow("palette")]
    [DataRow("menu")]
    [DataRow("dialog")]
    public void What_is_open_changes_to_the_look_that_it_would_have_after_a_restart(string what)
    {
        string expected;
        using (var fresh = Repo.Create(("a.cs", Code), ("a.md", Markdown), (Settings, """{ "theme": "turbo-vision", "editor": { "borderStyle": "theme" } }""")))
        {
            Open(fresh, what);
            expected = Look(fresh);
        }
        using var app = Repo.Create(("a.cs", Code), ("a.md", Markdown), (Settings, "{ }"));
        Open(app, what);
        Assert.AreNotEqual(expected, Look(app));

        app.Workbench.ChangeSettings(("theme", "turbo-vision"), ("editor.borderStyle", "theme"));

        WaitForLook(app, expected);
    }

    [TestMethod]
    public void A_preview_changes_the_screen_but_not_the_settings()
    {
        using var app = new TestApp((Settings, "{ }"), ("a.cs", Code));
        app.Open("a.cs");
        WaitForColors(app);
        var before = Look(app);

        app.Workbench.PreviewTheme("nord");
        app.Tick();
        Assert.AreEqual((Hex("#616e88"), Hex("#2e3440")), ColorsOf(app, "// メモ"));
        Assert.AreEqual("{ }", app.Read(Settings));

        app.Workbench.PreviewTheme(null);
        WaitForLook(app, before);
    }

    [TestMethod]
    public void A_theme_of_the_user_is_found_by_its_file_name_and_needs_only_the_colors_that_differ()
    {
        using var app = new TestApp((".settings/themes/mine.json", """
            {
              // 自分の色
              "default": { "fg": "#abc", "bg": "#101010" },
              "syntax": { "comment": { "fg": "#010203" } },
            }
            """), (Settings, """{ "theme": "mine" }"""), ("a.cs", Code));
        app.Open("a.cs");
        WaitForColors(app);

        CollectionAssert.IsSubsetOf(new[] { "mine", "default-dark", "zenith" }, app.Workbench.ThemeNames.ToArray());
        Assert.AreEqual((Hex("#010203"), Hex("#101010")), ColorsOf(app, "// メモ"));
        Assert.AreEqual(Hex("#ce9178"), ColorsOf(app, "\"文字").Text, "The strings have the color that ttt gives them.");
        Assert.AreEqual(Hex("#aabbcc"), ColorsOf(app, ".settings").Text);
    }

    [TestMethod]
    public void A_theme_of_the_user_wins_over_the_built_in_one_with_its_name()
    {
        using var app = new TestApp((".settings/themes/nord.json", """{ "default": { "bg": "#111213" } }"""), (Settings, """{ "theme": "nord" }"""), ("a.txt", "\nあ"));
        app.Open("a.txt");
        Assert.AreEqual(Hex("#111213"), ColorsOf(app, "あ").Background);
        Assert.HasCount(1, app.Workbench.ThemeNames.Where(name => name == "nord"));

        app.Write(".settings/themes/nord.json", """{ "default": { "bg": "#a1a2a3" } }  """);
        app.Workbench.PreviewTheme(null);
        app.Tick();
        Assert.AreEqual(Hex("#a1a2a3"), ColorsOf(app, "あ").Background, "An edited theme is read again.");
    }

    [TestMethod]
    [DataRow("nowhere", "テーマ「nowhere」がありません")]
    [DataRow("../settings", "テーマ「../settings」がありません")]
    [DataRow("a\0b", "テーマ「a")]
    [DataRow("broken", "テーマ「broken」を読めません")]
    [DataRow("list", "テーマ「list」を読めません")]
    public void A_theme_that_cannot_be_read_leaves_the_look_and_says_why(string name, string message)
    {
        using var app = new TestApp((".settings/themes/broken.json", "{ "), (".settings/themes/list.json", "[]"), (Settings, """{ "theme": "nord" }"""), ("a.txt", "\nあ"));
        app.Open("a.txt");

        app.Workbench.ChangeSettings(("theme", name));
        app.Tick();

        Assert.AreEqual(Hex("#2e3440"), ColorsOf(app, "あ").Background);
        Assert.Contains(message, app.Screen);
    }

    [TestMethod]
    public void Starts_with_the_default_theme_when_that_of_the_settings_is_missing()
    {
        using var app = new TestApp((Settings, """{ "theme": "nowhere" }"""), ("a.txt", "\nあ"));
        Assert.Contains("テーマ「nowhere」がありません", app.Screen);
        app.Open("a.txt");
        Assert.AreEqual(Hex("#1f1f1f"), ColorsOf(app, "あ").Background);
    }

    [TestMethod]
    public void Tokens_without_a_rule_have_the_color_of_plain_text_in_a_theme_with_rules()
    {
        using var app = new TestApp((".settings/themes/mine.json", """
            {
              "default": { "fg": "#0000c0" },
              "syntax": { "comment": { "fg": "#c00000" }, "string": { "fg": "#c00000" }, "keyword": { "fg": "#c00000", "italic": true }, "punctuation": { "fg": "#c00000" } },
              "tokenColors": [
                { "scope": "keyword.other", "settings": { "fontStyle": "underline" } },
                { "scope": "string, punctuation.definition.comment", "settings": { "foreground": "#0000d0" } },
                { "scope": ["source.cs keyword.control", "source.other keyword"], "settings": { "foreground": "#fafafa", "fontStyle": "bold" } },
                { "scope": "storage", "settings": { "foreground": "#0000d1" } },
                { "scope": "storage.type", "settings": { "fontStyle": "italic" } }
              ]
            }
            """), (Settings, """{ "theme": "mine" }"""), ("a.cs", "using A;\n// メモ\nclass B { string s = \"文字\"; void C() { return; } }"));
        app.Open("a.cs");
        WaitForColors(app);

        Assert.AreEqual((Hex("#0000c0"), TextStyle.Underline), (ColorsOf(app, "using").Text, StyleAt(app, "using")), "The rule has no color, so only its line is added.");
        Assert.AreEqual(Hex("#0000d0"), ColorsOf(app, "// メモ").Text);
        Assert.AreEqual(Hex("#0000c0"), ColorsOf(app, "メモ").Text, "Only the slashes match a rule.");
        Assert.AreEqual(Hex("#0000d0"), ColorsOf(app, "文字").Text);
        Assert.AreEqual(Hex("#0000d0"), ColorsOf(app, "\"文字").Text, "The quote is in a string, so the rule for strings counts.");
        Assert.AreEqual(Hex("#0000c0"), ColorsOf(app, ";").Text);
        Assert.AreEqual((Hex("#fafafa"), TextStyle.Bold), (ColorsOf(app, "return").Text, StyleAt(app, "return")));
        Assert.AreEqual((Hex("#0000d1"), TextStyle.Italic), (ColorsOf(app, "class").Text, StyleAt(app, "class")), "The color comes from the rule for the shorter scope.");
    }

    [TestMethod]
    public void A_theme_without_rules_colors_tokens_with_its_syntax_colors()
    {
        using var app = new TestApp((".settings/themes/mine.json", """
            { "syntax": { "comment": { "fg": "#0000c0" }, "string": { "fg": "#0000c1", "italic": true }, "keyword": { "fg": "#0000c2" }, "control": { "bold": true } } }
            """), (Settings, """{ "theme": "mine" }"""), ("a.cs", "using A;\n// メモ\nstring s = \"文字\";\nreturn;"));
        app.Open("a.cs");
        WaitForColors(app);

        Assert.AreEqual((Hex("#0000c2"), TextStyle.None), (ColorsOf(app, "using").Text, StyleAt(app, "using")));
        Assert.AreEqual(Hex("#0000c0"), ColorsOf(app, "メモ").Text);
        Assert.AreEqual((Hex("#0000c1"), TextStyle.Italic), (ColorsOf(app, "文字").Text, StyleAt(app, "文字")));
        Assert.AreEqual((Hex("#fafafa"), TextStyle.Bold), (ColorsOf(app, "return").Text, StyleAt(app, "return")), "Its style has no color.");
    }

    [TestMethod]
    public void A_transparent_background_shows_that_of_the_terminal_except_in_what_lies_on_top()
    {
        using var app = new TestApp((Settings, """{ "editor": { "transparentBackground": true } }"""), ("a.txt", "一行目\n二行目"));
        app.Open("a.txt");
        app.Press("down");
        Assert.IsNull(ColorsOf(app, "一行目").Background);
        Assert.IsNull(ColorsOf(app, "ファイル(F)").Background);
        Assert.IsNotNull(ColorsOf(app, "二行目").Background, "The line of the caret is still marked.");

        app.Press("shift+down", "up");
        Assert.IsNull(ColorsOf(app, "二行目").Background, "Nothing stays of a color that was there before.");

        app.Workbench.Commands["command.palette"].Run();
        app.Tick();
        Assert.AreEqual(Hex("#1f1f1f"), ColorsOf(app, "> ").Background);

        app.Workbench.ChangeSettings(("editor.transparentBackground", false));
        app.Press("escape");
        Assert.AreEqual(Hex("#1f1f1f"), ColorsOf(app, "二行目").Background);
    }

    [TestMethod]
    public void The_match_that_find_is_on_has_its_own_colors_also_while_it_is_selected()
    {
        using var app = new TestApp((Settings, """{ "theme": "default-light" }"""), ("a.txt", "文字\nこの文字\n"));
        app.Open("a.txt");
        app.Workbench.Commands["search.find"].Run();
        app.Type("文字");
        app.WaitFor(() => app.Screen.Contains("1/2"), "the matches");
        var (x, y) = app.Find("この文字");
        Assert.AreEqual((Hex("#ffffff"), Hex("#ff9500")), ColorsOf(app, x, y - 1));
        Assert.AreEqual((Hex("#333333"), Hex("#ffdd00")), ColorsOf(app, x + 4, y));
    }

    [TestMethod]
    [DataRow("rounded", "╭╯│─")]
    [DataRow("sharp", "┌┘│─")]
    [DataRow("double", "╔╝║═")]
    [DataRow("bold", "┏┛┃━")]
    [DataRow("ascii", "++|-")]
    [DataRow("default", "┌┘│─")]
    [DataRow("theme", "┌┘│─")]
    public void Dialogs_are_framed_in_the_chosen_style(string style, string glyphs)
    {
        using var app = new TestApp((Settings, "{ }"));
        app.Workbench.Choose("本当に?");
        app.Workbench.ChangeSettings(("editor.borderStyle", style));
        app.Tick();

        var (screen, (x, y)) = (app.Driver.Screen, app.Find("本当に?"));
        x -= 2;
        var bottom = y;
        while (Glyph(x, bottom) == glyphs[2]) bottom++;
        var right = x + 1;
        while (Glyph(right, bottom) == glyphs[3]) right++;
        Assert.AreEqual(glyphs[1], Glyph(right, bottom), app.Screen);
        Assert.AreEqual(y + 3, bottom);

        char Glyph(int column, int row) => screen[column, row].Text is [var c, ..] ? c : ' ';
    }

    [TestMethod]
    [DataRow("あ")]
    [DataRow("😀")]
    [DataRow("\\u001b")]
    [DataRow("═║")]
    [DataRow("\\u0301")]
    public void A_border_of_a_theme_that_is_not_one_cell_is_replaced(string glyph)
    {
        using var app = new TestApp((".settings/themes/mine.json", $$"""{ "borders": { "horizontal": "{{glyph}}", "vertical": "{{glyph}}", "topLeft": "{{glyph}}", "topRight": "#" } }"""),
            (Settings, """{ "theme": "mine", "editor": { "borderStyle": "theme" } }"""), ("a.txt", ""));
        app.Open("a.txt");
        var rows = app.Screen.Split('\n');
        Assert.StartsWith("┌─────", rows[1]);
        Assert.Contains("─#", rows[1]);
        Assert.StartsWith("│ ファイル", rows[2]);
    }

    [TestMethod]
    public void Nothing_is_framed_when_borders_are_off()
    {
        using var app = new TestApp((Settings, """{ "editor": { "borderStyle": "none" } }"""), ("a.txt", ""));
        app.Open("a.txt");
        app.Workbench.Choose("本当に?");
        app.Tick();
        Assert.Contains("本当に?", app.Screen);
        Assert.DoesNotContain(c => "│─┌┐└┘╭╮╰╯║═".Contains(c), app.Screen);
    }

    [TestMethod]
    public void Colors_that_a_theme_leaves_out_follow_from_the_others()
    {
        using var app = new TestApp(
            (".settings/themes/a.json", """{ "default": { "bg": "#101010" }, "terminal": { "green": "#10d810", "blue": "#1010d8" }, "editor": { "selection": { "bg": "#123456" } }, "borderActive": { "fg": "#6464c8" } }"""),
            (".settings/themes/b.json", """{ "diff": { "current": { "fg": "#ffffff" }, "incoming": { "bg": "#123456" } } }"""));
        // The expected values stand in the tests of ttt.
        var a = ThemeFile.Load(app.PathOf(".settings/themes"), "a").Theme!;
        Assert.AreEqual(("#10d810", "#102e10", "#104c10"), (a["diff.current.fg"], a["diff.current.bg"], a["diff.currentMarker.bg"]));
        Assert.AreEqual(("#1010d8", "#10102e", "#10104c"), (a["diff.incoming.fg"], a["diff.incoming.bg"], a["diff.incomingMarker.bg"]));
        Assert.AreEqual(("#123456", "#6464c8"), (a["terminal.selection"], a["borderHover.fg"]));
        var b = ThemeFile.Load(app.PathOf(".settings/themes"), "b").Theme!;
        Assert.AreEqual(("#ffffff", "#414141", "#626262"), (b["diff.currentMarker.fg"], b["diff.current.bg"], b["diff.currentMarker.bg"]));
        Assert.AreEqual(("#123456", b["terminal.blue"]), (b["diff.incoming.bg"], b["diff.incoming.fg"]));
    }

    const string Damage = "(damage)";

    /// <summary>The theme once for every value in it, with a mark in the place of that value.</summary>
    static IEnumerable<JsonNode> Damaged(JsonNode theme)
    {
        yield return JsonValue.Create(Damage);
        if (theme is JsonObject members)
            foreach (var name in members.Select(member => member.Key).ToArray())
                foreach (var part in Damaged(members[name]!))
                {
                    var copy = (JsonObject)theme.DeepClone();
                    copy[name] = part;
                    yield return copy;
                }
        if (theme is JsonArray items)
            for (var i = 0; i < items.Count; i++)
                foreach (var part in Damaged(items[i]!))
                {
                    var copy = (JsonArray)theme.DeepClone();
                    copy[i] = part;
                    yield return copy;
                }
    }

    const string WholeTheme = """
        {
          "default": { "fg": "#0000c0", "bg": "#101010" },
          "editor": { "selection": { "bg": "#123456", "bold": true }, "bracketColors": ["yellow", "#88c0d0"], "diagnostics": { "error": { "fg": "#ff0000" } } },
          "terminal": { "blue": "#1010d8" }, "scrollbar": { "bg": "#222222" }, "menu": { "active": { "italic": true } },
          "borders": { "horizontal": "=", "topLeft": "┏" },
          "syntax": { "comment": { "fg": "#c00000", "italic": true } },
          "tokenColors": [
            { "scope": "storage", "settings": { "foreground": "#0000d1", "fontStyle": "bold" } },
            { "name": "x", "scope": ["source.cs keyword.control", "comment"], "settings": { "foreground": "#fafafa" } }
          ]
        }
        """;

    [TestMethod]
    [DataRow("null")]
    [DataRow("true")]
    [DataRow("false")]
    [DataRow("7")]
    [DataRow("\"\"")]
    [DataRow("\" \"")]
    [DataRow("\"#\"")]
    [DataRow("\"#fff\"")]
    [DataRow("\"日本\"")]
    [DataRow("\"\\n\"")]
    [DataRow("\"日\"")]
    [DataRow("\"\\ud800\"")]
    [DataRow("\"> , *\"")]
    [DataRow("[]")]
    [DataRow("[null]")]
    [DataRow("[[\"comment\"], 1, {}]")]
    [DataRow("{}")]
    [DataRow("{ \"fg\": { \"fg\": null }, \"\": [] }")]
    public void No_theme_breaks_the_editor(string value)
    {
        using var app = new TestApp((Settings, """{ "editor": { "borderStyle": "theme" } }"""), ("a.cs", Code));
        app.Open("a.cs");
        WaitForColors(app);
        var number = 0;
        foreach (var theme in Damaged(JsonNode.Parse(WholeTheme)!))
        {
            var text = theme.ToJsonString().Replace($"\"{Damage}\"", value);
            app.Write($".settings/themes/t{++number}.json", text);
            try
            {
                app.Workbench.PreviewTheme($"t{number}");
                app.Tick();
                app.Type("x");
            }
            catch (Exception e) { Assert.Fail($"{e}\n{text}"); }
            Assert.Contains("namespace A;", app.Screen, text);
        }
        Assert.IsGreaterThan(40, number);
    }

    [TestMethod]
    [DataRow("null")]
    [DataRow("[null, 3]")]
    public void A_rule_without_a_usable_scope_is_left_out_and_the_others_count(string scope)
    {
        var theme = $$"""{ "tokenColors": [{ "scope": {{scope}}, "settings": { "foreground": "#00c000" } }, { "scope": [{{scope}}, "comment"], "settings": { "foreground": "#0000d0" } }, null, { "scope": "storage" }] }""";
        using var app = new TestApp((".settings/themes/mine.json", theme), (Settings, """{ "theme": "mine" }"""), ("a.cs", Code));
        app.Open("a.cs");
        WaitForColors(app);
        Assert.AreEqual(Hex("#0000d0"), ColorsOf(app, "メモ").Text);
        Assert.DoesNotContain("テーマ", app.Screen.Split('\n')[^1]);
    }

    [TestMethod]
    public void What_a_search_finds_has_the_colors_of_the_theme_for_it()
    {
        using var app = new TestApp((Settings, """{ "theme": "dracula" }"""), ("a.txt", "x foo y"));
        app.Press("ctrl+k f");
        app.Type("foo");
        app.WaitFor(() => app.Screen.Contains("1 件"), "the match");
        var (x, y) = app.Find("1: x foo y");
        var match = (Hex(Palette.Source["editor.searchMatch.fg"]), Hex(Palette.Source["editor.searchMatch.bg"]));
        Assert.AreNotEqual<(Color?, Color?)>((Palette.Text, match.Item2), match);
        Assert.AreEqual<(Color?, Color?)>(match, ColorsOf(app, x + 5, y));
        Assert.AreEqual<Color?>(Palette.Text, ColorsOf(app, x + 9, y).Text);
        app.Press("down", "tab");
        Assert.AreEqual<(Color?, Color?)>(match, ColorsOf(app, x + 5, y));
    }

    [TestMethod]
    public void Every_built_in_theme_can_be_shown()
    {
        using var app = new TestApp(("a.cs", Code));
        app.Open("a.cs");
        Assert.IsGreaterThanOrEqualTo(23, app.Workbench.ThemeNames.Count);
        foreach (var name in app.Workbench.ThemeNames)
        {
            app.Workbench.PreviewTheme(name);
            WaitForColors(app);
            Assert.DoesNotContain("テーマ「", app.Screen);
            Assert.HasCount(3, new[] { "// メモ", "\"文字", "namespace" }.Select(text => ColorsOf(app, text).Text).Distinct(), name);
        }
    }
}
