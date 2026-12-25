using Tue.App;
using Tue.Editing;
using Tue.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Tests.Markdown;

[TestClass]
public class PreviewTests
{
    static readonly string Long = string.Join("\n\n", Enumerable.Range(1, 200).Select(i => $"## 見出し{i}\n\n段落{i}の本文"));

    static TestApp Opened(string text, int columns = 100, int rows = 30)
    {
        var app = new TestApp(columns, rows, ("a.md", text));
        app.Open("a.md");
        return app;
    }

    static void Preview(TestApp app, string shown)
    {
        app.Press("ctrl+k shift+v");
        app.WaitFor(() => app.Text.Contains(shown), "the preview");
    }

    static EditorView PreviewRight(TestApp app, string shown)
    {
        app.Workbench.Commands["markdown.previewRight"].Run();
        var preview = app.Workbench.Editors.Groups[^1].Current!.Editor!;
        app.WaitFor(() => TextOf(preview).Contains(shown), "the preview");
        return preview;
    }

    static string TextOf(EditorView view) => string.Join('\n', view.Document.Buffer.Lines);
    static string[] Titles(TestApp app) => [.. app.Workbench.Editors.Tabs.Select(tab => tab.Title)];

    [TestMethod]
    public void The_shortcut_goes_to_the_preview_and_back()
    {
        using var app = Opened("");
        app.Type("# 題");
        Preview(app, "題");
        Assert.AreEqual("# 題", app.Text);
        app.Press("ctrl+k shift+v");
        Assert.AreEqual("# 題", app.Text);
        app.Type("名");
        Preview(app, "題名");
        CollectionAssert.AreEqual(new[] { "a.md", "a.md (プレビュー)" }, Titles(app));
    }

    [TestMethod]
    [DataRow("cs")]
    [DataRow("csharp")]
    [DataRow("C#")]
    public void Code_has_the_colors_of_its_language(string language)
    {
        using var app = Opened($"- a\n  ```{language}\n  int x;\n  ```\n\n```\nint y;\n```\n\n[b]");
        Preview(app, "[b]");
        static Color? In(Style style) => style.TryGetForeground(out var color) ? color : null;
        Color? ColorOf(string text) => app.Find(text) is var (x, y) ? In(app.Driver.Screen[x, y].Style) : null;
        app.WaitFor(() => ColorOf("int x") != ColorOf("int y"), "the colors");
        Assert.AreEqual(In(Palette.Syntax("keyword")), ColorOf("int x"));
        Assert.AreEqual(In(Palette.Syntax("code")), ColorOf("int y"));
        // What a language gives no color looks like any code.
        Assert.AreEqual(ColorOf("int y"), ColorOf(";"));
        app.Workbench.ChangeSettings(("editor.syntaxHighlight", false));
        app.Tick();
        Assert.AreEqual(ColorOf("int y"), ColorOf("int x"));
    }

    [TestMethod]
    public void The_text_starts_two_cells_from_the_border_as_in_ttt()
    {
        using var app = Opened("- a\n\n|b|c|\n|-|-|\n|d|e|");
        Preview(app, "b │ c");
        foreach (var row in (string[])["│  • a", "│  b │ c", "│  ──┼──", "│  d │ e"]) Assert.Contains(row, app.Screen);
    }

    [TestMethod]
    [DataRow("a.MARKDOWN", true)]
    [DataRow("a.txt", false)]
    [DataRow(null, false)]
    public void Only_Markdown_has_a_preview(string? file, bool isMarkdown)
    {
        using var app = new TestApp((file ?? "b", "本文"));
        if (file is not null) app.Open(file);
        app.Press("ctrl+k shift+v");
        Assert.AreEqual(isMarkdown, app.Screen.Contains("(プレビュー)"));
        Assert.AreEqual(!isMarkdown, app.Screen.Contains("Markdown のファイル"));
        app.Workbench.Commands["markdown.previewRight"].Run();
        Assert.HasCount(isMarkdown ? 2 : 1, app.Workbench.Editors.Groups);
    }

    [TestMethod]
    public void A_file_without_a_name_has_a_preview()
    {
        using var app = new TestApp();
        app.Press("ctrl+n");
        app.Type("*強調*");
        Preview(app, "強調");
        Assert.AreEqual("強調", app.Text);
        app.Press("ctrl+k shift+v");
        Assert.AreEqual("*強調*", app.Text);
        Assert.HasCount(2, Titles(app));
    }

    [TestMethod]
    public void The_preview_on_the_right_follows_typing_and_leaves_the_focus()
    {
        using var app = Opened("本文");
        var preview = PreviewRight(app, "本文");
        app.Type("- ");
        app.WaitFor(() => app.Screen.Contains("• 本文"), "the list");
        Assert.AreEqual("- 本文", app.Text);
        app.Press("ctrl+k shift+v");
        Assert.AreEqual(preview, app.Workbench.ActiveEditor);
        app.Press("ctrl+k shift+v");
        Assert.AreEqual("- 本文", app.Text);
        Assert.HasCount(2, Titles(app));
    }

    [TestMethod]
    public void Opens_at_the_caret_of_the_source_and_goes_there_again()
    {
        using var app = Opened(Long);
        app.Editor.GoTo(new(Array.IndexOf(Long.Split('\n'), "段落100の本文"), 0));
        Preview(app, "段落100の本文");
        Assert.Contains(" 段落100の本文", app.Screen);
        Assert.AreEqual("段落100の本文", app.Editor.Document.Buffer[app.Editor.Caret.Line]);
        app.Press("ctrl+k shift+v", "ctrl+home", "ctrl+k shift+v");
        app.WaitFor(() => app.Screen.Contains(" 段落1の本文"), "the other place");
    }

    [TestMethod]
    public void The_place_stays_when_the_text_above_it_changes()
    {
        using var app = Opened(Long);
        var preview = PreviewRight(app, "段落200の本文");
        preview.ScrollTo(300, 0);
        var top = preview.Document.Buffer[300];
        app.Type("新しい\r\r段落\r\r");
        app.WaitFor(() => TextOf(preview).Contains("新しい"), "the new text");
        Assert.AreEqual(304, preview.TopRow);
        Assert.AreEqual(top, preview.Document.Buffer[preview.TopRow]);
    }

    [TestMethod]
    public void A_selection_stays_when_other_text_changes()
    {
        using var app = Opened("一\n\n二三四");
        var preview = PreviewRight(app, "二三四");
        preview.Select(new Selection(new(2, 1), new(2, 3)));
        app.Type("〇");
        app.WaitFor(() => TextOf(preview).Contains("〇"), "the new text");
        Assert.AreEqual("三四", preview.SelectedWord);
    }

    [TestMethod]
    public void Wraps_again_at_another_width_and_stays_at_its_place()
    {
        var paragraphs = Enumerable.Range(1, 60).Select(i => $"第{i}段落" + string.Concat(Enumerable.Repeat("あいうえおかきくけこ", 12)));
        using var app = Opened(string.Join("\n\n", paragraphs), 161);
        app.Workbench.ShowSidebar(false);
        Preview(app, "第60段落");
        Assert.AreEqual(80, app.Editor.Document.Buffer.Lines.Max(line => CellText.Width(line, 4)));
        app.Editor.ScrollTo(app.Editor.Document.Buffer.Lines.ToList().FindIndex(line => line.StartsWith("第30段落")), 0);
        foreach (var (columns, widest) in new[] { (43, 36), (15, 8), (161, 80) })
        {
            app.Resize(columns, 30);
            app.WaitFor(() => app.Editor.Document.Buffer.Lines.Max(line => CellText.Width(line, 4)) == widest, $"rows of {widest} cells");
            Assert.StartsWith("第30段", app.Editor.Document.Buffer[app.Editor.TopRow] + app.Editor.Document.Buffer[app.Editor.TopRow + 1]);
        }
    }

    [TestMethod]
    public void Rows_are_as_wide_as_set_when_there_is_room()
    {
        using var app = Opened(string.Concat(Enumerable.Repeat("あいうえお", 40)), 163);
        app.Workbench.ShowSidebar(false);
        Preview(app, "あ");
        foreach (var (set, widest) in new[] { (40, 40), (120, 120), (1000, 156) })
        {
            app.Write(".settings/settings.json", $$"""{ "markdown": { "wrapWidth": {{set}} } }""");
            app.Workbench.ChangeSettings();
            app.WaitFor(() => app.Editor.Document.Buffer.Lines.Max(line => CellText.Width(line, 4)) == widest, $"rows of {widest} cells");
        }
    }

    [TestMethod]
    public void Headings_and_code_have_the_colors_of_the_theme()
    {
        using var app = Opened("# 見出し\n\n本文 `code`", 100);
        Preview(app, "見出し");
        foreach (var theme in new[] { "dracula", "nord" })
        {
            app.Write(".settings/settings.json", $$"""{ "theme": "{{theme}}" }""");
            app.Workbench.ChangeSettings();
            Assert.IsTrue(Palette.Syntax("code").TryGetForeground(out var code));
            foreach (var (text, expected, isBold) in new[] { ("# 見出し", (Color)Palette.Text, true), ("code", code, false) })
            {
                Style StyleOf() => app.Find(text) is var (x, y) ? app.Driver.Screen[x, y].Style : default;
                app.WaitFor(() => StyleOf().TryGetForeground(out var color) && color == expected, $"{text} in {theme}");
                Assert.AreEqual(isBold, StyleOf().TextStyle.HasFlag(TextStyle.Bold));
            }
        }
    }

    [TestMethod]
    public void The_end_of_a_full_row_does_not_scroll_sideways()
    {
        using var app = Opened(new string('あ', 200), 40);
        Preview(app, "あ");
        app.Press("end");
        Assert.AreEqual(0, app.Editor.LeftCell);
    }

    [TestMethod]
    public void Saving_in_the_preview_saves_the_source()
    {
        using var app = Opened("本文");
        app.Type("# ");
        Preview(app, "本文");
        Assert.AreEqual(2, app.Screen.Split('●').Length - 1);
        app.Press("ctrl+s");
        Assert.AreEqual("# 本文\n", app.Read("a.md"));
        Assert.DoesNotContain("●", app.Screen);
    }

    [TestMethod]
    public void The_last_tab_with_unsaved_text_asks_before_it_closes()
    {
        using var app = Opened("本文");
        app.Type("新しい");
        Preview(app, "新しい本文");
        app.Press("ctrl+k shift+v", "ctrl+w");
        CollectionAssert.AreEqual(new[] { "a.md (プレビュー)" }, Titles(app));
        app.Press("ctrl+w");
        Assert.Contains("変更を保存しますか", app.Screen);
        app.Press("enter");
        Assert.AreEqual("新しい本文\n", app.Read("a.md"));
        Assert.IsEmpty(Titles(app));
    }

    [TestMethod]
    public void Closing_the_preview_of_an_open_file_asks_nothing()
    {
        using var app = Opened("本文");
        app.Type("新しい");
        Preview(app, "新しい本文");
        app.Press("ctrl+w");
        CollectionAssert.AreEqual(new[] { "a.md" }, Titles(app));
        Assert.AreEqual("新しい本文", app.Text);
    }

    [TestMethod]
    public void The_source_opens_again_with_its_text_at_the_same_place()
    {
        using var app = Opened(Long);
        app.Type("新しい");
        app.Press("ctrl+end");
        Preview(app, "段落200の本文");
        app.Press("ctrl+k shift+v", "ctrl+w", "ctrl+k shift+v");
        CollectionAssert.AreEqual(new[] { "a.md (プレビュー)", "a.md" }, Titles(app));
        Assert.StartsWith("新しい## ", app.Text);
        Assert.AreEqual("段落200の本文", app.Editor.Document.Buffer[app.Editor.Caret.Line]);
        app.Press("ctrl+s");
        Assert.StartsWith("新しい## ", app.Read("a.md"));
    }

    [TestMethod]
    public void The_preview_alone_follows_a_change_on_disk()
    {
        using var app = Opened("古い本文");
        Preview(app, "古い本文");
        app.Press("ctrl+k shift+v", "ctrl+w");
        app.Write("a.md", "# 新しい題\n");
        app.WaitFor(() => app.Screen.Contains(" 新しい題"), "the text on the disk");
    }

    [TestMethod]
    public void A_hidden_preview_shows_the_latest_text_when_its_tab_is_chosen()
    {
        using var app = Opened("本文");
        Preview(app, "本文");
        app.Press("ctrl+k shift+v");
        app.Type("新しい");
        app.Press("ctrl+pagedown");
        app.WaitFor(() => app.Text == "新しい本文", "the latest text");
    }

    [TestMethod]
    public void Text_can_be_found_and_copied_but_not_changed()
    {
        using var app = Opened("一 **二** 三\n\n[四](五)");
        Preview(app, "四");
        app.Press("ctrl+f");
        app.Type("二 三");
        app.Press("enter", "escape", "ctrl+c");
        Assert.AreEqual("二 三", app.Workbench.Copied);
        app.Type("x");
        app.Press("enter", "backspace", "ctrl+x", "ctrl+v", "ctrl+z");
        Assert.AreEqual("一 二 三\n\n四 (五)", app.Text);
    }

    [TestMethod]
    public void A_split_shows_the_same_place()
    {
        using var app = Opened(Long);
        app.Press("ctrl+end");
        Preview(app, "段落200の本文");
        app.Workbench.SplitActive(sideBySide: true);
        app.WaitFor(() => app.Screen.Split(" 段落200の本文").Length == 3, "both previews");
        CollectionAssert.AreEqual(new[] { "a.md", "a.md (プレビュー)", "a.md (プレビュー)" }, Titles(app));
    }

    [TestMethod]
    public void Control_characters_do_not_reach_the_terminal()
    {
        using var app = Opened("a\e[31mb\n\n```\nc\ad\n```");
        Preview(app, "c");
        Assert.Contains("a␛[31mb", app.Screen);
        Assert.Contains("c␇d", app.Screen);
    }

    [TestMethod]
    public void The_gutter_is_empty()
    {
        using var app = Opened("- 一\n  - 二\n    - 三");
        Preview(app, "三");
        Assert.AreEqual(app.Workbench.Editors.Bounds.X + 2, app.Find("• 一").X);
        Assert.DoesNotContain("⌄ •", app.Screen);
        app.Press("ctrl+k 0");
        Assert.Contains("• 三", app.Screen);
    }
}
