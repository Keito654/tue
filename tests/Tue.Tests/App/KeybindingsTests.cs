using System.Text.Json;
using Tue.App;
using Tue.Settings;

namespace Tue.Tests.App;

[TestClass]
public class KeybindingsTests
{
    const string Keys = ".settings/keybindings.json";

    TestApp? _app;

    [TestCleanup]
    public void Close() => _app?.Dispose();

    TestApp With(string json, params (string, string)[] files) => _app = new TestApp([(Keys, json), .. files]);

    [TestMethod]
    [DataRow("""{ "sidebar.search": "ctrl+t" }""")]
    [DataRow("""{ "sidebar.search": ["ctrl+t"], }""")]
    [DataRow("""
        // Mine
        { /* first */ "sidebar.search": ["alt+9", "ctrl+t"] }
        """)]
    [DataRow("""[{ "key": "ctrl+t", "command": "sidebar.search" }]""")]
    public void Own_keys_replace_the_default_ones(string json)
    {
        var app = With(json);
        Assert.AreEqual(app.Workbench.Commands["sidebar.search"].Keys[0].Shown, app.Workbench.Commands.ShortcutOf("sidebar.search"));
        app.Press("ctrl+t");
        Assert.IsInstanceOfType<Tue.Search.SearchPanel>(app.Workbench.Sidebar.Current);
        Assert.IsFalse(app.Workbench.IsBottomPanelVisible);
        app.Workbench.Commands["sidebar.explorer"].Run();
        app.Press("ctrl+k", "f");
        Assert.IsNotInstanceOfType<Tue.Search.SearchPanel>(app.Workbench.Sidebar.Current);
    }

    [TestMethod]
    [DataRow("\"\"")]
    [DataRow("[]")]
    public void Keys_can_be_taken_away(string nothing)
    {
        var app = With($$"""{ "file.new": {{nothing}} }""");
        app.Press("ctrl+n");
        Assert.IsNull(app.Workbench.ActiveTab);
        Assert.DoesNotContain("Ctrl+N", app.Screen);
        app.Workbench.Commands["file.new"].Run();
        Assert.IsNotNull(app.Workbench.ActiveTab);
    }

    [TestMethod]
    [DataRow("""{ "no.such": "ctrl+t" }""", "「no.such」というコマンドはありません")]
    [DataRow("""{ "file.save": "ctrl+hyper" }""", "file.save: 「ctrl+hyper」というキーはありません")]
    [DataRow("""{ "file.save": "hyper+s" }""", "file.save: 「hyper」というキーはありません")]
    [DataRow("""{ "file.save": "ctrl+k ctrl+k s" }""", "3つ以上続けて押すキーは使えません")]
    [DataRow("""{ "file.save": "x+", "no.such": "" }""", "(ほか 1 件)")]
    [DataRow("""{ "file.save": 1 }""", "keybindings.json を読めません")]
    [DataRow("{ ", "keybindings.json を読めません")]
    [DataRow("""{ "file.save": "\ud800" }""", "keybindings.json を読めません")]
    public void Mistakes_are_reported_and_leave_the_other_keys_alone(string json, string message)
    {
        var app = With(json, ("a.txt", "x"));
        Assert.Contains(message, app.Screen);
        app.Open("a.txt");
        app.Type("y");
        app.Press("ctrl+s");
        Assert.AreEqual("yx\n", app.Read("a.txt"));
    }

    [TestMethod]
    public void Saving_the_file_changes_the_keys_at_once()
    {
        _app = new TestApp();
        _app.Workbench.Commands["view.keybindingsJson"].Run();
        _app.Tick();
        Assert.AreEqual("keybindings.json", _app.Workbench.ActiveTab!.Title);
        Assert.IsTrue(File.Exists(_app.PathOf(Keys)));
        _app.Press("ctrl+a");
        _app.Workbench.Copy("""{ "sidebar.toggle": "alt+9" }""");
        _app.Press("ctrl+v", "ctrl+s");
        var wasVisible = _app.Workbench.Sidebar.IsVisible;
        _app.Press("ctrl+b");
        Assert.AreEqual(wasVisible, _app.Workbench.Sidebar.IsVisible);
        _app.Press("alt+9");
        Assert.AreEqual(!wasVisible, _app.Workbench.Sidebar.IsVisible);

        _app.Press("ctrl+a");
        _app.Workbench.Copy("{");
        _app.Press("ctrl+v", "ctrl+s");
        Assert.Contains("keybindings.json を読めません", _app.Screen);
        _app.Press("alt+9");
        Assert.AreEqual(wasVisible, _app.Workbench.Sidebar.IsVisible);
    }

    [TestMethod]
    public void The_template_changes_nothing()
    {
        _app = new TestApp();
        _app.Workbench.OpenKeybindings();
        var (keys, error) = KeybindingsFile.Load(_app.PathOf(Keys));
        Assert.IsNull(error);
        Assert.IsEmpty(keys);
        Assert.IsTrue(_app.Workbench.SetKeys("file.new", [Shortcut.Parse("alt+9")]), _app.Screen);
        Assert.IsNull(KeybindingsFile.Load(_app.PathOf(Keys)).Error);
        _app.Press("alt+9");
        Assert.HasCount(2, _app.Workbench.Editors.Active.Tabs);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void Keybindings_are_written_while_another_program_reads_the_file()
    {
        _app = new TestApp();
        _app.Workbench.OpenKeybindings();
        var path = _app.PathOf(Keys);
        using var opened = new ManualResetEventSlim();
        // Virus scanners open every new file for reading, which blocks File.OpenWrite and File.Move on Windows.
        var reader = Task.Run(() =>
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            opened.Set();
            Thread.Sleep(40);
        });
        opened.Wait();
        Assert.IsTrue(_app.Workbench.SetKeys("file.new", [Shortcut.Parse("alt+9")]), _app.Screen);
        reader.Wait();
        _app.Press("alt+9");
        Assert.HasCount(2, _app.Workbench.Editors.Active.Tabs);
    }

    [TestMethod]
    public void Menus_show_the_keys_of_the_user()
    {
        var app = With("""{ "file.save": ["ctrl+shift+1", "alt+9"], "file.new": "ctrl+shift+2" }""");
        app.Press("alt+f");
        Assert.Contains("Alt+9", app.Screen);
        Assert.Contains("Ctrl+Shift+2", app.Screen);
    }

    [TestMethod]
    public void One_command_after_the_other_can_get_new_keys()
    {
        const string before = """
            {
              // Not mine
              "file.new": "alt+8", // new
              "tab.close": ["alt+7"]
            }

            """;
        var app = With(before);
        Assert.IsTrue(app.Workbench.SetKeys("tab.close", [Shortcut.Parse("Ctrl+K q"), Shortcut.Parse("alt+shift+x")]));
        Assert.AreEqual(before.Replace("""["alt+7"]""", """["ctrl+k q","shift+alt+x"]"""), app.Read(Keys));
        app.Press("alt+8");
        Assert.IsNotNull(app.Workbench.ActiveTab);
        app.Press("ctrl+k", "q");
        Assert.IsNull(app.Workbench.ActiveTab);

        app.Workbench.SetKeys("tab.close", app.Workbench.Commands["tab.close"].DefaultKeys);
        app.Workbench.SetKeys("file.new", null);
        Assert.IsEmpty(KeybindingsFile.Load(app.PathOf(Keys)).Keys);
        Assert.Contains("// Not mine", app.Read(Keys));
        app.Press("ctrl+n");
        Assert.IsNotNull(app.Workbench.ActiveTab);
        app.Press("ctrl+w");
        Assert.IsNull(app.Workbench.ActiveTab);

        app.Workbench.SetKeys("file.new", []);
        app.Press("ctrl+n");
        Assert.IsNull(app.Workbench.ActiveTab);
    }

    [TestMethod]
    [DataRow("/* { \"file.new\": \"alt+8\" } */ { }", "/* { \"file.new\": \"alt+8\" } */ {\n  \"file.new\": \"alt+9\"\n}")]
    [DataRow("// {\n{ \"file.new\": \"\" }", "// {\n{ \"file.new\": \"alt+9\" }")]
    public void Braces_in_a_comment_at_the_start_are_left_alone(string before, string after)
    {
        var app = With(before);
        Assert.IsTrue(app.Workbench.SetKeys("file.new", [Shortcut.Parse("alt+9")]), app.Screen);
        Assert.AreEqual(after, app.Read(Keys));
        app.Press("alt+9");
        Assert.IsNotNull(app.Workbench.ActiveTab);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" \t\r\n")]
    public void An_empty_file_is_one_without_keys(string empty)
    {
        var app = With(empty);
        Assert.DoesNotContain("keybindings.json", app.Screen);
        Assert.IsTrue(app.Workbench.SetKeys("file.new", [Shortcut.Parse("alt+9")]), app.Screen);
        app.Press("alt+9");
        Assert.IsNotNull(app.Workbench.ActiveTab);
    }

    [TestMethod]
    public void A_broken_file_is_not_overwritten()
    {
        var app = With("{ \"file.new\": ");
        Assert.IsFalse(app.Workbench.SetKeys("file.new", [Shortcut.Parse("alt+9")]));
        app.Tick();
        Assert.Contains("keybindings.json に書けません", app.Screen);
        Assert.AreEqual("{ \"file.new\": ", app.Read(Keys));
    }

    [TestMethod]
    [DataRow("""{ "a": "x", "b": "y" }""", "a", """{  "b": "y" }""")]
    [DataRow("""{ "a": "x" /* , */ , "b": "y" }""", "a", """{  /* , */  "b": "y" }""")]
    [DataRow("{\n  \"a\": \"x\", // one\n  \"b\": \"y\"\n}", "a", "{\n   // one\n  \"b\": \"y\"\n}")]
    [DataRow("{\r\n  \"a\": \"x\",\r\n  \"b\": \"y\"\r\n}", "b", "{\r\n  \"a\": \"x\",\r\n}")]
    [DataRow("""{ "a": "x", "a": ["y", "z"] }""", "a", "{   }")]
    [DataRow("""{ "a": "x" }""", "c", """{ "a": "x" }""")]
    public void Only_what_belongs_to_the_command_goes(string json, string command, string expected)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json);
            var before = KeybindingsFile.Load(path).Keys;
            Assert.IsNull(KeybindingsFile.Write(path, command, null));
            var (after, error) = KeybindingsFile.Load(path);
            Assert.IsNull(error);
            before.Remove(command);
            Assert.AreSequenceEqual(before.Keys.Order(), after.Keys.Order());
            Assert.AreEqual(expected, File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void The_old_list_becomes_the_new_form_when_a_key_changes()
    {
        var app = With("""[{ "key": "alt+8", "command": "file.new" }, { "key": "alt+7", "command": "file.new" }]""");
        app.Workbench.SetKeys("file.save", [Shortcut.Parse("alt+\\")]);
        using var written = JsonDocument.Parse(app.Read(Keys));
        Assert.AreEqual("""["alt+8","alt+7"]""", written.RootElement.GetProperty("file.new").GetRawText());
        Assert.AreEqual("alt+\\", written.RootElement.GetProperty("file.save").GetString());
    }

    [TestMethod]
    public void The_table_tells_who_else_has_a_key()
    {
        _app = new TestApp();
        string[] Rivals(string id, string keys) => [.. _app.Workbench.Commands.RivalsOf(id, Shortcut.Parse(keys)).Select(command => command.Id).Order()];
        Assert.AreSequenceEqual((string[])["file.save"], Rivals("file.new", "ctrl+s"));
        Assert.AreSequenceEqual((string[])["command.palette"], Rivals("file.new", "f1"));
        Assert.IsEmpty(Rivals("file.new", "alt+="));
        Assert.Contains("sidebar.explorer", Rivals("file.new", "ctrl+k"));
    }
}
