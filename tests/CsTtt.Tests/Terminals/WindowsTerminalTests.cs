using System.Diagnostics;
using System.Text.Json;
using CsTtt.Terminals;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI.Input;

namespace CsTtt.Tests.Terminals;

[TestClass]
[OSCondition(ConditionMode.Include, OperatingSystems.Windows)]
public class WindowsTerminalTests
{
    TestApp? _app;

    [TestCleanup]
    public void Cleanup()
    {
        _app?.Workbench.Quit();
        _app?.Dispose();
    }

    string Screen => string.Concat(_app!.Screen.Split('\n').Select(line => line.TrimEnd() + "\n"));

    static bool IsProcessAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException) { return false; }
    }

    static string PowerShellExecutable()
        => (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => dir.Trim().Trim('"').Trim())
            .Any(dir => dir.Length > 0 && File.Exists(Path.Combine(dir, "pwsh.exe")))
            ? "pwsh"
            : "powershell";

    [TestMethod]
    public void Ctrl_t_opens_default_shell_runs_japanese_command_and_exit_closes_panel()
    {
        _app = new TestApp();
        _app.Press("ctrl+t");
        _app.WaitFor(() => _app.Workbench.IsBottomPanelVisible && (Screen.Contains("1: pwsh") || Screen.Contains("1: powershell")), "the default Windows shell tab");
        _app.WaitFor(() => Screen.Split('\n').SkipWhile(line => !line.Contains("1: pwsh") && !line.Contains("1: powershell")).Skip(1).Any(line => line.Trim().Length > 0), "the shell prompt");

        _app.Type("[Console]::OutputEncoding = [Text.Encoding]::UTF8; Write-Output '日本語テスト'; [IO.File]::WriteAllText('done.txt', '日本語')\r");
        _app.WaitFor(() => Screen.Contains("日本語テスト") && File.Exists(_app.PathOf("done.txt")), "the Japanese output and marker file");
        Assert.AreEqual("日本語", _app.Read("done.txt"));

        _app.Type("exit\r");
        _app.WaitFor(() => !_app.Workbench.IsBottomPanelVisible, "the panel to close");
    }

    [TestMethod]
    public void Outer_Windows_Terminal_variables_are_cleared()
    {
        var oldSession = Environment.GetEnvironmentVariable("WT_SESSION");
        var oldProfile = Environment.GetEnvironmentVariable("WT_PROFILE_ID");
        Environment.SetEnvironmentVariable("WT_SESSION", "outer-wt-session");
        Environment.SetEnvironmentVariable("WT_PROFILE_ID", "outer-wt-profile");
        try
        {
            var shell = PowerShellExecutable();
            _app = new TestApp((".settings/settings.json", $$"""{ "terminal": { "shell": {{JsonSerializer.Serialize(shell)}}, "args": ["-NoProfile", "-Command", "Set-Content env.txt \"WT_SESSION=[$env:WT_SESSION] WT_PROFILE_ID=[$env:WT_PROFILE_ID]\""] } }"""));
            _app.Press("ctrl+t");
            _app.WaitFor(() => !_app.Workbench.IsBottomPanelVisible && File.Exists(_app.PathOf("env.txt")), "the shell to write env.txt and exit");
            var output = _app.Read("env.txt");
            StringAssert.Contains(output, "WT_SESSION=[]");
            StringAssert.Contains(output, "WT_PROFILE_ID=[]");
            Assert.DoesNotContain("outer-wt-session", output);
            Assert.DoesNotContain("outer-wt-profile", output);
        }
        finally
        {
            Environment.SetEnvironmentVariable("WT_SESSION", oldSession);
            Environment.SetEnvironmentVariable("WT_PROFILE_ID", oldProfile);
        }
    }

    [TestMethod]
    public void TerminalKeys_encodes_ctrl_space_and_ignores_altgr()
    {
        var screen = new XTerm.Terminal();
        static KeyEventArgs Key(TerminalKey key, char? c, TerminalModifiers modifiers)
            => new() { RawEvent = new TerminalKeyEvent { Key = key, Char = c, Modifiers = modifiers } };

        Assert.AreEqual("\0", TerminalKeys.Encode(Key(TerminalKey.Space, ' ', TerminalModifiers.Ctrl), screen));
        Assert.AreEqual("\0", TerminalKeys.Encode(Key(TerminalKey.Space, null, TerminalModifiers.Ctrl), screen));
        Assert.IsNull(TerminalKeys.Encode(Key(TerminalKey.Unknown, '@', TerminalModifiers.Ctrl | TerminalModifiers.Alt), screen));
        Assert.IsNull(TerminalKeys.Encode(Key(TerminalKey.Unknown, '€', TerminalModifiers.Ctrl | TerminalModifiers.Alt), screen));
        Assert.AreEqual("\ea", TerminalKeys.Encode(Key(TerminalKey.Unknown, 'a', TerminalModifiers.Alt), screen));
    }

    [TestMethod]
    public void TerminalSession_resolves_a_shell_in_a_quoted_PATH_entry()
    {
        var oldPath = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", $"\"{Environment.SystemDirectory}\"");
        try
        {
            _app = new TestApp((".settings/settings.json", """{ "terminal": { "shell": "cmd", "args": ["/c", "echo quoted-ok > quoted.txt"] } }"""));
            _app.Press("ctrl+t");
            _app.WaitFor(() => !_app.Workbench.IsBottomPanelVisible && File.Exists(_app.PathOf("quoted.txt")), "cmd from quoted PATH to run and exit");
            Assert.AreEqual("quoted-ok", _app.Read("quoted.txt").Trim());
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", oldPath);
        }
    }

    [TestMethod]
    public void Closing_the_terminal_terminates_its_child_shell_process()
    {
        var shell = PowerShellExecutable();
        _app = new TestApp((".settings/settings.json", $$"""{ "terminal": { "shell": {{JsonSerializer.Serialize(shell)}}, "args": ["-NoProfile", "-Command", "$PID | Set-Content pid.txt; Start-Sleep -Seconds 300"] } }"""));
        var pid = 0;
        try
        {
            _app.Press("ctrl+t");
            _app.WaitFor(() => File.Exists(_app.PathOf("pid.txt")) && int.TryParse(_app.Read("pid.txt").Trim(), out pid) && pid > 0 && IsProcessAlive(pid), "the child shell PID");

            _app.Workbench.Commands["terminal.close"].Execute(_app.Workbench.View);
            _app.Tick();

            _app.WaitFor(() => !_app.Workbench.IsBottomPanelVisible, "the panel to close");
            _app.WaitFor(() => !IsProcessAlive(pid), "the child shell process to exit");
        }
        finally
        {
            if (pid > 0 && IsProcessAlive(pid))
            {
                try { Process.GetProcessById(pid).Kill(entireProcessTree: true); }
                catch (Exception) { }
            }
        }
    }
}
