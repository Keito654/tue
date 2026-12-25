namespace Tue.Tests.App;

[TestClass]
public class PaletteTests
{
    static TestApp Opened(string text = "one\ntwo")
    {
        var app = new TestApp(("a.txt", text));
        app.Open("a.txt");
        app.Press("f1");
        return app;
    }

    [TestMethod]
    [DataRow("行を削除")]
    [DataRow("deleteline")]
    [DataRow("ctrl+k 行を　削除")]
    public void Runs_a_command_found_by_its_title_id_or_key(string words)
    {
        using var app = Opened();
        app.Type(words);
        app.Press("enter");
        Assert.AreEqual("two", app.Text);
        app.Type("x");
        Assert.AreEqual("xtwo", app.Text);
    }

    [TestMethod]
    public void Names_that_start_with_the_text_come_first()
    {
        using var app = Opened();
        app.Type("設定");
        var rows = app.Screen.Split('\n');
        Assert.Contains("settings.open", rows[Array.FindIndex(rows, row => row.Contains("> 設定")) + 2]);
        Assert.Contains("選択の起点を設定", app.Screen);
    }

    [TestMethod]
    public void A_click_runs_a_command()
    {
        using var app = Opened();
        app.Type("行を削除");
        app.ClickOn("editor.deleteLine");
        Assert.AreEqual("two", app.Text);
    }

    [TestMethod]
    public void A_command_can_open_another_dialog()
    {
        using var app = Opened();
        app.Type("goToLine");
        app.Press("enter");
        app.Type("2");
        app.Press("enter");
        Assert.AreEqual(1, app.Editor.Caret.Line);
    }

    [TestMethod]
    public void Escape_and_enter_without_a_match_change_nothing()
    {
        using var app = Opened();
        app.Type("そんな操作はない");
        Assert.Contains("見つかりませんでした", app.Screen);
        app.Press("enter", "escape");
        app.Type("x");
        Assert.AreEqual("xone\ntwo", app.Text);
    }

    [TestMethod]
    public void Shows_the_chosen_row_and_its_key_on_a_small_screen()
    {
        using var app = new TestApp(60, 14);
        app.Press("f1");
        Assert.Contains("Ctrl+N ", app.Screen);
        for (var i = 0; i < 20; i++) app.Press("pagedown");
        Assert.Contains("terminal.moveToPanel", app.Screen);
    }

    [TestMethod]
    public void Lists_only_what_works_where_the_focus_is()
    {
        using var app = Opened();
        app.Type("editor.undo");
        Assert.Contains("元に戻す", app.Screen);
        app.Press("escape", "ctrl+k e", "f1");
        app.Type("editor.undo");
        Assert.DoesNotContain("元に戻す", app.Screen);
    }
}
