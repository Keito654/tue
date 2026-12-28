using System.ComponentModel;
using System.Diagnostics;
using Tue.Git;

namespace Tue.Markdown;

static class BrowserLauncher
{
    static readonly TimeSpan ImmediateExitWait = TimeSpan.FromMilliseconds(500);

    public static async Task OpenAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || !uri.IsLoopback)
            throw new ArgumentException("ローカルの http/https URL だけを開けます", nameof(url));

        if (OperatingSystem.IsWindows())
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
            catch (Win32Exception e) { throw new IOException($"ブラウザで開けません: {e.Message}", e); }
            return;
        }

        if (OperatingSystem.IsMacOS())
        {
            var cwd = Directory.Exists(Environment.CurrentDirectory) ? Environment.CurrentDirectory : Path.GetTempPath();
            var result = await Cli.RunAsync("/usr/bin/open", cwd, [url]).ConfigureAwait(false);
            if (!result.Ok) throw new IOException($"ブラウザで開けません: {result.Message}");
            return;
        }

        var (program, args) = ResolveLinuxCommand(url);
        await LaunchDetachedAsync(program, args).ConfigureAwait(false);
    }

    static (string Program, string[] Args) ResolveLinuxCommand(string url)
    {
        if (IsWsl())
        {
            if (FindOnPath("wslview") is not null) return ("wslview", [url]);
            if (FindOnPath("cmd.exe") is not null) return ("cmd.exe", ["/c", "start", "", url]);
        }
        return ("xdg-open", [url]);
    }

    static bool IsWsl()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WSL_DISTRO_NAME"))) return true;
        try
        {
            if (File.Exists("/proc/version"))
            {
                var version = File.ReadAllText("/proc/version");
                return version.Contains("microsoft", StringComparison.OrdinalIgnoreCase)
                    || version.Contains("wsl", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return false;
    }

    static string? FindOnPath(string program)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv)) return null;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, program);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    static async Task LaunchDetachedAsync(string program, string[] args)
    {
        var start = new ProcessStartInfo(program, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        Process process;
        try { process = Process.Start(start) ?? throw new IOException($"{program} を実行できません。インストールされているか確認してください"); }
        catch (Win32Exception e) { throw new IOException($"{program} を実行できません。インストールされているか確認してください", e); }

        try { process.StandardInput.Close(); } catch (IOException) { }
        var stderrTask = ReadQuietlyAsync(process.StandardError);
        var stdoutTask = ReadQuietlyAsync(process.StandardOutput);

        using var wait = new CancellationTokenSource(ImmediateExitWait);
        try
        {
            await process.WaitForExitAsync(wait.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Browser launchers on Linux can keep running until the browser exits; detach cleanly.
            process.Dispose();
            return;
        }

        var exitCode = process.ExitCode;
        if (exitCode != 0)
        {
            await Task.WhenAny(Task.WhenAll(stderrTask, stdoutTask), Task.Delay(200)).ConfigureAwait(false);
            var error = stderrTask.IsCompletedSuccessfully ? stderrTask.Result.Trim() : "";
            if (error.Length == 0 && stdoutTask.IsCompletedSuccessfully) error = stdoutTask.Result.Trim();
            process.Dispose();
            throw new IOException(error.Length > 0 ? $"ブラウザで開けません: {error}" : $"ブラウザで開けません ({program} の終了コード: {exitCode})");
        }
        process.Dispose();
    }

    static async Task<string> ReadQuietlyAsync(StreamReader reader)
    {
        try { return await reader.ReadToEndAsync().ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { return ""; }
    }
}
