using System.Text;
using Tue.App;

namespace Tue.Tests.Search;

[TestClass]
public class SearchPanelTests
{
    static TestApp Start(params (string Path, string Text)[] files) => new(
        files.Any(f => f.Path == ".settings/settings.json")
            ? files
            : [.. files, (".settings/settings.json", """{ "search": { "debounce": 0 } }""")]);

    static void Search(TestApp app, string text, string summary)
    {
        app.Press("ctrl+k f");
        app.Type(text);
        app.WaitFor(() => app.Screen.Contains(summary), summary);
    }

    static void ReplaceAll(TestApp app, string with, string message)
    {
        app.Press("ctrl+k r", "tab");
        app.Type(with);
        app.ClickOn("⟳すべて");
        app.Type("r");
        app.WaitFor(() => app.Screen.Contains(message), message);
    }

    [TestMethod]
    public void Opening_a_match_selects_it_in_the_editor()
    {
        using var app = Start(("a.txt", "one\n日本語👍ﾊﾞ foo bar"), ("b.txt", "foo"));
        Search(app, "foo", "2 件 / 2 ファイル");
        app.Press("down", "enter");
        Assert.AreEqual("a.txt", app.Workbench.ActiveTab!.Title);
        Assert.AreEqual("foo", app.Editor.SelectedWord);
        app.Type("猫");
        Assert.AreEqual("one\n日本語👍ﾊﾞ 猫 bar", app.Text);
    }

    [TestMethod]
    public void F4_goes_from_result_to_result_without_leaving_the_editor()
    {
        using var app = Start(("a.txt", "x foo"), ("b.txt", "foo"));
        app.Press("f4");
        Assert.Contains("検索結果がありません", app.Screen);
        Search(app, "foo", "2 件 / 2 ファイル");
        app.Press("f4");
        Assert.AreEqual("a.txt", app.Workbench.ActiveTab!.Title);
        Assert.AreSame(app.Editor, app.Workbench.Focused);
        Assert.AreEqual("foo", app.Editor.SelectedWord);
        app.Press("f4");
        Assert.AreEqual("b.txt", app.Workbench.ActiveTab!.Title);
        app.Press("f4");
        Assert.Contains("最後の検索結果です", app.Screen);
        app.Press("shift+f4");
        Assert.AreEqual("a.txt", app.Workbench.ActiveTab!.Title);
        app.Press("shift+f4");
        Assert.Contains("最初の検索結果です", app.Screen);
    }

    [TestMethod]
    public void Whole_words_are_searched_and_replaced()
    {
        using var app = Start(("a.txt", "cat concat"), ("b.txt", "cat_1"));
        Search(app, "cat", "3 件 / 2 ファイル");
        app.Press("alt+w");
        app.WaitFor(() => app.Screen.Contains("1 件 / 1 ファイル"), "the whole words");
        app.ClickOn("ab");
        app.WaitFor(() => app.Screen.Contains("3 件 / 2 ファイル"), "every match");
        app.Press("alt+w");
        app.WaitFor(() => app.Screen.Contains("1 件 / 1 ファイル"), "the whole words again");
        ReplaceAll(app, "dog", "1 件を置換しました");
        Assert.AreEqual(("dog concat", "cat_1"), (app.Read("a.txt"), app.Read("b.txt")));
    }

    [TestMethod]
    public void The_selected_text_becomes_the_search_text()
    {
        using var app = Start(("a.txt", "猫 犬"), ("b.txt", "猫"));
        app.Open("a.txt");
        app.Press("shift+right", "ctrl+k f");
        app.WaitFor(() => app.Screen.Contains("2 件 / 2 ファイル"), "the result");
        app.Type("犬");
        app.WaitFor(() => app.Screen.Contains("1 件 / 1 ファイル"), "the new result");
    }

    [TestMethod]
    public void Files_fold_and_stay_folded_when_the_result_is_updated()
    {
        using var app = Start(("a.txt", "foo first"), ("b.txt", "foo second"));
        Search(app, "foo", "2 件 / 2 ファイル");
        app.ClickOn("a.txt");
        Assert.DoesNotContain("foo first", app.Screen);
        app.Write("c.txt", "foo third");
        app.Workbench.NotifyFilesChanged();
        app.WaitFor(() => app.Screen.Contains("foo third"), "the new file");
        Assert.DoesNotContain("foo first", app.Screen);
        Assert.Contains("foo second", app.Screen);
    }

    [TestMethod]
    public void Unsaved_text_is_what_gets_searched()
    {
        using var app = Start(("a.txt", "old"));
        app.Open("a.txt");
        app.Type("猫");
        Search(app, "猫", "1 件 / 1 ファイル");
        app.Press("enter", "enter");
        Assert.AreEqual("猫old", app.Text);
    }

    [TestMethod]
    public void Replacing_all_keeps_line_endings_byte_order_marks_and_other_files()
    {
        using var app = Start(("crlf.txt", "foo\r\n日本語 foo foo\r\n"), ("open.txt", "foo\n"), ("other.txt", "bar"));
        File.WriteAllText(app.PathOf("bom.txt"), "foo 猫", new UTF8Encoding(true));
        app.Open("open.txt");
        Search(app, "foo", "5 件 / 3 ファイル");
        ReplaceAll(app, "猫", "3 個のファイルで 5 件を置換しました");
        Assert.AreEqual("猫\r\n日本語 猫 猫\r\n", app.Read("crlf.txt"));
        CollectionAssert.AreEqual((byte[])[0xEF, 0xBB, 0xBF, .. "猫 猫"u8], File.ReadAllBytes(app.PathOf("bom.txt")));
        Assert.AreEqual("猫\n", app.Read("open.txt"));
        Assert.AreEqual("bar", app.Read("other.txt"));
        app.Workbench.Editors.FocusActive();
        app.Press("ctrl+z");
        Assert.AreEqual("foo\n", app.Text);
    }

    [TestMethod]
    public void Replacing_in_a_file_with_unsaved_changes_does_not_save_it()
    {
        using var app = Start(("a.txt", "foo"));
        app.Open("a.txt");
        app.Type("new ");
        Search(app, "foo", "1 件 / 1 ファイル");
        ReplaceAll(app, "猫", "(未保存 1 個)");
        Assert.AreEqual("new 猫", app.Text);
        Assert.AreEqual("foo", app.Read("a.txt"));
        app.Workbench.Editors.FocusActive();
        app.Press("ctrl+z");
        Assert.AreEqual("new foo", app.Text);
    }

    [TestMethod]
    public void Files_that_changed_after_the_search_are_left_alone()
    {
        using var app = Start(("a.txt", "foo"), ("b.txt", "foo"));
        Search(app, "foo", "2 件 / 2 ファイル");
        app.Write("a.txt", "my foo");
        ReplaceAll(app, "猫", "a.txt (検索後に変更されています)");
        Assert.AreEqual("my foo", app.Read("a.txt"));
        Assert.AreEqual("猫", app.Read("b.txt"));
    }

    [TestMethod]
    public void Files_in_another_encoding_are_skipped_and_named()
    {
        using var app = Start(("a.txt", "foo"));
        byte[] latin1 = [.. "foo caf"u8, 0xE9];
        File.WriteAllBytes(app.PathOf("latin1.txt"), latin1);
        Search(app, "foo", "2 件 / 2 ファイル");
        ReplaceAll(app, "猫", "latin1.txt (対応していない文字コードです)");
        Assert.AreEqual("猫", app.Read("a.txt"));
        CollectionAssert.AreEqual(latin1, File.ReadAllBytes(app.PathOf("latin1.txt")));
    }

    [TestMethod]
    public void Enter_in_the_replace_field_replaces_one_match_or_one_file()
    {
        using var app = Start(("a.txt", "foo foo\nfoo"), ("b.txt", "foo"));
        Search(app, "foo", "4 件 / 2 ファイル");
        app.Press("ctrl+k r", "tab");
        app.Type("猫");
        app.Press("down", "down", "enter");
        app.WaitFor(() => app.Screen.Contains("3 件 / 2 ファイル"), "one replacement");
        Assert.AreEqual("foo 猫\nfoo", app.Read("a.txt"));
        app.Press("up", "up", "up", "enter");
        app.WaitFor(() => app.Screen.Contains("1 件 / 1 ファイル"), "the file");
        Assert.AreEqual("猫 猫\n猫", app.Read("a.txt"));
        Assert.AreEqual("foo", app.Read("b.txt"));
    }

    [TestMethod]
    public void Pressing_enter_quickly_replaces_one_match_after_the_other()
    {
        using var app = Start(("a.txt", "foo\nfoo\nfoo"));
        Search(app, "foo", "3 件 / 1 ファイル");
        app.Press("ctrl+k r", "tab");
        app.Type("猫");
        app.Press("down");
        for (var left = 2; left > 0; left--)
        {
            // In one piece. On a slow machine, new results could arrive between the keys, and each key would replace a match.
            app.Type("\r\r\r");
            app.WaitFor(() => app.Screen.Contains($"{left} 件 / 1 ファイル"), "the next match");
        }
        Assert.AreEqual("猫\n猫\nfoo", app.Read("a.txt"));
    }

    [TestMethod]
    public void Results_catch_up_when_the_sidebar_is_shown_again()
    {
        using var app = Start(("a.txt", "foo"));
        Search(app, "foo", "1 件 / 1 ファイル");
        app.Workbench.ShowSidebar(false);
        app.Write("b.txt", "foo");
        app.Workbench.NotifyFilesChanged();
        app.Workbench.ShowSidebar(true);
        app.WaitFor(() => app.Screen.Contains("2 件 / 2 ファイル"), "the new file");
    }

    [TestMethod]
    public void Regular_expressions_replace_with_groups()
    {
        using var app = Start(("a.txt", "名前: 太郎\n名前: 花子"));
        app.Press("ctrl+k f", "alt+r");
        Search(app, @"名前: (\S+)", "2 件 / 1 ファイル");
        ReplaceAll(app, "$1さん", "2 件を置換しました");
        Assert.AreEqual("太郎さん\n花子さん", app.Read("a.txt"));
        app.Press("ctrl+k f");
        app.Type("(");
        app.WaitFor(() => app.Screen.Contains("unclosed group"), "the error");
    }

    [TestMethod]
    public void Alt_C_minds_the_case_here_and_does_nothing_elsewhere()
    {
        using var app = Start(("a.txt", "foo\nFOO"));
        Search(app, "foo", "2 件 / 1 ファイル");
        app.Press("alt+c");
        app.WaitFor(() => app.Screen.Contains("1 件 / 1 ファイル"), "the exact match");
        app.Press("tab", "alt+c");
        app.WaitFor(() => app.Screen.Contains("2 件 / 1 ファイル"), "both matches");
        app.Open("a.txt");
        app.Press("alt+c");
        Assert.AreEqual("foo\nFOO", app.Text);
        Assert.Contains("2 件 / 1 ファイル", app.Screen);
    }

    [TestMethod]
    public void Cancelling_the_question_changes_nothing()
    {
        using var app = Start(("a.txt", "foo"));
        Search(app, "foo", "1 件 / 1 ファイル");
        app.Press("ctrl+k r", "tab");
        app.ClickOn("⟳すべて");
        Assert.Contains("削除しますか", app.Screen);
        app.Press("escape");
        Assert.AreEqual("foo", app.Read("a.txt"));
        app.Type("猫");
        Assert.Contains("猫", app.Screen);
    }

    [TestMethod]
    public void The_search_stops_at_a_limit_and_says_so()
    {
        using var app = Start([.. Enumerable.Range(0, 150).Select(i => ($"{i:000}.txt", string.Concat(Enumerable.Repeat("foo\n", 120))))]);
        Search(app, "foo", "10,000 件 / 100 ファイル");
        Assert.Contains("打ち切りました", app.Screen);
        Assert.Contains("100+", app.Screen);
    }

    [TestMethod]
    public void Tab_visits_every_field_and_the_list()
    {
        using var app = new TestApp(KeyEncoding.Kitty, ("a.cs", "foo"), ("a.js", "foo"), ("b.js", "foo"));
        Search(app, "foo", "3 件 / 3 ファイル");
        Assert.DoesNotContain("含めるファイル", app.Screen);
        app.Press("ctrl+shift+j");
        app.Type("*.js");
        app.Press("tab");
        app.Type("b*");
        app.WaitFor(() => app.Screen.Contains("1 件 / 1 ファイル"), "the filtered result");
        app.Press("tab", "down", "enter");
        Assert.AreEqual("a.js", app.Workbench.ActiveTab!.Title);
        app.Press("ctrl+k f", "tab", "tab", "tab", "shift+tab");
        app.Press("backspace", "backspace");
        app.WaitFor(() => app.Screen.Contains("2 件 / 2 ファイル"), "the wider result");
    }

    [TestMethod]
    public void The_files_to_search_can_be_hidden_and_still_count()
    {
        using var app = Start(("a.cs", "foo"), ("a.js", "foo"));
        app.Press("ctrl+k f");
        app.ClickOn(" ‹ ");
        app.Type("*.js");
        var closed = app.Find(" ⌄ ");
        app.ClickOn(" ⌄ ");
        Assert.DoesNotContain("*.js", app.Screen);
        app.Type("foo");
        app.WaitFor(() => app.Screen.Contains("1 件 / 1 ファイル"), "the result in one file");
        Assert.Contains("⌄ a.js (1)", app.Screen);
        Assert.AreEqual((closed.X, closed.Y), app.Find(" ‹ "));
    }

    [TestMethod]
    public void A_long_path_loses_its_start_and_keeps_the_number_of_results()
    {
        using var app = Start(("とても長い名前のフォルダ/その中のフォルダ/結果.txt", "foo\n\t\tfoo bar"));
        Search(app, "foo", "2 件 / 1 ファイル");
        Assert.Contains($"{Path.DirectorySeparatorChar}結果.txt (2)", app.Screen);
        Assert.Contains("⌄ …", app.Screen);
        Assert.Contains("  2: foo bar", app.Screen);
    }
}
