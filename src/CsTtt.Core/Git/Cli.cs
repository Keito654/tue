using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace CsTtt.Git;

public sealed record CliResult(int ExitCode, byte[] Output, string Error)
{
    public bool Ok => ExitCode == 0;
    public string Text => Encoding.UTF8.GetString(Output);
    /// <summary>What to tell the user after a failure.</summary>
    public string Message => (Error.Trim().Length > 0 ? Error : Text).Trim();
}

/// <summary>Runs command line tools without a shell, so arguments need no quoting.</summary>
public static class Cli
{
    /// <exception cref="IOException">The program is not installed.</exception>
    public static Task<CliResult> RunAsync(string program, string folder, IEnumerable<string> args, string? input = null, CancellationToken cancel = default)
        => RunAsync(program, folder, args, Encoding.UTF8.GetBytes(input ?? ""), cancel);

    /// <exception cref="IOException">The program is not installed.</exception>
    public static async Task<CliResult> RunAsync(string program, string folder, IEnumerable<string> args, byte[] input, CancellationToken cancel = default)
    {
        var start = new ProcessStartInfo(program, args)
        {
            WorkingDirectory = folder, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8, UseShellExecute = false, CreateNoWindow = true,
        };
        // Never let a child ask for a password on the screen that the editor draws on.
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["SSH_ASKPASS_REQUIRE"] = "force";
        start.Environment.TryAdd("SSH_ASKPASS", "false");
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        start.Environment["GH_PROMPT_DISABLED"] = "1";
        start.Environment["NO_COLOR"] = "1";
        using var process = Launch(start, program);
        try
        {
            using var output = new MemoryStream();
            var reading = process.StandardOutput.BaseStream.CopyToAsync(output, cancel);
            var errors = process.StandardError.ReadToEndAsync(cancel);
            try
            {
                await using var stdin = process.StandardInput.BaseStream;
                await stdin.WriteAsync(input, cancel).ConfigureAwait(false);
            }
            catch (IOException) { /* The program ended before it read everything. Its exit code tells why. */ }
            await reading.ConfigureAwait(false);
            var error = await errors.ConfigureAwait(false);
            await process.WaitForExitAsync(cancel).ConfigureAwait(false);
            return new(process.ExitCode, output.ToArray(), error);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
    }

    static Process Launch(ProcessStartInfo start, string program)
    {
        try { return Process.Start(start)!; }
        catch (Win32Exception e) when (!Directory.Exists(start.WorkingDirectory)) { throw new IOException($"フォルダがありません: {start.WorkingDirectory}", e); }
        catch (Win32Exception e) { throw new IOException($"{program} を実行できません。インストールされているか確認してください", e); }
    }
}
