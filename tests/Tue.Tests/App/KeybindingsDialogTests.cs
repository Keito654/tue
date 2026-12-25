using Tue.App;
using Tue.Settings;

namespace Tue.Tests.App;

[TestClass]
public class KeybindingsDialogTests
{
    const string Keys = ".settings/keybindings.json";

    static TestApp Opened(string search = "", string keys = "{ }", KeyEncoding encoding = KeyEncoding.Vt)
    {
        var app = new TestApp(encoding, (Keys, keys), ("a.txt", "text"));
        app.Press("ctrl+k ctrl+s");
        if (search.Length > 0) app.Type(search);
        return app;
    }

    static string RowOf(TestApp app, string title) => app.Screen.Split('\n').First(line => line.Contains($"│ {title}")).Split($"│ {title}")[1].Split('│')[0].Insert(0, title).Trim();

    [TestMethod]
    public void Lists_every_command_with_its_keys_and_marks_the_changed_ones()
    {
        using var app = Opened("file.", """{ "file.new": "alt+9", "file.save": "" }""");
        Assert.MatchesRegex(@"^新しいファイル +\* Alt\+9$", RowOf(app, "新しいファイル"));
        Assert.MatchesRegex(@"^保存 +\* なし$", RowOf(app, "保存 "));
        app.Press("ctrl+a", "backspace");
        Assert.Contains("❯ コマンドの名前、ID、キーで絞り込み", app.Screen);
        foreach (var command in app.Workbench.Commands.All)
        {
            Assert.Contains($"│ {CellText(command.Title)}", app.Screen, command.Id);
            app.Press("down");
        }

        static string CellText(string title) => Tue.Editing.CellText.Fit(title, 30)[..^1];
    }

    [TestMethod]
    [DataRow("ctrl+w", "タブを閉じる")]
    [DataRow("TAB.close", "タブを閉じる")]
    [DataRow("サイドバー 切り替え", "サイドバー")]
    public void Finds_commands_by_key_id_and_words(string search, string title)
    {
        using var app = Opened(search);
        Assert.Contains(title, app.Screen.Split('\n').SkipWhile(line => !line.Contains('❯')).Skip(2).First());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void The_new_key_is_the_one_that_the_user_presses(bool isKitty)
    {
        using var app = Opened("sidebar.toggle", encoding: isKitty ? KeyEncoding.Kitty : KeyEncoding.Vt);
        var wasVisible = app.Workbench.Sidebar.IsVisible;
        app.Press("enter");
        Assert.Contains("キーを押してください…", app.Screen);
        app.Press("alt+9");
        Assert.Contains("Enter で決定", app.Screen);
        Assert.AreEqual("{ }", app.Read(Keys));
        app.Press("enter");
        Assert.Contains("\"sidebar.toggle\": \"alt+9\"", app.Read(Keys));
        Assert.Contains("* Alt+9", app.Screen);
        // The search still has the focus, without anything of the keys.
        app.Type("x");
        Assert.Contains("❯ sidebar.togglex", app.Screen);
        app.Press("escape");
        Assert.DoesNotContain("❯", app.Screen);
        app.Press("ctrl+b");
        Assert.AreEqual(wasVisible, app.Workbench.Sidebar.IsVisible);
        app.Press("alt+9");
        Assert.AreEqual(!wasVisible, app.Workbench.Sidebar.IsVisible);
    }

    [TestMethod]
    public void Two_keys_in_a_row_are_saved_with_the_second()
    {
        using var app = Opened("sidebar.toggle");
        app.Press("enter", "ctrl+k", "h");
        Assert.Contains("\"sidebar.toggle\": \"ctrl+k h\"", app.Read(Keys));
        Assert.Contains("❯ sidebar.toggle ", app.Screen);
        // Keys that mean something in the dialog or in the editor can be recorded too.
        app.Press("enter", "ctrl+w", "ctrl+c");
        app.Press("enter");
        Assert.Contains("\"sidebar.toggle\": \"ctrl+w ctrl+c\"", app.Read(Keys));
    }

    [TestMethod]
    public void Tells_which_commands_have_the_key_already()
    {
        using var app = Opened("file.new");
        app.Press("enter", "ctrl+s");
        Assert.Contains("Ctrl+S は「保存」も使っています", app.Screen);
        app.Press("escape");
        Assert.AreEqual("{ }", app.Read(Keys));
        Assert.DoesNotContain("も使っています", app.Screen);
        app.Press("enter", "ctrl+k", "ctrl+t");
        // Two keys wait for Enter as well then.
        Assert.AreEqual("{ }", app.Read(Keys));
        Assert.Contains("Ctrl+K Ctrl+T は「テーマの選択…」も使っています", app.Screen);
        app.Press("enter");
        Assert.Contains("\"file.new\": \"ctrl+k ctrl+t\"", app.Read(Keys));
        Assert.Contains("Ctrl+K Ctrl+T は「テーマの選択…」も使っています", app.Screen);
        app.Press("escape", "ctrl+k ctrl+t");
        Assert.HasCount(1, app.Workbench.Editors.Tabs.ToArray());
    }

    [TestMethod]
    public void A_character_alone_is_no_key()
    {
        using var app = Opened("file.new");
        app.Press("enter");
        app.Type("a");
        Assert.Contains("文字のキーは、Ctrl か Alt と一緒に押してください", app.Screen);
        app.Press("enter");
        Assert.AreEqual("{ }", app.Read(Keys));
        Assert.Contains("❯ file.new ", app.Screen);
    }

    [TestMethod]
    public void Keys_can_be_cleared_and_brought_back()
    {
        using var app = Opened("sidebar.toggle");
        app.Press("delete");
        Assert.Contains("\"sidebar.toggle\": \"\"", app.Read(Keys));
        Assert.Contains("* なし", app.Screen);
        app.ClickOn(" リセット ");
        Assert.DoesNotContain("sidebar.toggle", app.Read(Keys));
        Assert.Contains("Ctrl+B ", app.Screen);
        app.Press("tab", "tab", "tab", "tab", "enter");
        Assert.Contains("* なし", app.Screen);
        app.Press("left", "space");
        Assert.DoesNotContain("* なし", app.Screen);
        app.Press("escape", "escape");
        Assert.DoesNotContain("リセット", app.Screen);
    }

    [TestMethod]
    public void Leads_to_the_file()
    {
        using var app = Opened();
        app.ClickOn(" JSON で編集 ");
        Assert.AreEqual("keybindings.json", app.Workbench.ActiveTab!.Title);
        Assert.DoesNotContain("リセット", app.Screen);
    }
}
