using Tue.App;
using Tue.Settings;
using Tue.Tests.Lsp;
using Tue.Text;

namespace Tue.Tests.Markdown;

[TestClass]
public class MarkdownEditingTests
{
    const string EnabledSettings = """{ "lsp": { "enabled": false }, "markdown": { "editing": true } }""";

    static TestApp Opened(KeyEncoding encoding, string path, string text, string settings = EnabledSettings)
    {
        var app = new TestApp(encoding, (".settings/settings.json", settings), (path, text));
        app.Open(path);
        return app;
    }

    static string Edit(int line, int start, int end, string text, int? endLine = null)
        => $$"""{ "range": { "start": { "line": {{line}}, "character": {{start}} }, "end": { "line": {{endLine ?? line}}, "character": {{end}} } }, "newText": "{{text}}" }""";

    [TestMethod]
    [DataRow(KeyEncoding.Vt)]
    [DataRow(KeyEncoding.Kitty)]
    public void Ctrl_B_toggles_bold_in_Markdown_and_sidebar_elsewhere(object encoding)
    {
        var keys = (KeyEncoding)encoding;
        using var app = new TestApp(keys, (".settings/settings.json", EnabledSettings), ("a.md", "hello world"), ("b.txt", "hello world"));
        var sidebarBefore = app.Workbench.Sidebar.IsVisible;

        app.Open("a.md");
        app.Press("ctrl+b");
        Assert.AreEqual("**hello** world", app.Text);
        Assert.AreEqual(sidebarBefore, app.Workbench.Sidebar.IsVisible);

        app.Press("ctrl+b");
        Assert.AreEqual("hello world", app.Text);
        Assert.AreEqual(sidebarBefore, app.Workbench.Sidebar.IsVisible);

        app.Workbench.Commands["sidebar.explorer"].Run();
        app.Tick();
        app.Press("ctrl+b");
        Assert.IsFalse(app.Workbench.Sidebar.IsVisible);
        Assert.AreEqual("hello world", app.Text);

        app.Open("b.txt");
        app.Press("ctrl+b");
        Assert.IsTrue(app.Workbench.Sidebar.IsVisible);
        Assert.AreEqual("hello world", app.Text);
    }

    [TestMethod]
    public void Inline_heading_and_task_shortcuts_work_in_Vt_and_Kitty()
    {
        using (var kitty = Opened(KeyEncoding.Kitty, "a.md", "word"))
        {
            kitty.Press("ctrl+i");
            Assert.AreEqual("*word*", kitty.Text);
            kitty.Press("ctrl+i");
            Assert.AreEqual("word", kitty.Text);

            kitty.Press("alt+s");
            Assert.AreEqual("~~word~~", kitty.Text);
            kitty.Press("alt+s");
            Assert.AreEqual("word", kitty.Text);

            kitty.Press("ctrl+shift+]");
            Assert.AreEqual("# word", kitty.Text);
            kitty.Press("ctrl+shift+]");
            Assert.AreEqual("## word", kitty.Text);
            kitty.Press("ctrl+shift+[");
            Assert.AreEqual("# word", kitty.Text);
            kitty.Press("ctrl+shift+[");
            Assert.AreEqual("word", kitty.Text);

            kitty.Press("alt+c");
            Assert.AreEqual("- [ ] word", kitty.Text);
            kitty.Press("alt+c");
            Assert.AreEqual("- [x] word", kitty.Text);
        }

        using (var vt = Opened(KeyEncoding.Vt, "a.markdown", "word"))
        {
            vt.Press("alt+i");
            Assert.AreEqual("*word*", vt.Text);
            vt.Press("alt+i");
            Assert.AreEqual("word", vt.Text);

            vt.Press("alt+s");
            Assert.AreEqual("~~word~~", vt.Text);
            vt.Press("alt+s");
            Assert.AreEqual("word", vt.Text);

            vt.Press("ctrl+k shift+]");
            Assert.AreEqual("# word", vt.Text);
            vt.Press("ctrl+k shift+[");
            Assert.AreEqual("word", vt.Text);

            vt.Press("alt+c");
            Assert.AreEqual("- [ ] word", vt.Text);
            vt.Press("alt+c");
            Assert.AreEqual("- [x] word", vt.Text);
        }
    }

    [TestMethod]
    public void Commands_and_edit_menu_cover_code_span_lists_renumber_and_table_and_guard_non_markdown()
    {
        using var app = Opened(KeyEncoding.Vt, "a.md", "code\n\nitem\n\n3. one\n8. two\n\n| a | b |\n|---|---|\n| 1 | 222 |");

        app.Press("f1");
        app.Type("markdown.toggleCodeSpan");
        app.Press("enter");
        Assert.StartsWith("`code`", app.Text);

        app.Editor.GoTo(new(2, 0));
        app.Workbench.Commands["markdown.toggleList"].Run();
        Assert.AreEqual("- item", app.Editor.Document.Buffer[2]);
        app.Workbench.Commands["markdown.toggleList"].Run();
        Assert.AreEqual("* item", app.Editor.Document.Buffer[2]);

        app.Editor.GoTo(new(4, 0));
        app.Workbench.Commands["markdown.renumberLists"].Run();
        Assert.AreEqual("1. one", app.Editor.Document.Buffer[4]);
        Assert.AreEqual("2. two", app.Editor.Document.Buffer[5]);

        app.Editor.GoTo(new(0, 0));
        app.Workbench.Commands["markdown.formatTable"].Run();
        app.Tick();
        Assert.Contains("カーソルの位置にテーブルがありません", app.Screen);

        app.Editor.GoTo(new(7, 0));
        app.Workbench.Commands["markdown.formatTable"].Run();
        app.Tick();
        Assert.Contains("テーブルを整形しました", app.Screen);
        Assert.AreEqual("| a   | b   |", app.Editor.Document.Buffer[7]);
        Assert.AreEqual("| --- | --- |", app.Editor.Document.Buffer[8]);
        Assert.AreEqual("| 1   | 222 |", app.Editor.Document.Buffer[9]);

        app.Workbench.Commands["markdown.formatTable"].Run();
        app.Tick();
        Assert.Contains("テーブルはすでに整形されています", app.Screen);

        app.Editor.GoTo(new(2, 2));
        app.ClickOn("編集(E)");
        app.ClickOn("Markdown");
        app.ClickOn("太字の切り替え");
        Assert.AreEqual("* **item**", app.Editor.Document.Buffer[2]);

        var sidebarBefore = app.Workbench.Sidebar.IsVisible;
        app.Press("ctrl+n");
        app.Type("hello");
        app.Press("ctrl+b");
        Assert.AreEqual(!sidebarBefore, app.Workbench.Sidebar.IsVisible);
        Assert.AreEqual("hello", app.Text);
        app.Workbench.Commands["markdown.toggleBold"].Run();
        Assert.AreEqual("**hello**", app.Text);

        app.Write("plain.txt", "hello");
        app.Open("plain.txt");
        app.Workbench.Commands["markdown.toggleBold"].Run();
        app.Tick();
        Assert.AreEqual("hello", app.Text);
        Assert.Contains("Markdown のファイルを開いているときに使えます", app.Screen);
    }

    [TestMethod]
    public void List_typing_enter_shift_enter_tab_shift_tab_and_backspace_work_in_Markdown()
    {
        using var app = Opened(KeyEncoding.Kitty, "a.md", "- first");
        app.Press("end", "enter");
        app.Type("second");
        Assert.AreEqual("- first\n- second", app.Text);

        app.Press("tab");
        Assert.AreEqual("- first\n  - second", app.Text);
        app.Press("shift+tab");
        Assert.AreEqual("- first\n- second", app.Text);

        app.Press("shift+enter");
        app.Type("cont");
        Assert.AreEqual("- first\n- second\n  cont", app.Text);

        app.Press("up", "end", "enter", "tab", "enter");
        Assert.AreEqual("- first\n- second\n- \n  cont", app.Text);
        app.Press("enter");
        Assert.AreEqual("- first\n- second\n\n  cont", app.Text);

        app.Press("ctrl+a", "backspace");
        app.Type("- [x] done");
        app.Press("enter");
        Assert.AreEqual("- [x] done\n- [ ] ", app.Text);
        app.Press("backspace");
        Assert.AreEqual("- [x] done\n- ", app.Text);
        app.Press("backspace");
        Assert.AreEqual("- [x] done\n", app.Text);

        app.Press("ctrl+a", "backspace");
        app.Type("1. a");
        app.Press("enter");
        app.Type("b");
        app.Press("enter");
        app.Type("c");
        Assert.AreEqual("1. a\n2. b\n3. c", app.Text);
        app.Press("up", "tab");
        Assert.AreEqual("1. a\n   1. b\n2. c", app.Text);
        app.Press("shift+tab");
        Assert.AreEqual("1. a\n2. b\n3. c", app.Text);
    }

    [TestMethod]
    public void Fenced_code_blocks_and_non_Markdown_files_keep_normal_editing_keys()
    {
        using (var md = Opened(KeyEncoding.Kitty, "a.md", "```\n- item\n```"))
        {
            md.Editor.GoTo(new(1, 6));
            md.Press("enter");
            Assert.AreEqual("```\n- item\n\n```", md.Text);

            md.Editor.GoTo(new(1, 2));
            md.Press("backspace");
            Assert.AreEqual("```\n-item\n\n```", md.Text);

            md.Editor.GoTo(new(1, 0));
            md.Press("tab");
            Assert.AreEqual("```\n    -item\n\n```", md.Text);
        }

        using (var txt = Opened(KeyEncoding.Kitty, "a.txt", "- item"))
        {
            txt.Press("end", "enter");
            Assert.AreEqual("- item\n", txt.Text);
            txt.Press("up", "home", "right", "right", "backspace");
            Assert.AreEqual("-item\n", txt.Text);
            txt.Press("home", "tab");
            Assert.AreEqual("    -item\n", txt.Text);
        }
    }

    [TestMethod]
    public void Pasting_URL_over_selection_creates_Markdown_link_only_in_Markdown()
    {
        using var app = new TestApp((".settings/settings.json", EnabledSettings), ("a.md", "example"), ("b.txt", "example"));
        app.Workbench.Copy("https://example.com");

        app.Open("a.md");
        app.Press("ctrl+a", "ctrl+v");
        Assert.AreEqual("[example](https://example.com)", app.Text);
        app.Press("ctrl+z");
        Assert.AreEqual("example", app.Text);

        app.Press("ctrl+a");
        app.Type("\e[200~https://example.org\e[201~");
        Assert.AreEqual("[example](https://example.org)", app.Text);

        app.Open("b.txt");
        app.Press("ctrl+a", "ctrl+v");
        Assert.AreEqual("https://example.com", app.Text);
    }

    [TestMethod]
    public void BuiltIn_table_formatter_runs_on_formatDocument_and_formatSelection_and_appears_in_context_menu()
    {
        var initial = """
            | 名前 | 数 | 印 |
            |---|--:|:---:|
            | ﾊﾞﾅﾅ | 1 | 👍 |
            | りんご | 12 | a |

            | x | y |
            |---|---|
            | 1 | 222 |
            """.ReplaceLineEndings("\n");
        var firstFormatted = """
            | 名前   |  数 | 印  |
            | ------ | --: | :-: |
            | ﾊﾞﾅﾅ   |   1 | 👍  |
            | りんご |  12 |  a  |
            """.ReplaceLineEndings("\n");
        var secondFormatted = """
            | x   | y   |
            | --- | --- |
            | 1   | 222 |
            """.ReplaceLineEndings("\n");

        using var app = Opened(KeyEncoding.Vt, "a.md", initial);

        app.Press("shift+f10");
        app.Find("│ ドキュメントの整形");
        app.Find("│ 選択範囲の整形");
        app.Press("escape");

        app.Editor.GoTo(new(0, 2));
        app.Press("ctrl+k ctrl+f");
        Assert.Contains("整形しました", app.Screen);
        Assert.AreEqual(firstFormatted + "\n\n| x | y |\n|---|---|\n| 1 | 222 |", app.Text);

        app.Press("ctrl+z");
        Assert.AreEqual(initial, app.Text);

        app.Press("shift+alt+f");
        Assert.Contains("整形しました", app.Screen);
        Assert.AreEqual(firstFormatted + "\n\n" + secondFormatted, app.Text);

        app.Press("shift+alt+f");
        Assert.Contains("整形する場所はありませんでした", app.Screen);

        app.Press("ctrl+z");
        Assert.AreEqual(initial, app.Text);
    }

    [TestMethod]
    public void Lsp_formatter_takes_precedence_and_builtIn_formatter_is_fallback_when_Lsp_lacks_formatting()
    {
        const string table = "| a | b |\n|---|---|\n| 1 | 222 |";

        using (var lsp = new LspApp(
            $"\"textDocument/formatting\": [{Edit(0, 0, 9, "LSP_FORMATTED")}]",
            capabilities: LspApp.AllFeatures,
            languages: """{ ".md": "markdown" }""",
            files: ("a.md", table)))
        {
            Assert.IsTrue(lsp.App.Workbench.ChangeSettings(("markdown.editing", true)));
            lsp.Open("a.md");
            lsp.App.Press("shift+alt+f");
            lsp.App.WaitFor(() => lsp.App.Screen.Contains("整形しました"), "LSP format");
            Assert.AreEqual("LSP_FORMATTED\n|---|---|\n| 1 | 222 |", lsp.App.Text);
            Assert.AreEqual(1, lsp.Got("textDocument/formatting").Count());
        }

        using (var lsp = new LspApp(
            capabilities: """ "hoverProvider": true """,
            languages: """{ ".md": "markdown" }""",
            files: ("a.md", table)))
        {
            Assert.IsTrue(lsp.App.Workbench.ChangeSettings(("markdown.editing", true)));
            lsp.Open("a.md");
            lsp.App.Press("shift+alt+f");
            lsp.App.WaitFor(() => lsp.App.Screen.Contains("整形しました"), "built-in format");
            Assert.AreEqual("| a   | b   |\n| --- | --- |\n| 1   | 222 |", lsp.App.Text);
            Assert.AreEqual(0, lsp.Got("textDocument/formatting").Count());
        }
    }

    [TestMethod]
    public void Markdown_editing_is_disabled_by_default_and_preserves_existing_keys_and_preview()
    {
        Assert.IsFalse(new AppSettings().Markdown.Editing);

        var initial = """
            hello world
            parent
                child
            - first
            example

            | a | b |
            |---|---|
            | 1 | 222 |
            """.ReplaceLineEndings("\n");

        using (var kitty = Opened(KeyEncoding.Kitty, "a.md", initial, """{ "lsp": { "enabled": false } }"""))
        {
            Assert.IsFalse(kitty.Workbench.Settings.Markdown.Editing);

            var sidebarBefore = kitty.Workbench.Sidebar.IsVisible;
            kitty.Press("ctrl+b");
            Assert.AreEqual(!sidebarBefore, kitty.Workbench.Sidebar.IsVisible);
            Assert.AreEqual("hello world", kitty.Editor.Document.Buffer[0]);

            kitty.Press("ctrl+i");
            Assert.AreEqual("hello world", kitty.Editor.Document.Buffer[0]);

            kitty.Press("alt+s");
            Assert.Contains("すべて選択", kitty.Screen);
            kitty.Press("escape");
            Assert.AreEqual("hello world", kitty.Editor.Document.Buffer[0]);

            kitty.Press("alt+c");
            Assert.AreEqual("hello world", kitty.Editor.Document.Buffer[0]);

            kitty.Editor.GoTo(new(1, 0));
            kitty.Press("ctrl+shift+[");
            Assert.IsTrue(kitty.Editor.Folds.IsCollapsed(1));
            Assert.AreEqual("parent", kitty.Editor.Document.Buffer[1]);
            kitty.Press("ctrl+shift+]");
            Assert.IsFalse(kitty.Editor.Folds.IsCollapsed(1));
            Assert.AreEqual("parent", kitty.Editor.Document.Buffer[1]);

            kitty.Editor.GoTo(new(3, 7));
            kitty.Press("enter");
            Assert.AreEqual("", kitty.Editor.Document.Buffer[4]);
            kitty.Press("ctrl+z");

            kitty.Editor.GoTo(new(3, 2));
            kitty.Press("backspace");
            Assert.AreEqual("-first", kitty.Editor.Document.Buffer[3]);
            kitty.Press("ctrl+z");

            kitty.Editor.GoTo(new(3, 0));
            kitty.Press("tab");
            Assert.AreEqual("    - first", kitty.Editor.Document.Buffer[3]);
            kitty.Press("ctrl+z");

            kitty.Workbench.Copy("https://example.com");
            kitty.Editor.GoTo(new(4, 0), new(4, 7));
            kitty.Press("ctrl+v");
            Assert.AreEqual("https://example.com", kitty.Editor.Document.Buffer[4]);
            kitty.Press("ctrl+z");

            kitty.Editor.GoTo(new(6, 2));
            kitty.Press("shift+f10");
            Assert.DoesNotContain("ドキュメントの整形", kitty.Screen);
            Assert.DoesNotContain("選択範囲の整形", kitty.Screen);
            kitty.Press("escape");

            kitty.Press("shift+alt+f");
            Assert.AreEqual(initial, kitty.Text);
            kitty.Press("ctrl+k ctrl+f");
            Assert.AreEqual(initial, kitty.Text);

            kitty.Editor.GoTo(new(0, 0));
            kitty.Workbench.Commands["markdown.toggleBold"].Run();
            kitty.Tick();
            Assert.AreEqual(initial, kitty.Text);
            Assert.Contains("設定 markdown.editing をオンにすると使えます", kitty.Screen);

            kitty.Editor.GoTo(new(6, 0));
            kitty.Workbench.Commands["markdown.formatTable"].Run();
            kitty.Tick();
            Assert.AreEqual(initial, kitty.Text);
            Assert.Contains("設定 markdown.editing をオンにすると使えます", kitty.Screen);

            kitty.Press("ctrl+k shift+v");
            kitty.WaitFor(() => kitty.Screen.Contains("a.md (プレビュー)"), "preview still works when markdown.editing is false");
        }

        using (var vt = Opened(KeyEncoding.Vt, "a.md", "hello", """{ "lsp": { "enabled": false } }"""))
        {
            vt.Press("alt+i");
            Assert.AreEqual("hello", vt.Text);
        }
    }

    [TestMethod]
    public void Toggling_markdown_editing_at_runtime_via_menu_command_and_settings_tab_takes_effect_immediately()
    {
        const string initial = "hello\n- first\n\n| a | b |\n|---|---|\n| 1 | 222 |";
        using var app = Opened(KeyEncoding.Vt, "a.md", initial, """{ "lsp": { "enabled": false } }""");

        app.ClickOn("オプション(O)");
        app.ClickOn("Markdown");
        Assert.Contains("  Markdown の編集支援", app.Screen);
        app.ClickOn("Markdown の編集支援");
        Assert.IsTrue(app.Workbench.Settings.Markdown.Editing);
        Assert.Contains("\"editing\": true", app.Read(".settings/settings.json"));

        app.Editor.GoTo(new(0, 0));
        app.Press("ctrl+b");
        Assert.AreEqual("**hello**", app.Editor.Document.Buffer[0]);

        app.Editor.GoTo(new(1, 7));
        app.Press("enter");
        Assert.AreEqual("- ", app.Editor.Document.Buffer[2]);

        app.Press("shift+alt+f");
        Assert.Contains("整形しました", app.Screen);
        Assert.AreEqual("| a   | b   |", app.Editor.Document.Buffer[4]);

        var sidebarBefore = app.Workbench.Sidebar.IsVisible;
        app.Workbench.Commands["options.toggleMarkdownEditing"].Run();
        app.Tick();
        Assert.IsFalse(app.Workbench.Settings.Markdown.Editing);

        app.Editor.GoTo(new(0, 2));
        app.Press("ctrl+b");
        Assert.AreEqual(!sidebarBefore, app.Workbench.Sidebar.IsVisible);
        Assert.AreEqual("**hello**", app.Editor.Document.Buffer[0]);

        app.Press("ctrl+k ,");
        app.ClickOn("Markdown");
        app.ClickOn("Markdown の編集支援");
        app.ClickOn(" 適用 ");
        Assert.IsTrue(app.Workbench.Settings.Markdown.Editing);
        Assert.Contains("\"editing\": true", app.Read(".settings/settings.json"));

        app.Press("ctrl+w");
        app.Editor.GoTo(new(0, 2));
        app.Press("ctrl+b");
        Assert.AreEqual("hello", app.Editor.Document.Buffer[0]);
    }
}
