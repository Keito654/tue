using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Tue.Git;

/// <param name="IsCut">True when the program had more to say than it was asked for.</param>
public sealed record CliResult(int ExitCode, byte[] Output, string Error, bool IsCut = false)
{
    public bool Ok => ExitCode == 0;
    public string Text => Encoding.UTF8.GetString(Output);
    public string Message => (Error.Trim().Length > 0 ? Error : Text).Trim();
}

/// <summary>Runs command line tools without a shell, so arguments need no quoting.</summary>
public static class Cli
{
    /// <summary>How long to read on after a program has ended. A hook can leave a process running that keeps the output open.</summary>
    static readonly TimeSpan LongestDrain = TimeSpan.FromSeconds(1);

    /// <exception cref="IOException">The program is not installed.</exception>
    public static Task<CliResult> RunAsync(string program, string folder, IEnumerable<string> args, string? input = null, CancellationToken cancel = default)
        => RunAsync(program, folder, args, Encoding.UTF8.GetBytes(input ?? ""), cancel);

    /// <param name="mostNames">Stops the program when it writes more names than this. A 0 ends each of them.</param>
    /// <exception cref="IOException">The program is not installed.</exception>
    public static async Task<CliResult> RunAsync(string program, string folder, IEnumerable<string> args, byte[] input, CancellationToken cancel = default, int mostNames = int.MaxValue)
    {
        var start = new ProcessStartInfo(program, args)
        {
            WorkingDirectory = folder, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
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
            var (output, error) = (new Chunks(), new Chunks());
            var listing = CollectAsync(process.StandardOutput.BaseStream, output, mostNames);
            var reading = Task.WhenAll(listing, CollectAsync(process.StandardError.BaseStream, error));
            // Nobody waits for this. The program may never read, and on Windows a write that has begun cannot be cancelled.
            _ = WriteAsync(process.StandardInput.BaseStream, input);
            var exit = process.WaitForExitAsync(cancel);
            if (await Task.WhenAny(listing, exit).ConfigureAwait(false) == listing && await listing.ConfigureAwait(false)) Kill(process);
            await exit.ConfigureAwait(false);
            await Task.WhenAny(reading, Task.Delay(LongestDrain, cancel)).ConfigureAwait(false);
            return new(process.ExitCode, output.ToArray(), Encoding.UTF8.GetString(error.ToArray()), listing.IsCompleted && await listing.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            throw;
        }
    }

    static void Kill(Process process)
    {
        try { process.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
    }

    static async Task WriteAsync(Stream to, byte[] input)
    {
        try { await using (to) await to.WriteAsync(input).ConfigureAwait(false); }
        catch (IOException) { /* The program ended before it read everything. Its exit code tells why. */ }
    }

    static async Task<bool> CollectAsync(Stream from, Chunks to, int mostNames = int.MaxValue)
    {
        try
        {
            while (await from.ReadAsync(to.Free).ConfigureAwait(false) is > 0 and var read)
            {
                // Other output, such as a file in UTF-16, can hold any number of zeros.
                if (mostNames < int.MaxValue) mostNames -= to.Free.Span[..read].Count((byte)0);
                to.Fill(read);
                if (mostNames < 0) return true;
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { /* The pipe was closed because nobody waits for the rest. */ }
        return false;
    }

    /// <summary>Bytes of a length that is not known before the end. A MemoryStream would copy a large file over and over as it grows.</summary>
    sealed class Chunks
    {
        const int Size = 64 * 1024;
        readonly List<byte[]> _full = [];
        byte[] _last = new byte[Size];
        int _used;

        public Memory<byte> Free => _last.AsMemory(_used);

        public void Fill(int count)
        {
            lock (_full)
            {
                if ((_used += count) < Size) return;
                _full.Add(_last);
                (_last, _used) = (new byte[Size], 0);
            }
        }

        public byte[] ToArray()
        {
            lock (_full)
            {
                var all = new byte[_full.Count * Size + _used];
                for (var i = 0; i < _full.Count; i++) _full[i].CopyTo(all, i * Size);
                _last.AsSpan(0, _used).CopyTo(all.AsSpan(_full.Count * Size));
                return all;
            }
        }
    }

    static Process Launch(ProcessStartInfo start, string program)
    {
        try { return Process.Start(start)!; }
        catch (Win32Exception e) when (!Directory.Exists(start.WorkingDirectory)) { throw new IOException($"フォルダがありません: {start.WorkingDirectory}", e); }
        catch (Win32Exception e) { throw new IOException($"{program} を実行できません。インストールされているか確認してください", e); }
    }
}
