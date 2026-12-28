using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tue.Files;

namespace Tue.Lsp;

public sealed record LspDaemonOptions(string? IpcDirectory = null, IReadOnlyList<string>? DaemonCommand = null);

public static class LspDaemon
{
    public const string DaemonArgument = "--lsp-daemon";

    const string ProtocolVersion = "tue-lsp-mux-v1";
    const string ReadyMarker = "READY";
    const string BusyMarker = "BUSY";
    const int MaxUnixSocketPathBytes = 96;

    static readonly TimeSpan FastConnectTimeout = TimeSpan.FromMilliseconds(50);
    static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(10);
    static readonly TimeSpan OrphanTimeout = TimeSpan.FromSeconds(5);

    public static string KeyOf(ServerDefinition definition, string program, string root, int maxThreads = 0)
    {
        var normalizedRoot = NormalizePath(FileNames.Real(Path.GetFullPath(root)));
        var normalizedProgram = Path.IsPathRooted(program) ? NormalizePath(Path.GetFullPath(program)) : NormalizePath(program);
        var sb = new StringBuilder();
        AppendPart(sb, ProtocolVersion);
        AppendPart(sb, normalizedRoot);
        AppendPart(sb, normalizedProgram);
        AppendPart(sb, (definition.Command.Count - 1).ToString(CultureInfo.InvariantCulture));
        for (var i = 1; i < definition.Command.Count; i++) AppendPart(sb, definition.Command[i]);
        AppendPart(sb, CanonicalJson(definition.InitializationOptions));
        AppendPart(sb, CanonicalJson(definition.Settings));
        AppendPart(sb, maxThreads.ToString(CultureInfo.InvariantCulture));
        if (definition.Env is { Count: > 0 } env)
        {
            AppendPart(sb, env.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var (name, value) in env.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                AppendPart(sb, name);
                AppendPart(sb, value);
            }
        }
        else
        {
            AppendPart(sb, "0");
        }
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexStringLower(hash.AsSpan(0, 12));

        static string NormalizePath(string path) => OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path;
        static void AppendPart(StringBuilder builder, string value) => builder.Append(value.Length).Append(':').Append(value).Append('\0');
    }

    internal static string CanonicalJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return "";
        try
        {
            using var doc = JsonDocument.Parse(json);
            return CanonicalJson(doc.RootElement);
        }
        catch (JsonException) { return json.Trim(); }
    }

    internal static string CanonicalJson(JsonElement element)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) WriteCanonical(writer, element);
        return Encoding.UTF8.GetString(stream.ToArray());

        static void WriteCanonical(Utf8JsonWriter writer, JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    writer.WriteStartObject();
                    foreach (var prop in value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                    {
                        writer.WritePropertyName(prop.Name);
                        WriteCanonical(writer, prop.Value);
                    }
                    writer.WriteEndObject();
                    break;
                case JsonValueKind.Array:
                    writer.WriteStartArray();
                    foreach (var item in value.EnumerateArray()) WriteCanonical(writer, item);
                    writer.WriteEndArray();
                    break;
                default:
                    value.WriteTo(writer);
                    break;
            }
        }
    }

    public static Task<LspConnection> ConnectAsync(ServerDefinition definition, string program, string root, int maxThreads, CancellationToken cancel)
        => ConnectAsync(definition, program, root, maxThreads, cancel, options: null);

    public static async Task<LspConnection> ConnectAsync(ServerDefinition definition, string program, string root, int maxThreads, CancellationToken cancel, LspDaemonOptions? options)
    {
        var key = KeyOf(definition, program, root, maxThreads);
        var (ipcDir, endpoint, lockPath) = ResolveEndpoint(key, options?.IpcDirectory);

        if (await TryConnectDirectAsync(endpoint, FastConnectTimeout, cancel).ConfigureAwait(false) is { } existing)
            return existing;

        EnsurePrivateDirectory(ipcDir);
        if (!OperatingSystem.IsWindows())
            EnsurePrivateDirectory(Path.GetDirectoryName(endpoint)!);

        Exception? lastError = null;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            cancel.ThrowIfCancellationRequested();
            if (await TryConnectDirectAsync(endpoint, FastConnectTimeout, cancel).ConfigureAwait(false) is { } connected)
                return connected;

            string? status = null;
            try
            {
                status = await SpawnDaemonAsync(definition, program, root, maxThreads, endpoint, lockPath, options, cancel).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e) { lastError = e; }

            var retries = status == BusyMarker ? 25 : 10;
            for (var r = 0; r < retries; r++)
            {
                cancel.ThrowIfCancellationRequested();
                if (await TryConnectDirectAsync(endpoint, FastConnectTimeout, cancel).ConfigureAwait(false) is { } ready)
                    return ready;
                await Task.Delay(Math.Min(15 * (r + 1), 50), cancel).ConfigureAwait(false);
            }
        }

        throw new IOException(lastError is not null ? $"共有言語サーバーに接続できませんでした: {lastError.Message}" : "共有言語サーバーに接続できませんでした", lastError);
    }

    public static int Run()
    {
        var ownSession = false;
        if (!OperatingSystem.IsWindows())
        {
            try { ownSession = setsid() == Environment.ProcessId; } catch { }
        }
        using var sighup = OperatingSystem.IsWindows() ? null : PosixSignalRegistration.Create(PosixSignal.SIGHUP, static ctx => ctx.Cancel = true);
        using var sigint = OperatingSystem.IsWindows() ? null : PosixSignalRegistration.Create(PosixSignal.SIGINT, static ctx => ctx.Cancel = true);

        LaunchSpec spec;
        try
        {
            using var reader = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
            spec = LaunchSpec.Parse(reader.ReadToEnd());
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }

        Programs.SearchPath = spec.SearchPath;
        var definition = new ServerDefinition("", spec.Command, new Dictionary<string, string>(), spec.InitializationOptions, spec.Settings, spec.Env);

        try
        {
            return RunDaemonAsync(definition, spec.Program, spec.Root, spec.MaxThreads, spec.Endpoint, spec.LockPath).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            try { Console.Error.WriteLine(e.Message); } catch { }
            return 1;
        }
        finally
        {
            if (ownSession) LspProcess.KillRemainingProcessGroup(Environment.ProcessId, Environment.ProcessId);
        }
    }

    static async Task<int> RunDaemonAsync(ServerDefinition definition, string program, string root, int maxThreads, string endpoint, string lockPath)
    {
        EnsurePrivateDirectory(Path.GetDirectoryName(lockPath)!);
        if (!OperatingSystem.IsWindows())
            EnsurePrivateDirectory(Path.GetDirectoryName(endpoint)!);

        FileStream? lockStream;
        try
        {
            lockStream = AcquireDaemonLock(lockPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Out.WriteLine(BusyMarker);
            Console.Out.Flush();
            DetachStdio();
            return 0;
        }

        using var acceptStop = new CancellationTokenSource();
        Socket? unixListener = null;
        NamedPipeServerStream? firstPipe = null;
        var cleanedUp = 0;

        try
        {
            if (!OperatingSystem.IsWindows())
            {
                DeleteQuietly(endpoint);
                unixListener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                unixListener.Bind(new UnixDomainSocketEndPoint(endpoint));
                File.SetUnixFileMode(endpoint, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                unixListener.Listen(64);
            }
            else
            {
                firstPipe = CreateFirstWindowsPipe(endpoint);
            }
        }
        catch
        {
            try { unixListener?.Dispose(); } catch { }
            try { firstPipe?.Dispose(); } catch { }
            try { lockStream.Dispose(); } catch { }
            throw;
        }

        NamedPipeServerStream? activeListeningPipe = firstPipe;
        var pipeGate = new Lock();

        void StopAccepting()
        {
            if (Interlocked.Exchange(ref cleanedUp, 1) != 0) return;
            try { acceptStop.Cancel(); } catch (ObjectDisposedException) { }
            if (!OperatingSystem.IsWindows())
            {
                DeleteQuietly(endpoint);
                try { unixListener?.Dispose(); } catch { }
            }
            else
            {
                NamedPipeServerStream? pending;
                lock (pipeGate) { pending = activeListeningPipe; activeListeningPipe = null; }
                try { pending?.Dispose(); } catch { }
            }
            try { lockStream?.Dispose(); } catch { }
            lockStream = null;
        }

        var mux = new LspMultiplexer(definition, program, root, maxThreads, onStopping: StopAccepting);
        using var sigterm = OperatingSystem.IsWindows() ? null : PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx =>
        {
            ctx.Cancel = true;
            _ = mux.ShutdownAsync();
        });

        Console.Out.WriteLine(ReadyMarker);
        Console.Out.Flush();
        DetachStdio();

        var acceptTask = !OperatingSystem.IsWindows()
            ? AcceptUnixLoopAsync(unixListener!, mux, acceptStop.Token)
            : AcceptWindowsLoopAsync(endpoint, pipeGate, () => { lock (pipeGate) return activeListeningPipe; }, next => { lock (pipeGate) activeListeningPipe = next; }, mux, acceptStop.Token);

        _ = WatchOrphanAsync(mux, acceptStop.Token);

        await mux.Done.ConfigureAwait(false);
        StopAccepting();
        await Task.WhenAny(acceptTask, Task.Delay(200)).ConfigureAwait(false);
        return 0;
    }

    static FileStream AcquireDaemonLock(string lockPath)
    {
        var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(lockPath, options);
    }

    static NamedPipeServerStream CreateFirstWindowsPipe(string pipeName)
    {
        for (var tries = 25; ; tries--)
        {
            try
            {
                return new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
            }
            catch (Exception e) when (tries > 1 && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(20);
            }
        }
    }

    static async Task AcceptUnixLoopAsync(Socket listener, LspMultiplexer mux, CancellationToken cancel)
    {
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                var clientSocket = await listener.AcceptAsync(cancel).ConfigureAwait(false);
                _ = Task.Run(async () =>
                {
                    await using var stream = new NetworkStream(clientSocket, ownsSocket: true);
                    await mux.ServeClientAsync(stream, stream).ConfigureAwait(false);
                });
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { }
    }

    static async Task AcceptWindowsLoopAsync(
        string pipeName,
        Lock pipeGate,
        Func<NamedPipeServerStream?> getCurrent,
        Action<NamedPipeServerStream?> setCurrent,
        LspMultiplexer mux,
        CancellationToken cancel)
    {
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                var current = getCurrent();
                if (current is null) return;
                await current.WaitForConnectionAsync(cancel).ConfigureAwait(false);
                var connected = current;

                NamedPipeServerStream? next = null;
                if (!cancel.IsCancellationRequested)
                {
                    try
                    {
                        next = new NamedPipeServerStream(
                            pipeName,
                            PipeDirection.InOut,
                            NamedPipeServerStream.MaxAllowedServerInstances,
                            PipeTransmissionMode.Byte,
                            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        lock (pipeGate) setCurrent(null);
                        _ = Task.Run(async () =>
                        {
                            await using (connected.ConfigureAwait(false))
                                await mux.ServeClientAsync(connected, connected).ConfigureAwait(false);
                        });
                        return;
                    }
                }
                lock (pipeGate)
                {
                    if (cancel.IsCancellationRequested) { next?.Dispose(); setCurrent(null); }
                    else setCurrent(next);
                }

                _ = Task.Run(async () =>
                {
                    await using (connected.ConfigureAwait(false))
                        await mux.ServeClientAsync(connected, connected).ConfigureAwait(false);
                });
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or IOException) { }
    }

    static async Task WatchOrphanAsync(LspMultiplexer mux, CancellationToken cancel)
    {
        try { await Task.Delay(OrphanTimeout, cancel).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        if (!mux.EverHadClient) await mux.ShutdownAsync().ConfigureAwait(false);
    }

    static async Task<LspConnection?> TryConnectDirectAsync(string endpoint, TimeSpan timeout, CancellationToken cancel)
    {
        if (!OperatingSystem.IsWindows())
        {
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                cts.CancelAfter(timeout);
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(endpoint), cts.Token).ConfigureAwait(false);
                var stream = new NetworkStream(socket, ownsSocket: true);
                return new LspConnection(stream, stream, async () =>
                {
                    try { await stream.DisposeAsync().ConfigureAwait(false); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
                });
            }
            catch (Exception e) when (e is SocketException or IOException or OperationCanceledException && !cancel.IsCancellationRequested)
            {
                socket.Dispose();
                return null;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
        else
        {
            var pipe = new NamedPipeClientStream(".", endpoint, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                cts.CancelAfter(timeout);
                await pipe.ConnectAsync(cts.Token).ConfigureAwait(false);
                return new LspConnection(pipe, pipe, async () =>
                {
                    try { await pipe.DisposeAsync().ConfigureAwait(false); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
                });
            }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException or OperationCanceledException && !cancel.IsCancellationRequested)
            {
                pipe.Dispose();
                return null;
            }
            catch
            {
                pipe.Dispose();
                throw;
            }
        }
    }

    static async Task<string> SpawnDaemonAsync(
        ServerDefinition definition,
        string program,
        string root,
        int maxThreads,
        string endpoint,
        string lockPath,
        LspDaemonOptions? options,
        CancellationToken cancel)
    {
        var command = options?.DaemonCommand ?? SelfCommand();
        var utf8 = new UTF8Encoding(false);
        var start = new ProcessStartInfo(command[0], command.Skip(1))
        {
            WorkingDirectory = Path.GetTempPath(),
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        var process = Process.Start(start) ?? throw new IOException("共有言語サーバーを起動できませんでした");
        var spec = new LaunchSpec(endpoint, lockPath, root, program, definition.Command, definition.InitializationOptions, definition.Settings, definition.Env, maxThreads, Programs.SearchPath);
        try
        {
            await process.StandardInput.WriteAsync(spec.ToJson()).ConfigureAwait(false);
            process.StandardInput.Close();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            cts.CancelAfter(StartupTimeout);
            var line = await process.StandardOutput.ReadLineAsync(cts.Token).ConfigureAwait(false);
            if (line is not (ReadyMarker or BusyMarker))
            {
                var err = "";
                try { err = await process.StandardError.ReadToEndAsync(cts.Token).ConfigureAwait(false); } catch { }
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                process.Dispose();
                throw new IOException(string.IsNullOrWhiteSpace(err) ? "共有言語サーバーの起動に失敗しました" : err.Trim());
            }

            try { process.StandardOutput.Close(); } catch { }
            try { process.StandardError.Close(); } catch { }
            _ = process.WaitForExitAsync().ContinueWith(_ => process.Dispose(), TaskScheduler.Default);
            return line;
        }
        catch
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            process.Dispose();
            throw;
        }
    }

    static string[] SelfCommand()
    {
        var exe = Environment.ProcessPath ?? throw new IOException("tue の実行ファイルが見つかりません");
        if (Environment.GetCommandLineArgs() is [var entry, ..] && entry.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !exe.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            return [exe, entry, DaemonArgument];
        return [exe, DaemonArgument];
    }

    internal static (string IpcDirectory, string Endpoint, string LockPath) ResolveEndpoint(string key, string? ipcDirectoryOverride = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            var uid = geteuid();
            var dir = ipcDirectoryOverride;
            if (string.IsNullOrEmpty(dir))
            {
                if (OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } xdg && Directory.Exists(xdg))
                    dir = Path.Combine(xdg, "tue-lsp");
                else
                    dir = Path.Combine(Path.GetTempPath(), $"tue-lsp-{uid}");
            }
            else
            {
                dir = Path.GetFullPath(dir);
            }

            var lockPath = Path.Combine(dir, $"{key}.lock");
            var socketPath = Path.Combine(dir, $"{key}.sock");
            if (Encoding.UTF8.GetByteCount(socketPath) > MaxUnixSocketPathBytes)
            {
                var shortDir = Path.Combine("/tmp", $"tue-{uid}");
                var scoped = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{dir}\0{key}")).AsSpan(0, 12));
                socketPath = Path.Combine(shortDir, $"{scoped}.sock");
            }
            return (dir, socketPath, lockPath);
        }
        else
        {
            var dir = ipcDirectoryOverride;
            if (string.IsNullOrEmpty(dir))
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                dir = local.Length > 0 ? Path.Combine(local, "tue", "lsp") : Path.Combine(Path.GetTempPath(), "tue-lsp");
            }
            else
            {
                dir = Path.GetFullPath(dir);
            }
            var scopeInput = $"{Environment.UserDomainName}\\{Environment.UserName}\0{dir.ToUpperInvariant()}";
            var scopeHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(scopeInput)).AsSpan(0, 6));
            return (dir, $"tue-lsp-{scopeHash}-{key}", Path.Combine(dir, $"{key}.lock"));
        }
    }

    static void EnsurePrivateDirectory(string dir)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(dir);
            return;
        }
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(dir, mode);
        var info = new DirectoryInfo(dir);
        if (info.LinkTarget is not null || (info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"安全でない IPC フォルダです: {dir}");
        File.SetUnixFileMode(dir, mode);
    }

    static void DeleteQuietly(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void DetachStdio()
    {
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                using var devNull = File.OpenHandle("/dev/null", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                var fd = (int)devNull.DangerousGetHandle();
                _ = dup2(fd, 0);
                _ = dup2(fd, 1);
                _ = dup2(fd, 2);
            }
            catch { }
        }
        else
        {
            try
            {
                Console.SetIn(TextReader.Null);
                Console.SetOut(TextWriter.Null);
                Console.SetError(TextWriter.Null);
            }
            catch { }
        }
    }

    sealed record LaunchSpec(
        string Endpoint,
        string LockPath,
        string Root,
        string Program,
        IReadOnlyList<string> Command,
        string? InitializationOptions,
        string? Settings,
        IReadOnlyDictionary<string, string>? Env,
        int MaxThreads,
        string SearchPath)
    {
        public string ToJson()
        {
            var command = new JsonArray([.. Command.Select(arg => (JsonNode?)JsonValue.Create(arg))]);
            var obj = new JsonObject
            {
                ["endpoint"] = Endpoint,
                ["lockPath"] = LockPath,
                ["root"] = Root,
                ["program"] = Program,
                ["command"] = command,
                ["maxThreads"] = MaxThreads,
                ["searchPath"] = SearchPath,
            };
            if (InitializationOptions is not null) obj["initializationOptions"] = InitializationOptions;
            if (Settings is not null) obj["settings"] = Settings;
            if (Env is { Count: > 0 })
            {
                var envObj = new JsonObject();
                foreach (var (k, v) in Env) envObj[k] = v;
                obj["env"] = envObj;
            }
            return obj.ToJsonString();
        }

        public static LaunchSpec Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var command = root.GetProperty("command").EnumerateArray().Select(item => item.GetString()!).ToArray();
            Dictionary<string, string>? env = null;
            if (root.TryGetProperty("env", out var envProp) && envProp.ValueKind == JsonValueKind.Object)
            {
                env = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var prop in envProp.EnumerateObject())
                    if (prop.Value.GetString() is { } val) env[prop.Name] = val;
            }
            return new LaunchSpec(
                root.GetProperty("endpoint").GetString()!,
                root.GetProperty("lockPath").GetString()!,
                root.GetProperty("root").GetString()!,
                root.GetProperty("program").GetString()!,
                command,
                root.TryGetProperty("initializationOptions", out var init) && init.ValueKind == JsonValueKind.String ? init.GetString() : null,
                root.TryGetProperty("settings", out var settings) && settings.ValueKind == JsonValueKind.String ? settings.GetString() : null,
                env,
                root.TryGetProperty("maxThreads", out var mt) && mt.TryGetInt32(out var maxThreads) ? maxThreads : 0,
                root.TryGetProperty("searchPath", out var searchPath) ? searchPath.GetString() ?? "" : "");
        }
    }

    [DllImport("libc")]
    static extern uint geteuid();

    [DllImport("libc")]
    static extern int setsid();

    [DllImport("libc", SetLastError = true)]
    static extern int dup2(int oldfd, int newfd);
}
