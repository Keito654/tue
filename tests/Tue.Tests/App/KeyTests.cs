using Tue.App;
using Tue.Explorer;
using Tue.Search;
using Tue.Terminals;
using XenoAtom.Terminal;

namespace Tue.Tests.App;

[TestClass]
public class KeyTests
{
    static readonly string[] Keys =
    [
        .. "abcdefghijklmnopqrstuvwxyz0123456789`-=[]\\;',./".Select(c => c.ToString()),
        "enter", "tab", "escape", "backspace", "space", "up", "down", "left", "right", "home", "end", "pageup", "pagedown", "insert", "delete",
        .. Enumerable.Range(1, 12).Select(i => $"f{i}"),
    ];

    const string NothingToGoBackTo = "戻る場所がありません";

    /// <summary>Every key with every modifier. Each has a command, and pressing the key must run it.</summary>
    [TestMethod]
    [DataRow(KeyEncoding.Vt)]
    [DataRow(KeyEncoding.Kitty)]
    public void The_keys_that_a_terminal_sends_all_arrive_under_their_names(object encoding)
    {
        var terminal = (KeyEncoding)encoding;
        using var app = new TestApp(terminal, ("a.txt", ""));
        app.Open("a.txt");
        var ran = new List<string>();
        var strokes = (from key in Keys
                       from modifiers in Enumerable.Range(0, 16)
                       let stroke = new Stroke(key, (TerminalModifiers)modifiers)
                       // This one belongs to the debug overlay of the framework.
                       where stroke is not { Key: "f12", Ctrl: true, Shift: true, Alt: true }
                       select stroke).ToArray();
        foreach (var stroke in strokes) app.Workbench.Commands.Add($"test {stroke}", "", null, Scope.Global, () => ran.Add(stroke.ToString()));
        Assert.IsEmpty(app.Workbench.Commands.Load(strokes.ToDictionary(stroke => $"test {stroke}", stroke => (string[])[stroke.ToString()])));
        var wrong = new List<string>();
        foreach (var stroke in strokes)
        {
            // The kitty protocol has the Command key, but most terminals keep it to themselves. So it never counts as sent.
            var isSent = stroke.IsSentBy(terminal) || (terminal == KeyEncoding.Kitty && stroke is { Cmd: true, Key: [_] or "enter" or "tab" or "space" or "escape" or "backspace" });
            if (!isSent && terminal == KeyEncoding.Vt) continue;
            ran.Clear();
            app.Press(stroke.ToString());
            if (ran.SequenceEqual([stroke.ToString()]) != isSent) wrong.Add($"{stroke}: {string.Join(", ", ran)}");
        }
        Assert.IsEmpty(wrong, string.Join('\n', wrong));
        Assert.AreEqual("", app.Text);
    }

    [TestMethod]
    [DataRow("\e[123;6u", "ctrl+shift+[")]
    [DataRow("\e[91;6u", "ctrl+shift+[")]
    [DataRow("\e[124;6u", "ctrl+shift+\\")]
    [DataRow("\e[126;6u", "ctrl+shift+`")]
    [DataRow("\e[63;6u", "ctrl+shift+/")]
    [DataRow("\e[43;6u", "ctrl+shift+=")]
    [DataRow("\e[80;6u", "ctrl+shift+p")]
    [DataRow("\e[70;4u", "shift+alt+f")]
    [DataRow("\e[64;5u", "ctrl+`")]
    public void Terminals_may_report_the_shifted_symbol(string bytes, string key)
    {
        using var app = new TestApp(KeyEncoding.Kitty);
        var ran = false;
        app.Workbench.Commands.Add("test", "", null, Scope.Global, () => ran = true);
        app.Workbench.Commands.Load(new Dictionary<string, string[]> { ["test"] = [key] });
        app.Type(bytes);
        Assert.IsTrue(ran);
    }

    [TestMethod]
    [DataRow("ctrl+?", "ctrl+shift+/")]
    [DataRow("Ctrl++", "ctrl+shift+=")]
    [DataRow("alt+shift+F", "shift+alt+f")]
    [DataRow("esc", "escape")]
    [DataRow("shift+cmd+PgDn", "shift+cmd+pagedown")]
    [DataRow("ctrl+k   ctrl+C", "ctrl+k ctrl+c")]
    public void A_key_can_be_written_in_several_ways(string text, string name) => Assert.AreEqual(name, Shortcut.Parse(text).ToString());

    [TestMethod]
    public void Shift_and_Alt_are_not_Alt_alone()
    {
        using var app = new TestApp(("a.zz", "text"));
        app.Open("a.zz");
        app.Press("shift+alt+f");
        Assert.DoesNotContain("名前を付けて保存", app.Screen);
        Assert.Contains("使える言語サーバーがありません", app.Screen);
        app.Press("alt+f");
        Assert.Contains("名前を付けて保存", app.Screen);
    }

    [TestMethod]
    public void Ctrl_and_Shift_are_not_Ctrl_alone_where_the_terminal_can_tell()
    {
        using var app = new TestApp(KeyEncoding.Kitty, ("a.txt", "one\ntwo\nthree"));
        app.Open("a.txt");
        app.Press("ctrl+shift+k");
        Assert.AreEqual("two\nthree", app.Text);
        app.Press("ctrl+shift+e");
        Assert.IsInstanceOfType<ExplorerPanel>(app.Workbench.Sidebar.Current);
        app.Press("ctrl+shift+f");
        Assert.IsInstanceOfType<SearchPanel>(app.Workbench.Sidebar.Current);
        app.Press("ctrl+shift+p");
        Assert.Contains("│ > ", app.Screen);
    }

    [TestMethod]
    [DataRow("ctrl+i", "    one")]
    [DataRow("ctrl+m", "\none")]
    [DataRow("ctrl+h", "one")]
    public void Keys_that_a_traditional_terminal_sends_like_others_do_the_work_of_those(string key, string expected)
    {
        using var app = new TestApp(("a.txt", "one"));
        app.Open("a.txt");
        app.Press(key);
        Assert.AreEqual(expected, app.Text);
        app.Type("Z\b");
        Assert.AreEqual(expected, app.Text);
    }

    [TestMethod]
    [DataRow("ctrl+m")]
    [DataRow("ctrl+shift+i")]
    [DataRow("ctrl+shift+m")]
    public void They_do_not_with_the_kitty_protocol(string key)
    {
        using var app = new TestApp(KeyEncoding.Kitty, ("a.txt", "one"));
        app.Open("a.txt");
        app.Press(key);
        Assert.AreEqual("one", app.Text);
    }

    [TestMethod]
    public void Ctrl_h_replaces_with_the_kitty_protocol()
    {
        using var app = new TestApp(KeyEncoding.Kitty, ("a.txt", "one"));
        app.Open("a.txt");
        app.Press("right", "ctrl+h");
        Assert.Contains(" 置換 ", app.Screen);
        Assert.AreEqual("one", app.Text);
    }

    [TestMethod]
    public void The_second_of_two_keys_may_look_like_another_one()
    {
        using var app = new TestApp(("a.zz", "text"));
        app.Open("a.zz");
        // Ctrl+I arrives as Tab.
        app.Press("ctrl+k ctrl+i");
        Assert.Contains("使える言語サーバーがありません", app.Screen);
        Assert.AreEqual("text", app.Text);
        // Ctrl+C alone would copy.
        app.Workbench.Copy("clip");
        app.Press("ctrl+k ctrl+c");
        Assert.AreEqual("clip", app.Workbench.Copied);
        // CapsLock.
        app.Press("ctrl+k", "shift+e");
        Assert.IsInstanceOfType<ExplorerPanel>(app.Workbench.Sidebar.Current);
    }

    [TestMethod]
    [DataRow("z", "Ctrl+K Z")]
    [DataRow("delete", "Ctrl+K Delete")]
    [DataRow("ctrl+/", "Ctrl+K Ctrl+/")]
    [DataRow("ctrl+r", "Ctrl+K Ctrl+R")]
    [DataRow("alt+z", "Ctrl+K Alt+Z")]
    public void A_second_key_without_a_command_does_nothing(string key, string shown)
    {
        using var app = new TestApp(("a.cs", "one"));
        app.Open("a.cs");
        app.Press("ctrl+k", key);
        Assert.Contains($"{shown} は割り当てられていません", app.Screen);
        Assert.DoesNotContain("置換", app.Screen);
        Assert.AreEqual("one", app.Text);
        app.Press("z", "ctrl+/");
        Assert.AreEqual("// zone", app.Text);
        app.Press("ctrl+f", "ctrl+k", "z", "x");
        Assert.Contains("0/0", app.Screen);
        app.Press("ctrl+a", "ctrl+c");
        Assert.AreEqual("x", app.Workbench.Copied);
    }

    [TestMethod]
    [DataRow("日本", "日本")]
    [DataRow("日", "日")]
    [DataRow("zebra", "zebra", DisplayName = "letters that come together from an input method")]
    [DataRow("zebra\r", "zebra\n")]
    [DataRow("\e[200~e\e[201~", "e", DisplayName = "a paste")]
    public void Text_does_not_count_as_the_second_key(string typed, string expected)
    {
        using var app = new TestApp(("a.txt", ""));
        app.Open("a.txt");
        app.Press("ctrl+k");
        app.Type(typed);
        Assert.AreEqual(expected, app.Text);
        Assert.DoesNotContain("次のキーを待っています", app.Screen);
        app.Press("f");
        Assert.AreEqual(expected + "f", app.Text);
    }

    [TestMethod]
    public void Command_works_like_Ctrl_in_shortcuts_and_fields()
    {
        using var app = new TestApp(KeyEncoding.Kitty, ("a.cs", "one\ntwo"));
        app.Open("a.cs");
        app.Press("cmd+k cmd+c");
        Assert.AreEqual("// one\ntwo", app.Text);
        app.Press("cmd+z", "cmd+f");
        app.Type("two");
        app.Press("cmd+a", "cmd+c", "cmd+v", "cmd+v");
        Assert.Contains("twotwo", app.Screen);
        Assert.AreEqual("one\ntwo", app.Text);
        app.Press("escape", "shift+cmd+p");
        Assert.Contains("│ > ", app.Screen);
    }

    [TestMethod]
    public void The_same_key_depends_on_where_the_focus_is()
    {
        using var app = new TestApp(("a.txt", "Ab ab"), ("b.txt", ""), (".settings/settings.json", """{ "terminal": { "shell": "/bin/sh", "args": ["-c", "stty raw -echo; exec cat -vet"] } }"""));
        app.Open("a.txt");
        app.Open("b.txt");
        app.Press("ctrl+pagedown");
        Assert.AreEqual("a.txt", app.Workbench.ActiveTab!.Title);
        // Alt+C belongs to the options of the find bar, and means nothing elsewhere.
        app.Press("ctrl+f");
        app.Type("ab");
        Assert.Contains("1/2", app.Screen);
        app.Press("alt+c");
        Assert.Contains("1/1", app.Screen);
        app.Press("escape", "alt+c");
        Assert.DoesNotContain("1/", app.Screen);
        Assert.AreEqual("Ab ab", app.Text);
        if (OperatingSystem.IsWindows()) return;

        app.Press("ctrl+k t", "ctrl+t", "ctrl+k t");
        app.WaitFor(() => app.Screen.Contains("[>2]"), "the second terminal");
        var second = app.Workbench.Focused;
        app.Press("ctrl+pagedown");
        Assert.IsInstanceOfType<TerminalPane>(app.Workbench.Focused);
        Assert.AreNotSame(second, app.Workbench.Focused);
        Assert.AreEqual("a.txt", app.Workbench.ActiveTab!.Title);
        app.Press("ctrl+j");
        Assert.IsFalse(app.Workbench.IsBottomPanelVisible);
        app.Workbench.Commands["terminal.newInEditor"].Run();
        app.Tick();
        app.Press("ctrl+pageup");
        Assert.AreSame(app.Editor, app.Workbench.Focused);
    }

    [TestMethod]
    public void The_find_bar_has_keys_of_its_own()
    {
        using var app = new TestApp(KeyEncoding.Kitty, ("a.txt", "axb a.b"));
        app.Open("a.txt");
        app.Press("ctrl+h");
        app.Type("a.b");
        Assert.Contains("1/1", app.Screen);
        app.Press("alt+r");
        Assert.Contains("2/2", app.Screen);
        app.Press("tab");
        app.Type("Z");
        app.Press("ctrl+shift+1");
        Assert.AreEqual("axb Z", app.Text);
        app.Press("ctrl+alt+enter");
        Assert.AreEqual("Z Z", app.Text);
        app.Press("escape", "ctrl+z", "ctrl+shift+1");
        Assert.AreEqual("axb Z", app.Text);
    }

    [TestMethod]
    [DataRow(KeyEncoding.Vt, "one\ntwo", true)]
    [DataRow(KeyEncoding.Windows, "one\n\ntwo", false)]
    [DataRow(KeyEncoding.Kitty, "\none\ntwo", false)]
    public void A_line_feed_is_Ctrl_J_or_Ctrl_Enter_or_Enter(object encoding, string text, bool showsPanel)
    {
        using var app = new TestApp((KeyEncoding)encoding, ("a.txt", "one\ntwo"), (".settings/settings.json", """{ "terminal": { "shell": "/no/such/shell" } }"""));
        app.Open("a.txt");
        app.Type("\n");
        Assert.AreEqual(text, app.Text);
        app.WaitFor(() => app.Screen.Contains("シェルが見つかりません") == showsPanel, "the panel");
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void A_shell_keeps_every_key_that_it_can_have_a_use_for()
    {
        using var app = new TestApp(KeyEncoding.Kitty, (".settings/settings.json", """{ "terminal": { "shell": "/bin/sh", "args": ["-c", "stty raw -echo; printf 'ready>'; exec cat -vet"] } }"""));
        app.Press("ctrl+`");
        app.WaitFor(() => app.Screen.Contains("ready>"), "the program");
        app.Press("ctrl+k", "ctrl+r", "ctrl+h", "ctrl+p", "ctrl+w", "ctrl+6", "alt+f", "alt+.");
        app.WaitFor(() => app.Screen.Contains("ready>^K^R^H^P^W^^^[f^[."), "the keys");
        app.Press("ctrl+shift+f");
        Assert.IsInstanceOfType<SearchPanel>(app.Workbench.Sidebar.Current);
        Assert.IsNotInstanceOfType<TerminalPane>(app.Workbench.Focused);
        app.Press("ctrl+`");
        Assert.IsInstanceOfType<TerminalPane>(app.Workbench.Focused);
        app.Workbench.Copy("clip");
        app.Press("ctrl+shift+v");
        app.WaitFor(() => app.Screen.Contains("^[.clip"), "the text from the clipboard");
    }

    [TestMethod]
    [DataRow(KeyEncoding.Vt, "Ctrl+K Shift+S", "F1", "Ctrl+K E")]
    [DataRow(KeyEncoding.Kitty, "Ctrl+Shift+S", "Ctrl+Shift+P", "Ctrl+Shift+E")]
    [DataRow(KeyEncoding.Windows, "Ctrl+K Shift+S", "F1", "Ctrl+K E")]
    public void The_screen_shows_keys_that_the_terminal_sends(object encoding, string saveAs, string palette, string explorer)
    {
        using var app = new TestApp((KeyEncoding)encoding);
        Assert.Contains($"{palette} ", app.Screen);
        app.Press("alt+f");
        Assert.Contains(saveAs, app.Screen);
        app.Press("escape", palette);
        app.Type("sidebar.explorer");
        Assert.Contains(explorer, app.Screen);
    }

    [TestMethod]
    [DataRow(true, "ctrl+-", 4)]
    [DataRow(false, "ctrl+alt+-", 7)]
    public void MacOS_has_a_few_keys_of_its_own(bool isMac, string back, int columnAfterAltLeft)
    {
        using var app = new TestApp(KeyEncoding.Kitty, isMac, 100, 30, _ => { }, ("a.txt", "one two"));
        app.Open("a.txt");
        // This key moves by words on macOS, and goes back on the others.
        app.Press("end", "alt+left");
        Assert.AreEqual(columnAfterAltLeft, app.Editor.Caret.Column);
        Assert.AreEqual(!isMac, app.Screen.Contains(NothingToGoBackTo));
        app.Press(back);
        Assert.Contains(NothingToGoBackTo, app.Screen);
    }

    /// <summary>Ghostty sends these bytes for Command with Right and for Command with Backspace.</summary>
    [TestMethod]
    public void Ctrl_E_and_Ctrl_U_edit_the_line_on_macOS()
    {
        using var app = new TestApp(KeyEncoding.Vt, isMac: true, 100, 30, _ => { }, ("a.txt", "one two\nthree"));
        app.Open("a.txt");
        app.Type("\x05");
        app.Type("!");
        Assert.AreEqual("one two!\nthree", app.Text);
        app.Press("left");
        app.Type("\x15");
        Assert.AreEqual("!\nthree", app.Text);
        app.Press("down", "home");
        app.Type("\x15");
        Assert.AreEqual("!three", app.Text);
        app.Press("ctrl+z");
        Assert.AreEqual("!\nthree", app.Text);
        app.Press("ctrl+z", "ctrl+f");
        app.Type("one two");
        app.Press("home");
        app.Type("\x05");
        app.Type("!");
        app.Press("left");
        app.Type("\x15");
        app.Press("ctrl+a", "ctrl+c");
        Assert.AreEqual("!", app.Workbench.Copied);
        Assert.AreEqual("one two!\nthree", app.Text);
    }

    [TestMethod]
    [DataRow(true, "ctrl+k shift+u")]
    [DataRow(false, "ctrl+k shift+u")]
    [DataRow(false, "ctrl+u")]
    public void The_last_move_of_the_caret_can_be_undone_from_every_terminal(bool isMac, string key)
    {
        using var app = new TestApp(KeyEncoding.Vt, isMac, 100, 30, _ => { }, ("a.txt", "one two"));
        app.Open("a.txt");
        app.Press("end", key);
        Assert.AreEqual(0, app.Editor.Caret.Column);
        Assert.AreEqual("one two", app.Text);
    }

    [TestMethod]
    public void Option_with_an_arrow_moves_by_words_on_macOS()
    {
        using var app = new TestApp(KeyEncoding.Vt, isMac: true, 100, 30, _ => { }, ("a.txt", "one two"));
        app.Open("a.txt");
        app.Type("\ef");
        Assert.AreEqual(3, app.Editor.Caret.Column);
        app.Press("end");
        app.Type("\eb");
        Assert.AreEqual(4, app.Editor.Caret.Column);
        app.Press("ctrl+f");
        app.Type("x yz");
        app.Type("\eb");
        app.Type("w");
        Assert.Contains("x wyz", app.Screen);
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void A_shell_gets_Option_with_an_arrow_as_the_terminal_sent_it()
    {
        using var app = new TestApp(KeyEncoding.Vt, isMac: true, 100, 30, _ => { }, (".settings/settings.json", """{ "terminal": { "shell": "/bin/sh", "args": ["-c", "stty raw -echo; printf 'ready>'; exec cat -vet"] } }"""));
        app.Press("ctrl+t");
        app.WaitFor(() => app.Screen.Contains("ready>"), "the program");
        app.Type("\ef");
        app.Type("\eb");
        app.WaitFor(() => app.Screen.Contains("ready>^[f^[b"), "the keys");
    }

    [TestMethod]
    public void Nothing_runs_behind_a_dialog()
    {
        using var app = new TestApp(KeyEncoding.Kitty, ("a.txt", "one"));
        app.Open("a.txt");
        app.Press("ctrl+g");
        app.Press("ctrl+shift+e", "ctrl+w");
        Assert.IsNotInstanceOfType<ExplorerPanel>(app.Workbench.Focused?.Parent);
        app.Press("escape");
        Assert.AreEqual("one", app.Text);
    }

    [TestMethod]
    public void Commands_work_when_nothing_is_open()
    {
        using var app = new TestApp();
        if (app.Workbench.Sidebar.IsVisible) app.Press("ctrl+b");
        app.Press("ctrl+k", "f");
        Assert.IsInstanceOfType<SearchPanel>(app.Workbench.Sidebar.Current);
        app.Press("ctrl+b", "ctrl+n");
        app.Type("x");
        Assert.AreEqual("x", app.Text);
    }
}
