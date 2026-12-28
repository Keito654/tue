using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Tue.Lsp;

internal sealed partial class LspProcess : IDisposable
{
    /// <summary>How long to wait for a server to end by itself, and for the rest of its output. Only the tests change it.</summary>
    public static TimeSpan LongestStop { get; set; } = TimeSpan.FromMilliseconds(300);

    readonly Lock _gate = new();
    readonly List<Process> _descendants = [];
    readonly StringBuilder _errors = new();
    readonly Task _errorReader;
    readonly SafeFileHandle? _job;

    LspProcess(Process process)
    {
        Process = process;
        if (OperatingSystem.IsWindows()) _job = JobOf(process);
        _errorReader = KeepErrorsAsync(process.StandardError);
    }

    public Process Process { get; }
    public Stream Input => Process.StandardOutput.BaseStream;
    public Stream Output => Process.StandardInput.BaseStream;

    public static LspProcess Start(ServerDefinition definition, string program, string root, int maxThreads = 0)
    {
        var start = new ProcessStartInfo(program, definition.Command.Skip(1))
        {
            WorkingDirectory = root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.Environment["NO_COLOR"] = "1";
        // The scripts of npm start "node" by its name. The opened folder must not be able to supply it.
        start.Environment["NoDefaultCurrentDirectoryInExePath"] = "1";
        start.Environment["PATH"] = string.Join(Path.PathSeparator, Programs.Folders);
        if (maxThreads > 0)
        {
            var threads = maxThreads.ToString(CultureInfo.InvariantCulture);
            start.Environment["GOMAXPROCS"] = threads;
            start.Environment["RAYON_NUM_THREADS"] = threads;
            start.Environment["OMP_NUM_THREADS"] = threads;
            start.Environment["UV_THREADPOOL_SIZE"] = threads;
            if (Path.GetFileNameWithoutExtension(program).Equals("clangd", StringComparison.OrdinalIgnoreCase)
                && !definition.Command.Skip(1).Any(a => a.StartsWith("-j", StringComparison.Ordinal)))
                start.ArgumentList.Add($"-j={threads}");
        }
        if (definition.Env is { } env)
            foreach (var (name, value) in env)
                if (name != "NoDefaultCurrentDirectoryInExePath") start.Environment[name] = value;
        return new LspProcess(Process.Start(start)!);
    }

    public async Task<string> FormatProblemAsync(IOException end)
    {
        await Task.WhenAny(Task.WhenAll(Process.WaitForExitAsync(), _errorReader), Task.Delay(LongestStop)).ConfigureAwait(false);
        var reason = Process.HasExited ? $"言語サーバーが終了しました (終了コード {Process.ExitCode})" : end.Message;
        return FormatProblem(reason);
    }

    public string FormatProblem(string reason)
    {
        lock (_errors) return $"{reason}\n\n{OtherControls().Replace(_errors.ToString(), "")}".Trim();
    }

    public void PrepareStop()
    {
        if (OperatingSystem.IsWindows()) return;
        int rootPid;
        try
        {
            if (Process.HasExited) return;
            rootPid = Process.Id;
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { return; }

        foreach (var pid in SnapshotDescendantPids(rootPid))
        {
            Process? child = null;
            try
            {
                child = Process.GetProcessById(pid);
                if (child.HasExited) { child.Dispose(); continue; }
                lock (_gate) _descendants.Add(child);
                child = null;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
            {
                child?.Dispose();
            }
        }
    }

    public void Kill()
    {
        try { if (!Process.HasExited) Process.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException or Win32Exception or AggregateException) { }
        try { if (_job is not null) TerminateJobObject(_job, 1); }
        catch (ObjectDisposedException) { }

        Process[] tracked;
        lock (_gate)
        {
            tracked = [.. _descendants];
            _descendants.Clear();
        }
        foreach (var desc in tracked)
        {
            try { if (!desc.HasExited) desc.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException or Win32Exception or AggregateException) { }
            finally { desc.Dispose(); }
        }
    }

    public void Dispose()
    {
        Kill();
        _job?.Dispose();
        Process.Dispose();
    }

    /// <summary>On Windows nothing leads from a process that has exited to the ones that it started. A job still knows them.</summary>
    static SafeFileHandle? JobOf(Process process)
    {
        var job = CreateJobObject(0, null);
        try { if (!job.IsInvalid && AssignProcessToJobObject(job, process.SafeHandle)) return job; }
        catch (InvalidOperationException) { }
        job.Dispose();
        return null;
    }

    static List<int> SnapshotDescendantPids(int rootPid)
    {
        var result = new List<int>();
        if (OperatingSystem.IsMacOS())
        {
            var queue = new Queue<int>();
            var seen = new HashSet<int> { rootPid };
            queue.Enqueue(rootPid);
            var buf = new int[128];
            while (queue.TryDequeue(out var cur))
            {
                var count = proc_listchildpids(cur, buf, buf.Length * sizeof(int));
                for (var i = 0; i < count && i < buf.Length; i++)
                {
                    var pid = buf[i];
                    if (pid > 1 && seen.Add(pid))
                    {
                        result.Add(pid);
                        queue.Enqueue(pid);
                    }
                }
            }
        }
        else if (OperatingSystem.IsLinux() && Directory.Exists("/proc"))
        {
            var byParent = new Dictionary<int, List<int>>();
            try
            {
                foreach (var dir in Directory.EnumerateDirectories("/proc"))
                {
                    if (!int.TryParse(Path.GetFileName(dir), out var pid) || pid <= 1) continue;
                    if (TryReadLinuxStat(dir, out var ppid, out _))
                    {
                        if (!byParent.TryGetValue(ppid, out var list)) byParent[ppid] = list = [];
                        list.Add(pid);
                    }
                }
            }
            catch (IOException) { }

            var queue = new Queue<int>();
            var seen = new HashSet<int> { rootPid };
            queue.Enqueue(rootPid);
            while (queue.TryDequeue(out var cur))
            {
                if (!byParent.TryGetValue(cur, out var children)) continue;
                foreach (var child in children)
                    if (seen.Add(child))
                    {
                        result.Add(child);
                        queue.Enqueue(child);
                    }
            }
        }
        return result;
    }

    internal static void KillRemainingProcessGroup(int pgrp, int selfPid)
    {
        if (pgrp <= 1) return;
        if (OperatingSystem.IsMacOS())
        {
            var buf = new int[256];
            var count = proc_listpgrppids(pgrp, buf, buf.Length * sizeof(int));
            for (var i = 0; i < count && i < buf.Length; i++)
            {
                var pid = buf[i];
                if (pid > 1 && pid != selfPid) _ = kill(pid, 9);
            }
        }
        else if (OperatingSystem.IsLinux() && Directory.Exists("/proc"))
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories("/proc"))
                {
                    if (!int.TryParse(Path.GetFileName(dir), out var pid) || pid <= 1 || pid == selfPid) continue;
                    if (TryReadLinuxStat(dir, out _, out var procPgrp) && procPgrp == pgrp)
                        _ = kill(pid, 9);
                }
            }
            catch (IOException) { }
        }
    }

    static bool TryReadLinuxStat(string procDir, out int ppid, out int pgrp)
    {
        ppid = 0;
        pgrp = 0;
        try
        {
            var text = File.ReadAllText(Path.Combine(procDir, "stat"));
            var closeParen = text.LastIndexOf(')');
            if (closeParen < 0 || closeParen + 2 >= text.Length) return false;
            var parts = text[(closeParen + 2)..].Split(' ', 5, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 3 && int.TryParse(parts[1], out ppid) && int.TryParse(parts[2], out pgrp);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    async Task KeepErrorsAsync(StreamReader from)
    {
        const int longest = 4000;
        var part = new char[1024];
        try
        {
            while (await from.ReadAsync(part).ConfigureAwait(false) is > 0 and var read)
                lock (_errors)
                {
                    _errors.Append(part, 0, read);
                    if (_errors.Length > longest) _errors.Remove(0, _errors.Length - longest);
                }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
    }

    [GeneratedRegex(@"\e\[[0-9;?]*[A-Za-z]|[\x00-\x08\x0b-\x1f\x7f]")]
    private static partial Regex OtherControls();

    [DllImport("/usr/lib/libproc.dylib")]
    static extern int proc_listchildpids(int ppid, [Out] int[] buffer, int buffersize);

    [DllImport("/usr/lib/libproc.dylib")]
    static extern int proc_listpgrppids(int pgrpid, [Out] int[] buffer, int buffersize);

    [DllImport("libc")]
    static extern int kill(int pid, int sig);

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateJobObject(nint attributes, string? name);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);
}
