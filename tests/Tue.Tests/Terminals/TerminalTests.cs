using System.Diagnostics;
using System.Text.Json;
using Tue.App;
using Tue.Editing;
using Tue.Terminals;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Tests.Terminals;

[TestClass]
[OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
public class TerminalTests
{
    TestApp _app = null!;

    void Start(string? script = null, string settings = "")
    {
        var locale = OperatingSystem.IsMacOS() ? "en_US.UTF-8" : "C.UTF-8";
        script ??= $"export PS1='> ' BASH_SILENCE_DEPRECATION_WARNING=1 LC_ALL={locale}; exec /bin/bash --norc --noprofile";
        _app = new TestApp((".settings/settings.json", $$"""{ "terminal": { "shell": "/bin/bash", "args": ["-c", {{JsonSerializer.Serialize(script)}}]{{settings}} } }"""));
        _app.Press("ctrl+t");
        if (script.EndsWith("noprofile")) WaitFor("│ >");
    }

    void StartKeyViewer(string modes = "") => Start($"stty raw -echo; printf '{modes}ready>'; exec cat -vet");

    [TestCleanup]
    public void Quit()
    {
        _app.Workbench.Quit();
        _app.Dispose();
    }

    string Screen => string.Concat(_app.Screen.Split('\n').Select(line => line.TrimEnd(' ', '│') + "\n"));

    void WaitFor(string text) => _app.WaitFor(() => Screen.Contains(text), $"\"{text}\"");

    void Run(string command) => _app.Type(command + "\r");

    static bool IsRunning(string file)
    {
        var id = File.Exists(file) ? File.ReadAllText(file).Trim() : "";
        return id.Length > 0 && Process.Start(new ProcessStartInfo("/bin/kill", ["-0", id]) { RedirectStandardError = true })! is var kill && Wait(kill) == 0;

        static int Wait(Process process) { process.WaitForExit(); return process.ExitCode; }
    }

    [TestMethod]
    public void Ctrl_t_opens_a_shell_in_the_folder_and_exit_closes_the_panel()
    {
        Start();
        Run("basename \"$PWD\"");
        WaitFor(Path.GetFileName(_app.Root) + "\n");
        Assert.IsTrue(_app.Workbench.IsBottomPanelVisible);
        _app.Type("exit\r");
        _app.WaitFor(() => !_app.Workbench.IsBottomPanelVisible, "the panel to close");
        Assert.IsInstanceOfType<Tue.App.Welcome>(_app.Workbench.Focused);
    }

    [TestMethod]
    public void Hiding_the_panel_keeps_the_program_running()
    {
        Start();
        _app.Type("x=abc");
        _app.Press("ctrl+t");
        Assert.IsFalse(_app.Workbench.IsBottomPanelVisible);
        _app.Press("ctrl+t");
        Run("; echo $x$x");
        WaitFor("abcabc");
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void Whatever_changes_next_to_a_terminal_leaves_the_text_around_whole(int count)
    {
        Start("printf 'ready>'; exec cat");
        WaitFor("ready>");
        _app.Write("a.txt", string.Concat(Enumerable.Repeat("日本語日本語日本語日本語日本語日本語日本語日本語日本語\n", 40)));
        _app.Open("a.txt");
        WaitFor("│  a.txt"); // The explorer finds the new file a little later.
        _app.Workbench.Commands["tab.splitRight"].Run();
        _app.Press("ctrl+t");
        var (x, y) = _app.Find(" + ");
        if (count == 2) _app.ClickLikeATerminal(x + 1, y);
        _app.WaitFor(() => Screen.Contains($"[>{count}]") && Screen.Contains("ready>"), "the terminal");
        var pane = _app.Workbench.Focused!.Bounds;
        string[] Around() => [.. _app.Screen.Split('\n').Where((_, row) => row <= pane.Y - 1)];
        _app.Point(x + 1, y);
        var whole = Around();
        Assert.Contains("ターミナル", whole[^2]);
        _app.ClickLikeATerminal(pane.X + 20, pane.Y + 1);
        CollectionAssert.AreEqual(whole, Around(), string.Join('\n', Around()));

        _app.Workbench.Focus(_app.Workbench.ActiveTab!.View);
        _app.Tick();
        whole = Around();
        _app.Type($"\e[<64;{pane.X + 21};{pane.Y + 2}M" + "\e[B");
        CollectionAssert.AreEqual(whole, Around(), string.Join('\n', Around()));
    }

    [TestMethod]
    public void The_panel_holds_several_terminals()
    {
        Start();
        Run("echo first");
        WaitFor("first\n");
        _app.ClickOn("+  ⋮");
        WaitFor("[>2]");
        Assert.DoesNotContain("echo first", Screen);
        _app.Driver.SendRaw("\e[5;3~"); // Alt+PageUp
        WaitFor("echo first");
        _app.Driver.SendRaw("\e[6;3~");
        _app.WaitFor(() => !Screen.Contains("echo first"), "the second terminal");
        Run("exit");
        _app.WaitFor(() => !Screen.Contains("2]"), "the second tab to close");
        WaitFor("echo first");
        Run("echo focus is here");
        WaitFor("focus is here\n");
    }

    [TestMethod]
    public void Terminals_have_numbers_at_the_left()
    {
        Start("printf 'ready>'; exec cat");
        WaitFor("[>1]│ ready>");
        _app.Workbench.Commands["terminal.new"].Run();
        WaitFor("[ 1]│ ready>");
        Assert.Contains("[>2]", Screen);
        Assert.Contains("────┬───", Screen);
        Assert.Contains("┴────┴───", Screen);
        _app.ClickOn("[ 1]");
        Assert.Contains("[>1]", Screen);
        var (x, y) = _app.Find("[ 2]");
        _app.Driver.Click(x, y, XenoAtom.Terminal.TerminalMouseButton.Middle);
        _app.Tick();
        Assert.Contains("[>1]", Screen);
        Assert.DoesNotContain("[ 2]", Screen);
        Assert.IsTrue(_app.Workbench.IsBottomPanelVisible);
    }

    [TestMethod]
    [DataRow("日本語\u007f\u007f𠮟👍\u007f")]
    [DataRow("\u007f\u007f\u007f")]
    [DataRow("\u007f語")]
    [DataRow("ﾊﾞﾅﾅ\u007f\u007f\r")]
    [DataRow("日\u0015本\u007f\t語\u0003")]
    [DataRow("\u0015日\u0015\u007f本")]
    [DataRow("\u007f\u0015日")]
    [DataRow("日\e[A本\u007f\e[3~語")]
    [DataRow("a\u001c\u007fb\u0000\u007f")]
    public void Keys_that_arrive_together_reach_the_program_in_their_order(string keys)
    {
        Start("stty raw -echo; : > out.txt; printf 'ready>'; exec cat > out.txt");
        WaitFor("ready>");
        _app.Type(keys + "終");
        _app.WaitFor(() => _app.Read("out.txt").Contains('終'), "the keys");
        Assert.AreEqual(keys + "終", _app.Read("out.txt"));
    }

    [TestMethod]
    public void The_shortcut_for_a_new_terminal_types_nothing_into_it()
    {
        _app = new TestApp((".settings/settings.json", """{ "terminal": { "shell": "/bin/sh", "args": ["-c", "stty raw -echo; printf 'ready>'; exec cat -vet"] } }"""));
        _app.Press("ctrl+k t");
        WaitFor("ready>");
        _app.Type("x");
        WaitFor("ready>x");
        _app.Workbench.Commands["terminal.close"].Run();
        _app.Tick();
        _app.Driver.SendRaw("\u000bt"); // Both strokes in one read.
        WaitFor("ready>");
        _app.Type("y");
        WaitFor("ready>y");
    }

    [TestMethod]
    public void A_shell_starts_in_a_pane_of_80_by_24()
    {
        _app = new TestApp(115, 30, (".settings/settings.json", """{ "terminal": { "shell": "/bin/sh", "args": ["-c", "stty size; exec cat"] } }"""));
        _app.Workbench.Commands["terminal.newInEditor"].Run();
        WaitFor("24 80");
    }

    [TestMethod]
    public void A_terminal_closed_at_once_starts_nothing()
    {
        _app = new TestApp((".settings/settings.json", """{ "terminal": { "shell": "/bin/sh", "args": ["-c", "touch started; exec cat"] } }"""));
        _app.Workbench.ShowBottomPanel(true);
        _app.Workbench.Commands["terminal.close"].Run();
        _app.Tick();
        Thread.Sleep(300);
        Assert.IsFalse(File.Exists(_app.PathOf("started")));
    }

    [TestMethod]
    public void A_background_job_does_not_keep_the_terminal_open()
    {
        Start();
        Run("sleep 3 & exit");
        _app.WaitFor(() => !_app.Workbench.IsBottomPanelVisible, "the panel to close");
    }

    [TestMethod]
    public void A_running_program_moves_between_the_panel_and_a_tab()
    {
        Start();
        _app.Type("x=still; ");
        void Choose(string entry)
        {
            var (x, y) = _app.Find("> x=still;");
            _app.Driver.Click(x, y, XenoAtom.Terminal.TerminalMouseButton.Right);
            _app.Tick();
            _app.ClickOn(entry);
        }
        WaitFor("> x=still;");
        Choose("エディタの横へ移す");
        Assert.IsFalse(_app.Workbench.IsBottomPanelVisible);
        Assert.IsInstanceOfType<TerminalTab>(_app.Workbench.ActiveTab);
        WaitFor("> x=still;");
        Choose("下のパネルへ移す");
        Assert.IsTrue(_app.Workbench.IsBottomPanelVisible);
        Assert.IsNull(_app.Workbench.ActiveTab);
        Run("echo $x running");
        WaitFor("still running\n");
    }

    [TestMethod]
    public void A_terminal_opened_from_the_menu_takes_the_typing()
    {
        _app = new TestApp(("a.txt", "code\n"), (".settings/settings.json", """{ "terminal": { "shell": "/bin/sh", "args": ["-c", "printf 'ready>'; exec cat"] } }"""));
        _app.Open("a.txt");
        _app.ClickOn("表示(V)");
        _app.ClickOn("ターミナルの切り替え");
        WaitFor("ready>");
        _app.Type("日本語");
        WaitFor("ready>日本語");
        Assert.AreEqual("code\n", _app.Text);
    }

    [TestMethod]
    public void Leaving_a_menu_returns_to_where_the_user_was()
    {
        Start("printf 'ready>'; exec cat");
        WaitFor("ready>");
        _app.ClickOn("ファイル(F)");
        _app.Press("escape");
        _app.Type("日本語");
        WaitFor("ready>日本語");
    }

    [TestMethod]
    public void A_terminal_opens_beside_the_code()
    {
        _app = new TestApp((".settings/settings.json", """{ "terminal": { "shell": "/bin/sh" } }"""), ("a.txt", "code\n"));
        _app.Open("a.txt");
        _app.Workbench.Post(() => _app.Workbench.Commands["terminal.splitInEditor"].Run());
        WaitFor("sh ✕");
        Assert.HasCount(2, _app.Workbench.Editors.Groups);
        Assert.IsTrue(Screen.Contains("code"));
        Run("exit");
        _app.WaitFor(() => _app.Workbench.Editors.Groups.Count == 1, "the split to close");
        Assert.AreSame(_app.Editor, _app.Workbench.Focused);
    }

    [TestMethod]
    public void Closing_a_tab_ends_its_program()
    {
        Start();
        Run("sleep 1000 & echo $! > pid; fg");
        _app.WaitFor(() => IsRunning(_app.PathOf("pid")), "the program to start");
        var (x, y) = _app.Find("+  ⋮");
        _app.Driver.Click(x + 3, y);
        _app.Tick();
        _app.ClickOn("ターミナルを閉じる");
        _app.WaitFor(() => !IsRunning(_app.PathOf("pid")), "the program to end");
    }

    [TestMethod]
    public void A_shell_that_cannot_start_tells_why()
    {
        _app = new TestApp((".settings/settings.json", """{ "terminal": { "shell": "/no/such/shell" } }"""));
        _app.Press("ctrl+t");
        WaitFor("シェルが見つかりません: /no/such/shell");
        Assert.IsFalse(_app.Workbench.IsBottomPanelVisible);
    }

    [TestMethod]
    public void A_shell_that_fails_at_once_shows_its_last_words()
    {
        Start("echo 設定が壊れています; exit 3");
        WaitFor("コード 3");
        WaitFor("設定が壊れています");
    }

    [TestMethod]
    [DataRow("\x0b", "^K")]
    [DataRow("\x01\x03\x04\x05\x06\x07\x08\x0c\x0e\x0f\x10", "^A^C^D^E^F^G^?^L^N^O^P")]
    [DataRow("\x12\x13\x15\x17\x18\x19\x1a\x1c\x1d\x1e", "^R^S^U^W^X^Y^Z^\\^]^^")]
    [DataRow("\0", "^@")]
    [DataRow("\x1f", "^_")]
    [DataRow("\e[13;2u", "^[^M")]
    [DataRow("\x7f", "^?")]
    [DataRow("\e[127;3u", "^[^?")]
    [DataRow("\e[127;5u", "^H")]
    [DataRow("\ef\ev\e1", "^[f^[v^[1")]
    [DataRow("\e[46;3u", "^[.")]
    [DataRow("\e", "^[")]
    [DataRow("\t\e[Z", "^I^[[Z")]
    [DataRow("\e[A\e[1;5C\e[1;4D", "^[[A^[[1;5C^[[1;4D")]
    [DataRow("\e[H\e[1;5F", "^[[H^[[1;5F")]
    [DataRow("\e[3~\e[5~\e[3;5~", "^[[3~^[[5~^[[3;5~")]
    [DataRow("\eOP\e[15~\e[24~\e[24;2~", "^[OP^[[15~^[[24~^[[24;2~")]
    public void Programs_receive_the_keys_of_an_xterm(string typed, string received)
    {
        StartKeyViewer();
        WaitFor("ready>");
        _app.Type(typed);
        WaitFor("ready>" + received);
    }

    [TestMethod]
    public void Application_cursor_mode_changes_the_arrows()
    {
        StartKeyViewer(@"\033[?1h");
        WaitFor("ready>");
        _app.Type("\e[A\e[H\e[1;5C");
        WaitFor("ready>^[OA^[OH^[[1;5C");
    }

    [TestMethod]
    public void Pasted_text_is_marked_when_the_program_asked_for_it()
    {
        StartKeyViewer(@"\033[?2004h");
        WaitFor("ready>");
        _app.Driver.SendPaste("ls\nrm");
        WaitFor("ready>^[[200~ls^Mrm^[[201~");
    }

    [TestMethod]
    [DataRow("", "clip")]
    [DataRow(", \"ctrlVPastes\": false", "^V")]
    public void Ctrl_v_pastes_unless_turned_off(string settings, string received)
    {
        Start("stty raw -echo; printf 'ready>'; exec cat -vet", settings);
        WaitFor("ready>");
        _app.Workbench.Copy("clip");
        _app.Press("ctrl+v");
        WaitFor("ready>" + received);
    }

    [TestMethod]
    public void Programs_receive_the_mouse_when_they_ask_for_it()
    {
        StartKeyViewer(@"\033[?1002h\e[?1006h");
        WaitFor("ready>");
        var (x, y) = _app.Find("ready>");
        _app.Driver.Click(x + 2, y);
        WaitFor("ready>^[[<0;3;1M^[[<0;3;1m");
        _app.Driver.Wheel(x + 2, y, 1);
        _app.Driver.Wheel(x + 2, y, -1);
        WaitFor("m^[[<64;3;1M^[[<65;3;1M");
        _app.Type("\e[<2;" + (x + 5) + ";" + (y + 1) + "M");
        WaitFor("^[[<2;5;1M");
    }

    [TestMethod]
    public void The_pointer_shows_whether_the_mouse_selects_text_or_belongs_to_the_program()
    {
        Start("stty raw -echo; printf 'ready>'; read -r -n1; printf '\\033[?1002h\\033[?1006htracked'; exec cat -vet");
        WaitFor("ready>");
        Assert.AreEqual("text", _app.PointerAt("ready>"));
        _app.Type("x");
        _app.WaitFor(() => _app.Pointer == "default", "the pointer of the program");
    }

    [TestMethod]
    public void The_wheel_moves_through_a_full_screen_program()
    {
        StartKeyViewer(@"\033[?1049h");
        WaitFor("ready>");
        var (x, y) = _app.Find("ready>");
        _app.Driver.Wheel(x, y, 1);
        WaitFor("ready>^[[A^[[A^[[A");
    }

    [TestMethod]
    public void Programs_learn_when_the_focus_leaves_and_returns()
    {
        StartKeyViewer(@"\033[?1004h");
        WaitFor("ready>");
        _app.Workbench.Focus(_app.Workbench.Editors);
        WaitFor("^[[O");
        _app.ClickOn("ready>");
        WaitFor("^[[O^[[I");
    }

    [TestMethod]
    public void Ctrl_c_copies_the_selection_and_otherwise_interrupts()
    {
        Start("printf '日本語 ﾊﾞﾅﾅ   \\n次の行\\n'; trap 'echo 割り込み' INT; while :; do sleep 0.1; done");
        WaitFor("次の行");
        var (x, y) = _app.Find("本語");
        _app.Type($"\e[<0;{x + 1};{y + 1}M\e[<32;{x + 3};{y + 2}M\e[<0;{x + 3};{y + 2}m");
        _app.Press("ctrl+c");
        Assert.AreEqual("本語 ﾊﾞﾅﾅ\n次の行", _app.Workbench.Copied);
        Assert.DoesNotContain("割り込み", Screen);
        _app.Press("ctrl+c");
        WaitFor("割り込み");
    }

    [TestMethod]
    [DataRow(0, "12 62")]
    [DataRow(3, "12 56")]
    [DataRow(1000, "12 2")]
    public void Blank_columns_stay_beside_the_text(int padding, string size)
    {
        Start("stty size > size.txt; exec cat", $", \"padding_x\": {padding}");
        _app.WaitFor(() => File.Exists(_app.PathOf("size.txt")) && _app.Read("size.txt").EndsWith('\n'), "the size");
        Assert.AreEqual(size, _app.Read("size.txt").Trim());
    }

    [TestMethod]
    public void A_changed_padding_reaches_the_program_and_the_mouse()
    {
        Start("trap 'stty size' WINCH; stty size; while :; do sleep 0.05; done");
        WaitFor("│ 12 60");
        _app.Write(".settings/settings.json", """{ "terminal": { "padding_x": 4 } }""");
        _app.Workbench.ChangeSettings();
        WaitFor("│    12 54");
        var (x, y) = _app.Find("12 54");
        _app.Type($"\e[<0;{x + 1};{y + 1}M\e[<32;{x + 5};{y + 1}M\e[<0;{x + 5};{y + 1}m");
        _app.Press("ctrl+c");
        Assert.AreEqual("12 54", _app.Workbench.Copied);
    }

    [TestMethod]
    [DataRow("background")]
    [DataRow("invert")]
    public void The_selection_shows_as_set(string style)
    {
        Start("printf 'word \\033[31mred'; sleep 100", $", \"selectionStyle\": \"{style}\"");
        WaitFor("word red");
        var (x, y) = _app.Find("word red");
        _app.Driver.DoubleClick(x + 5, y);
        _app.Tick();
        var cell = _app.Driver.Screen[x + 5, y].Style;
        Assert.IsTrue(cell.TryGetForeground(out var text) & cell.TryGetBackground(out var background));
        var (red, plain) = ((Color)Palette.Ansi[1], (Color)Palette.TerminalBackground);
        Assert.AreEqual(style == "invert" ? (plain, red) : (red, (Color)Palette.TerminalSelection), (text, background));
    }

    [TestMethod]
    public void The_right_button_offers_copy_and_paste()
    {
        Start("printf 'ready>'; exec cat");
        WaitFor("ready>");
        _app.Workbench.Copy("日本語");
        void Choose(string entry)
        {
            var (x, y) = _app.Find("ready>");
            _app.Driver.Click(x, y, XenoAtom.Terminal.TerminalMouseButton.Right);
            _app.Tick();
            _app.ClickOn(entry);
        }
        Choose("コピー"); // Nothing is selected, so the clipboard keeps its text.
        Choose("貼り付け");
        WaitFor("ready>日本語");
    }

    [TestMethod]
    public void A_double_click_selects_a_word()
    {
        Start("echo '見て /usr/日本語.txt ね'; sleep 100");
        WaitFor("ね");
        var (x, y) = _app.Find("本語");
        _app.Driver.DoubleClick(x, y);
        _app.Tick();
        _app.Press("ctrl+c");
        Assert.AreEqual("/usr/日本語.txt", _app.Workbench.Copied);
    }

    [TestMethod]
    public void The_cursor_follows_text_of_every_width()
    {
        Start();
        foreach (var text in (string[])["日本語", "𠮟る", "👍", "ﾊﾞﾅﾅ ﾊﾟﾝ", "e\u0301", "|"])
        {
            _app.Type(text);
            WaitFor(text);
            var (x, y) = _app.Find(text);
            Assert.AreEqual((x + CellText.Width(text, 4), y), _app.Cursor, text);
        }
    }

    [TestMethod]
    public void Older_lines_can_be_read_and_typing_returns()
    {
        Start(settings: ", \"scrollback\": 50");
        Run("seq 1 200");
        WaitFor("│ 200\n");
        _app.Driver.SendRaw("\e[5;2~"); // Shift+PageUp
        _app.Tick();
        Assert.DoesNotContain("│ 200\n", Screen);
        var (x, y) = _app.Find("19");
        _app.Driver.Wheel(x, y, 1);
        _app.Tick();
        var before = Screen;
        Run("");
        WaitFor("│ 200\n");
        Assert.AreNotEqual(before, Screen);
    }

    [TestMethod]
    public void New_output_does_not_move_the_older_lines_being_read()
    {
        Start("seq 1 200; while [ ! -e go ]; do sleep 0.05; done; seq 201 210; touch done; sleep 100", ", \"scrollback\": 50");
        _app.Workbench.ShowSidebar(false);
        WaitFor("200\n");
        var (x, y) = _app.Find("200");
        _app.Driver.Wheel(x, y, 1);
        _app.Driver.Wheel(x, y, 1);
        _app.Tick();
        var before = Screen;
        _app.Write("go", "");
        _app.WaitFor(() => File.Exists(_app.PathOf("done")), "more output");
        Thread.Sleep(100);
        _app.Tick();
        Assert.AreEqual(before, Screen);
    }

    [TestMethod]
    public void The_program_learns_the_new_size()
    {
        Start("trap 'stty size' WINCH; stty size; while :; do sleep 0.05; done");
        WaitFor("12 60");
        _app.Driver.Resize(70, 24);
        _app.Tick();
        WaitFor(" 30\n");
    }

    [TestMethod]
    public void Colors_and_styles_are_drawn()
    {
        Start(@"printf '\033[1;3;4;31mA\033[0m\033[7mB\033[0m\033[38;5;208mC\033[48;2;1;2;3mD\033[0mE\n'; sleep 100");
        WaitFor("ABCDE");
        var (x, y) = _app.Find("ABCDE");
        (Color?, Color?, TextStyle) StyleAt(int i)
        {
            var style = _app.Driver.Screen[x + i, y].Style;
            return (style.TryGetForeground(out var text) ? text : null, style.TryGetBackground(out var background) ? background : null, style.TextStyle);
        }
        Assert.AreEqual((Palette.Ansi[1], Palette.Background, TextStyle.Bold | TextStyle.Italic | TextStyle.Underline), StyleAt(0));
        Assert.AreEqual((Palette.Background, Palette.Text, TextStyle.None), StyleAt(1));
        Assert.AreEqual((Color.Indexed256(208), Palette.Background, TextStyle.None), StyleAt(2));
        Assert.AreEqual((Color.Indexed256(208), Color.Rgb(1, 2, 3), TextStyle.None), StyleAt(3));
        Assert.AreEqual((Palette.Text, Palette.Background, TextStyle.None), StyleAt(4));
    }

    [TestMethod]
    public void An_update_that_never_finishes_is_shown_anyway()
    {
        Start(@"printf '\033[?2026h途中'; sleep 100");
        WaitFor("途中");
    }

    [TestMethod]
    public void Large_pasted_text_arrives_complete()
    {
        Start("printf 'ready>'; cat > out.txt; echo saved; sleep 100");
        WaitFor("ready>");
        var text = string.Concat(Enumerable.Range(1, 5000).Select(i => $"{i} 日本語の行 ﾊﾞﾅﾅ\n"));
        _app.Driver.SendPaste(text);
        _app.Type("\x04");
        WaitFor("saved");
        Assert.AreEqual(text, _app.Read("out.txt"));
    }

    [TestMethod]
    public void Broken_output_does_not_stop_the_app()
    {
        Start(@"printf '\033[2147483647t\033[2147483647I\033[2147483647*|\033[?40h\033[?3h\033[2147483647$xまだ'; printf '動く\n'; stty size; sleep 100");
        WaitFor("動く");
        WaitFor("12 60");
    }

    [TestMethod]
    public void Programs_receive_quick_clicks_one_by_one()
    {
        StartKeyViewer(@"\033[?1002h\e[?1006h");
        WaitFor("ready>");
        var (x, y) = _app.Find("ready>");
        _app.ClickLikeATerminal(x + 2, y);
        _app.ClickLikeATerminal(x + 2, y);
        _app.Type("end");
        WaitFor("ready>^[[<0;3;1M^[[<0;3;1m^[[<0;3;1M^[[<0;3;1mend");
    }

    [TestMethod]
    public void Quick_clicks_open_one_terminal_each()
    {
        Start();
        var (x, y) = _app.Find("+  ⋮");
        _app.ClickLikeATerminal(x, y);
        WaitFor("[>2]");
        _app.ClickLikeATerminal(x, y);
        WaitFor("[>3]");
        _app.Tick();
        Assert.DoesNotContain("4]", Screen);
    }
}
