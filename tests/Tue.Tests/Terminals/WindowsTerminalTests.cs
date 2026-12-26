using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Porta.Pty;
using Tue.Files;
using Tue.Terminals;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI.Input;

namespace Tue.Tests.Terminals;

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
        _app.WaitFor(() => _app.Workbench.IsBottomPanelVisible && _app.Workbench.Focused is TerminalPane pane && pane.Title.Contains(PowerShellExecutable()), "the default Windows shell tab");
        _app.WaitFor(() => Screen.Split('\n').Any(line => line.IndexOf("[>1]") is >= 0 and var at && line[(at + 4)..].Trim(' ', '│').Length > 0), "the shell prompt");

        _app.Type("[Console]::OutputEncoding = [Text.Encoding]::UTF8; Write-Output '日本語テスト'; [IO.File]::WriteAllText('done.tmp', '日本語'); [IO.File]::Move('done.tmp', 'done.txt')\r");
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
        _app = new TestApp((".settings/settings.json", $$"""{ "terminal": { "shell": {{JsonSerializer.Serialize(shell)}}, "args": ["-NoProfile", "-Command", "$PID | Set-Content pid.tmp; Move-Item pid.tmp pid.txt; Start-Sleep -Seconds 300"] } }"""));
        var pid = 0;
        try
        {
            _app.Press("ctrl+t");
            _app.WaitFor(() => File.Exists(_app.PathOf("pid.txt")) && int.TryParse(_app.Read("pid.txt").Trim(), out pid) && pid > 0 && IsProcessAlive(pid), "the child shell PID");

            _app.Workbench.Commands["terminal.close"].Run();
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

    static string BuildMultilineMarkdown()
    {
        var sb = new StringBuilder();
        sb.Append("# システム設計書\n\n");
        for (var i = 1; i <= 15; i++)
        {
            sb.Append($"## セクション {i}: 処理フローと構成\n\n");
            sb.Append($"- 概要 {i}\n");
            sb.Append($"  - 入力検証\n");
            sb.Append($"    - UTF-8 と改行コードの確認\n");
            sb.Append($"  - 出力保存\n\n");
            sb.Append("```mermaid\n");
            sb.Append("flowchart TD\n");
            sb.Append($"    subgraph S{i}[モジュール {i}]\n");
            sb.Append($"        A{i}[受信] --> B{i}{{検証}}\n");
            sb.Append($"        B{i} -->|OK| C{i}[保存]\n");
            sb.Append($"        B{i} -->|NG| D{i}[エラー通知]\n");
            sb.Append("    end\n");
            sb.Append("```\n\n");
            sb.Append("```csharp\n");
            sb.Append($"if (step == {i})\n");
            sb.Append("{\n");
            sb.Append("    Save();\n");
            sb.Append("}\n");
            sb.Append("```\n\n");
        }
        return sb.ToString();
    }

    static async Task<(bool BracketedPasteEnabled, bool Exited, int ExitCode)> RunInConPtyAsync(
        string filePath,
        Func<IPtyConnection, bool, Func<TimeSpan, Task>, Task> interact)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "tue.exe");
        Assert.IsTrue(File.Exists(exe), $"tue.exe was not found at {exe}");

        var dir = Path.GetDirectoryName(filePath)!;
        var settingsPath = Path.Combine(dir, ".settings", "settings.json");
        var output = new StringBuilder();
        var outputLock = new object();
        var lastOutputTicks = Stopwatch.GetTimestamp();

        string Snapshot()
        {
            lock (outputLock) return output.ToString();
        }

        async Task WaitQuietAsync(TimeSpan quietFor)
        {
            var deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 5;
            while (Stopwatch.GetTimestamp() < deadline)
            {
                if (Stopwatch.GetElapsedTime(Volatile.Read(ref lastOutputTicks)) >= quietFor) return;
                await Task.Delay(25).ConfigureAwait(false);
            }
        }

        var pty = await PtyProvider.SpawnAsync(new PtyOptions
        {
            App = exe,
            CommandLine = ["--config", settingsPath, filePath],
            Cwd = dir,
            Cols = 120,
            Rows = 40,
            UseAsyncIo = true,
            Environment = new Dictionary<string, string>
            {
                ["TERM"] = "xterm-256color",
                ["COLORTERM"] = "truecolor",
            },
        }, CancellationToken.None).ConfigureAwait(false);

        using var readStop = new CancellationTokenSource();
        var readerTask = Task.Run(async () =>
        {
            var decoder = Encoding.UTF8.GetDecoder();
            var bytes = new byte[8192];
            var chars = new char[8192];
            try
            {
                while (!readStop.IsCancellationRequested)
                {
                    var n = await pty.ReaderStream.ReadAsync(bytes, readStop.Token).ConfigureAwait(false);
                    if (n == 0) break;
                    var count = decoder.GetChars(bytes, 0, n, chars, 0);
                    lock (outputLock) output.Append(chars, 0, count);
                    Volatile.Write(ref lastOutputTicks, Stopwatch.GetTimestamp());
                }
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or IOException) { }
        });

        try
        {
            var fileName = Path.GetFileName(filePath);
            var startDeadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < startDeadline)
            {
                var snap = Snapshot();
                if (snap.Contains(fileName, StringComparison.Ordinal) && snap.Contains("Ln 1, Col 1", StringComparison.Ordinal)) break;
                await Task.Delay(25).ConfigureAwait(false);
            }
            await WaitQuietAsync(TimeSpan.FromMilliseconds(150)).ConfigureAwait(false);

            var bracketedPasteEnabled = Snapshot().Contains("\x1b[?2004h", StringComparison.Ordinal);
            await interact(pty, bracketedPasteEnabled, WaitQuietAsync).ConfigureAwait(false);

            var exited = pty.WaitForExit(5000);
            var exitCode = exited ? pty.ExitCode : -1;
            return (bracketedPasteEnabled, exited, exitCode);
        }
        finally
        {
            readStop.Cancel();
            if (!pty.HasExited)
            {
                try { await pty.KillAsync(entireProcessTree: true, TimeSpan.FromMilliseconds(300)).ConfigureAwait(false); }
                catch (Exception) { }
            }
            pty.Dispose();
            try { await readerTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
            catch (Exception) { }
        }
    }

    static async Task SendUtf8Async(IPtyConnection pty, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await pty.WriterStream.WriteAsync(bytes).ConfigureAwait(false);
        await pty.WriterStream.FlushAsync().ConfigureAwait(false);
    }

    [TestMethod]
    public async Task Windows_terminal_multiline_paste_preserves_300_lines_and_indentation()
    {
        var temp = Directory.CreateTempSubdirectory("tue-pty-paste-");
        try
        {
            var mdPath = Path.Combine(temp.FullName, "paste.md");
            File.WriteAllText(mdPath, "", new UTF8Encoding(false));
            var markdown = BuildMultilineMarkdown();
            var expectedLines = markdown.Split('\n').Length - 1;
            Assert.IsGreaterThanOrEqualTo(300, expectedLines, $"Expected >= 300 lines, got {expectedLines}");

            var (bracketedPasteEnabled, exited, exitCode) = await RunInConPtyAsync(mdPath, async (pty, hasBracketedPaste, waitQuiet) =>
            {
                var crText = markdown.Replace("\n", "\r");
                var payload = hasBracketedPaste ? $"\x1b[200~{crText}\x1b[201~" : crText;
                await SendUtf8Async(pty, payload).ConfigureAwait(false);
                await waitQuiet(TimeSpan.FromMilliseconds(400)).ConfigureAwait(false);

                await SendUtf8Async(pty, "\x13").ConfigureAwait(false);
                var saveDeadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < saveDeadline && new FileInfo(mdPath).Length == 0)
                    await Task.Delay(25).ConfigureAwait(false);
                await waitQuiet(TimeSpan.FromMilliseconds(150)).ConfigureAwait(false);

                await SendUtf8Async(pty, "\x11").ConfigureAwait(false);
            });

            var saved = File.ReadAllText(mdPath, Encoding.UTF8);
            var savedLines = saved.Length == 0 ? 0 : saved.Split('\n').Length - 1;
            Assert.IsTrue(bracketedPasteEnabled, $"Expected tue to emit \\x1b[?2004h on Windows startup. Saved {savedLines}/{expectedLines} lines.");
            Assert.IsTrue(exited, "Expected tue to exit cleanly after Ctrl+S and Ctrl+Q.");
            Assert.AreEqual(0, exitCode);
            Assert.AreEqual(markdown, saved);
        }
        finally
        {
            try { FileOperations.Delete(temp.FullName); }
            catch (IOException) { }
        }
    }

    [TestMethod]
    public async Task Windows_vt_input_handles_surrogate_pairs_and_ctrl_slash()
    {
        var temp = Directory.CreateTempSubdirectory("tue-pty-vt-");
        try
        {
            var csPath = Path.Combine(temp.FullName, "sample.cs");
            const string initial = "int x = 1;\n";
            File.WriteAllText(csPath, initial, new UTF8Encoding(false));

            var (bracketedPasteEnabled, exited, exitCode) = await RunInConPtyAsync(csPath, async (pty, _, waitQuiet) =>
            {
                await SendUtf8Async(pty, "\x1f").ConfigureAwait(false);
                await waitQuiet(TimeSpan.FromMilliseconds(200)).ConfigureAwait(false);

                await SendUtf8Async(pty, "\x1b[F // 𠮟👍").ConfigureAwait(false);
                await waitQuiet(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);

                await SendUtf8Async(pty, "\x13").ConfigureAwait(false);
                var saveDeadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < saveDeadline && new FileInfo(csPath).Length == initial.Length)
                    await Task.Delay(25).ConfigureAwait(false);
                await waitQuiet(TimeSpan.FromMilliseconds(150)).ConfigureAwait(false);

                await SendUtf8Async(pty, "\x11").ConfigureAwait(false);
            });

            var saved = File.ReadAllText(csPath, Encoding.UTF8);
            Assert.IsTrue(bracketedPasteEnabled, $"Expected tue to emit \\x1b[?2004h on Windows startup. Saved: {saved}");
            Assert.IsTrue(exited, "Expected tue to exit cleanly after Ctrl+S and Ctrl+Q.");
            Assert.AreEqual(0, exitCode);
            Assert.AreEqual("// int x = 1; // 𠮟👍\n", saved);
        }
        finally
        {
            try { FileOperations.Delete(temp.FullName); }
            catch (IOException) { }
        }
    }
}
