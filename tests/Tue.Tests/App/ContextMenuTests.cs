using Tue.App;
using Tue.Tests.Lsp;
using Tue.Text;
using XenoAtom.Terminal;

namespace Tue.Tests.App;

[TestClass]
public class ContextMenuTests
{
    static void RightClick(TestApp app, string text, int right = 0)
    {
        var (x, y) = app.Find(text);
        app.Driver.Click(x + right, y, TerminalMouseButton.Right);
        app.Tick();
    }

    [TestMethod]
    public void A_right_click_in_a_text_moves_the_caret_and_offers_what_can_be_done()
    {
        using var app = new TestApp(("a.txt", "one two\nthree"));
        app.Open("a.txt");
        RightClick(app, "three", 2);
        Assert.AreEqual(new Position(1, 2), app.Editor.Caret);
        foreach (var title in (string[])["元に戻す", "やり直し", "切り取り", "コピー", "貼り付け", "すべて選択", "検索", "置換", "行へ移動"]) app.Find($"│ {title}");
        Assert.DoesNotContain("定義へ移動", app.Screen);
        app.ClickOn("すべて選択");
        app.Press("ctrl+c");
        Assert.AreEqual("one two\nthree", app.Workbench.Copied);
    }

    [TestMethod]
    public void A_right_click_in_the_selection_keeps_it()
    {
        using var app = new TestApp(("a.txt", "one two\nthree"));
        app.Open("a.txt");
        app.Press("shift+right", "shift+right", "shift+right");
        RightClick(app, "one", 1);
        app.ClickOn("切り取り");
        Assert.AreEqual(" two\nthree", app.Text);
        Assert.AreEqual("one", app.Workbench.Copied);
        // The keys go to the text again.
        app.Type("x");
        Assert.AreEqual("x two\nthree", app.Text);
    }

    [TestMethod]
    public void With_a_language_server_the_menu_starts_with_what_it_can_do()
    {
        using var lsp = new LspApp("\"textDocument/definition\": null", files: ("a.fk", "foo"));
        lsp.Open("a.fk");
        lsp.App.Press("shift+f10");
        foreach (var title in (string[])["定義へ移動", "参照を検索", "名前を変更", "ドキュメントの整形", "元に戻す"]) lsp.App.Find($"│ {title}");
        lsp.App.ClickOn("定義へ移動");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("定義が見つかりませんでした"), "the answer");
    }

    [TestMethod]
    public void The_key_opens_the_menu_of_what_has_the_focus()
    {
        using var app = new TestApp(("a.txt", "one\ntwo"), ("b.txt", "b"));
        app.Open("a.txt");
        app.Press("down", "right", "shift+f10");
        Assert.Contains("╭", app.Screen.Split('\n')[app.Find("two").Y + 1]);
        app.Press("escape", "ctrl+k e", "down", "down", "shift+f10");
        app.ClickOn("横に開く");
        Assert.AreEqual("b", app.Text);
        Assert.HasCount(2, app.Workbench.Editors.Groups);
        app.Press("ctrl+w", "ctrl+w", "shift+f10");
        app.Find("│ 閉じたタブを開く");
    }

    [TestMethod]
    public void A_tab_and_its_group_have_menus()
    {
        using var app = new TestApp(("a.txt", "one"), ("b.txt", "two"), ("c.txt", "three"));
        foreach (var file in (string[])["a.txt", "b.txt", "c.txt"]) app.Open(file);
        RightClick(app, "b.txt");
        foreach (var title in (string[])["タブを閉じる", "ほかのタブを閉じる", "すべてのタブを閉じる", "保存済みのタブを閉じる", "タブを開いたままにする", "タブを左へ移動", "タブを右へ移動", "相対パスをコピー", "アクティブなファイルを表示", "横に開く"]) app.Find($"│ {title}");
        app.ClickOn("絶対パスをコピー");
        Assert.AreEqual(app.PathOf("b.txt"), app.Workbench.Copied);
        RightClick(app, "a.txt");
        Assert.DoesNotContain("タブを左へ移動", app.Screen);
        app.ClickOn("ほかのタブを閉じる");
        Assert.AreEqual("a.txt", app.Workbench.Editors.Tabs.Single().Title);

        var (x, y) = app.Find("a.txt ✕");
        app.Driver.Click(98, y);
        app.Tick();
        Assert.DoesNotContain("分割を閉じる", app.Screen);
        app.ClickOn("閉じたタブを開く");
        Assert.AreEqual("c.txt", app.Workbench.ActiveTab!.Title);
        app.Driver.Click(98, y);
        app.Tick();
        app.ClickOn("右に分割");
        app.Driver.Click(98, y);
        app.Tick();
        app.ClickOn("分割を閉じる");
        Assert.HasCount(1, app.Workbench.Editors.Groups);
    }

    [TestMethod]
    public void The_menu_of_the_explorer_searches_and_folds()
    {
        using var app = new TestApp(("src/a.txt", "one"));
        app.ClickOn("src");
        Assert.Contains("a.txt", app.Screen);
        app.ClickOn("⋮");
        app.ClickOn("すべてのフォルダを閉じる");
        Assert.DoesNotContain("a.txt", app.Screen);
        app.ClickOn("⋮");
        app.ClickOn("複数ファイルを検索");
        Assert.IsInstanceOfType<Tue.Search.SearchPanel>(app.Workbench.Sidebar.Current);
    }
}
