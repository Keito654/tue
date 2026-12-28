using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using Tue.Files;
using Tue.Text;

namespace Tue.App;

sealed class SingleInstance : IDisposable
{
    const int MaxMessageBytes = 1024 * 1024;
    const int ConnectTimeoutMs = 300;
    const int ExchangeTimeoutMs = 1000;
    const int ErrorFileNotFound = 2;

    static readonly byte[] AckBytes = "ok\n"u8.ToArray();
    static long _nextId;
    static long _lastStamp;

    readonly Workbench _workbench;
    readonly string _discoveryPath;
    readonly string _endpoint;
    readonly string? _socketPath;
    readonly Socket? _unixListener;
    readonly CancellationTokenSource _cts = new();
    int _disposed;

    SingleInstance(Workbench workbench, string discoveryPath, string endpoint, string? socketPath, Socket? unixListener, NamedPipeServerStream? initialPipe)
    {
        _workbench = workbench;
        _discoveryPath = discoveryPath;
        _endpoint = endpoint;
        _socketPath = socketPath;
        _unixListener = unixListener;
        _workbench.RootChanged += OnRootChanged;
        _workbench.Closing += Dispose;
        _workbench.Killed += OnKilled;
        WriteDiscoveryFile();
        if (unixListener is not null) _ = AcceptUnixAsync(unixListener, _cts.Token);
        else if (initialPipe is not null) _ = AcceptWindowsAsync(initialPipe, endpoint, _cts.Token);
    }

    public static IDisposable Host(Workbench workbench, string? settingsPath = null)
    {
        var instancesDir = InstancesDirectory(settingsPath ?? workbench.SettingsPath);
        var id = $"{Environment.ProcessId}-{Interlocked.Increment(ref _nextId):x}-{RandomNumberGenerator.GetHexString(8, lowercase: true)}";
        var discoveryPath = Path.Combine(instancesDir, $"{id}.json");
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var pipeName = $"tue-{id}";
                var initialPipe = CreatePipeServer(pipeName);
                try
                {
                    return new SingleInstance(workbench, discoveryPath, pipeName, null, null, initialPipe);
                }
                catch
                {
                    initialPipe.Dispose();
                    throw;
                }
            }

            // macOS caps sockaddr_un.sun_path at 104 bytes; SettingsPath can exceed that.
            var socketPath = Path.Combine(UnixSocketDirectory(), $"{id}.sock");
            DeleteQuietly(socketPath);
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                socket.Bind(new UnixDomainSocketEndPoint(socketPath));
                File.SetUnixFileMode(socketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                socket.Listen(16);
                return new SingleInstance(workbench, discoveryPath, socketPath, socketPath, socket, null);
            }
            catch
            {
                socket.Dispose();
                DeleteQuietly(socketPath);
                throw;
            }
        }
        catch (Exception e) when (e is IOException or SocketException or UnauthorizedAccessException)
        {
            DeleteQuietly(discoveryPath);
            return NoOpDisposable.Instance;
        }
    }

    public static bool ShouldReuse(bool reuseFlag, bool newWindowFlag, Func<bool> reuseWindowSetting, int targetCount)
        => !newWindowFlag && (reuseFlag || targetCount > 0 && reuseWindowSetting());

    public static bool TryOpenInExisting(string settingsPath, string currentDirectory, IReadOnlyList<string> targets)
    {
        currentDirectory = Path.GetFullPath(currentDirectory);
        var instancesDir = InstancesDirectory(settingsPath, currentDirectory);
        if (!Directory.Exists(instancesDir)) return false;

        string? explicitFolder = null;
        string? firstResolvedLocalPath = null;
        var resolvedTargets = new List<string>(targets.Count);
        foreach (var target in targets)
        {
            if (Features.TryResolveLocalTarget(currentDirectory, target, out var resolved, out var localPath))
            {
                firstResolvedLocalPath ??= localPath;
                if (explicitFolder is null && resolved == localPath && Directory.Exists(localPath))
                {
                    explicitFolder = localPath;
                    continue;
                }
            }
            resolvedTargets.Add(resolved);
        }

        var anchor = FileNames.Real(Path.GetFullPath(explicitFolder ?? firstResolvedLocalPath ?? currentDirectory));
        var candidates = ScanCandidates(instancesDir, anchor);
        if (candidates.Count == 0) return false;

        var payload = SerializeRequest(explicitFolder, resolvedTargets);
        foreach (var candidate in candidates)
        {
            var outcome = TrySendAsync(candidate, payload).GetAwaiter().GetResult();
            if (outcome == SendOutcome.Delivered) return true;
            if (outcome == SendOutcome.DeadEndpoint) CleanupDeadRecord(candidate);
        }
        return false;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _workbench.RootChanged -= OnRootChanged;
        _workbench.Closing -= Dispose;
        _workbench.Killed -= OnKilled;
        UnlinkFiles();
        try { _cts.Cancel(); }
        catch (ObjectDisposedException) { }
        try { _unixListener?.Dispose(); }
        catch (ObjectDisposedException) { }
        _cts.Dispose();
    }

    void OnKilled()
    {
        Interlocked.Exchange(ref _disposed, 1);
        UnlinkFiles();
        try { _cts.Cancel(); }
        catch (ObjectDisposedException) { }
        try { _unixListener?.Dispose(); }
        catch (ObjectDisposedException) { }
    }

    void UnlinkFiles()
    {
        DeleteQuietly(_discoveryPath);
        if (_socketPath is not null) DeleteQuietly(_socketPath);
    }

    void OnRootChanged()
    {
        if (Volatile.Read(ref _disposed) != 0 || _workbench.IsStopped) return;
        try { WriteDiscoveryFile(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (Volatile.Read(ref _disposed) != 0) UnlinkFiles();
    }

    void WriteDiscoveryFile()
    {
        var bytes = SerializeDiscovery(Environment.ProcessId, _workbench.Root, _endpoint, NextStamp());
        WritePrivateAtomic(_discoveryPath, bytes);
    }

    async Task AcceptUnixAsync(Socket listener, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var client = await listener.AcceptAsync(token).ConfigureAwait(false);
                _ = HandleClientAsync(new NetworkStream(client, ownsSocket: true), token);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { }
    }

    async Task AcceptWindowsAsync(NamedPipeServerStream initial, string pipeName, CancellationToken token)
    {
        NamedPipeServerStream? current = initial;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var pipe = current ?? CreatePipeServer(pipeName);
                current = null;
                try
                {
                    await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                }
                catch
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                    throw;
                }
                if (!token.IsCancellationRequested)
                {
                    try { current = CreatePipeServer(pipeName); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
                _ = HandleClientAsync(pipe, token);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or IOException) { }
        finally
        {
            if (current is not null) await current.DisposeAsync().ConfigureAwait(false);
        }
    }

    async Task HandleClientAsync(Stream stream, CancellationToken token)
    {
        try
        {
            await using (stream.ConfigureAwait(false))
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(ExchangeTimeoutMs);
                var line = await ReadLineAsync(stream, MaxMessageBytes, timeout.Token).ConfigureAwait(false);
                if (line is null || !TryParseRequest(line, out var request)) return;
                if (Volatile.Read(ref _disposed) != 0 || _workbench.IsStopped) return;
                _workbench.Post(() =>
                {
                    if (_workbench.IsStopped) return;
                    if (request.Folder is { Length: > 0 } folder && request.Targets.Length == 0 && !FileNames.IsSame(_workbench.Root, folder))
                        _workbench.OpenFolder(folder);
                    foreach (var target in request.Targets)
                        Features.Open(_workbench, target);
                });
                await stream.WriteAsync(AckBytes, timeout.Token).ConfigureAwait(false);
                await stream.FlushAsync(timeout.Token).ConfigureAwait(false);
                using var drain = CancellationTokenSource.CreateLinkedTokenSource(token);
                drain.CancelAfter(250);
                try { _ = await stream.ReadAsync(new byte[1], drain.Token).ConfigureAwait(false); }
                catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException) { }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException or ObjectDisposedException) { }
    }

    static List<InstanceRecord> ScanCandidates(string instancesDir, string anchor)
    {
        var candidates = new List<InstanceRecord>();
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(instancesDir, "*.json"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return candidates; }

        foreach (var file in files)
        {
            if (!TryReadDiscovery(file, out var record, out var invalidJson))
            {
                if (invalidJson) DeleteQuietly(file);
                continue;
            }
            if (!IsProcessAlive(record.Pid))
            {
                CleanupDeadRecord(record);
                continue;
            }
            if (FileNames.IsSameOrUnder(anchor, record.Root))
                candidates.Add(record);
        }

        candidates.Sort(static (a, b) =>
        {
            var depth = RootDepth(b.Root).CompareTo(RootDepth(a.Root));
            return depth != 0 ? depth : b.Updated.CompareTo(a.Updated);
        });
        return candidates;

        static int RootDepth(string root) => FileNames.Compose(Path.TrimEndingDirectorySeparator(root)).Length;
    }

    static async Task<SendOutcome> TrySendAsync(InstanceRecord candidate, byte[] payload)
    {
        if (OperatingSystem.IsWindows())
        {
            if (IsPipeMissing(candidate.Endpoint)) return SendOutcome.DeadEndpoint;
            using var pipe = new NamedPipeClientStream(".", candidate.Endpoint, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using (var connectTimeout = new CancellationTokenSource(ConnectTimeoutMs))
            {
                try
                {
                    await pipe.ConnectAsync(connectTimeout.Token).ConfigureAwait(false);
                }
                catch (Exception e) when (e is FileNotFoundException or UnauthorizedAccessException)
                {
                    return SendOutcome.DeadEndpoint;
                }
                catch (Exception e) when (e is OperationCanceledException or TimeoutException or IOException)
                {
                    return !IsProcessAlive(candidate.Pid) || IsPipeMissing(candidate.Endpoint) ? SendOutcome.DeadEndpoint : SendOutcome.TransientFailure;
                }
            }
            return await ExchangeAsync(pipe, candidate.Pid, payload).ConfigureAwait(false);
        }

        if (!Path.Exists(candidate.Endpoint)) return SendOutcome.DeadEndpoint;
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        using (var connectTimeout = new CancellationTokenSource(ConnectTimeoutMs))
        {
            try
            {
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(candidate.Endpoint), connectTimeout.Token).ConfigureAwait(false);
            }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.ConnectionRefused or SocketError.AddressNotAvailable || !Path.Exists(candidate.Endpoint))
            {
                return SendOutcome.DeadEndpoint;
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or IOException or ArgumentException)
            {
                return !IsProcessAlive(candidate.Pid) || !Path.Exists(candidate.Endpoint) ? SendOutcome.DeadEndpoint : SendOutcome.TransientFailure;
            }
        }
        using var stream = new NetworkStream(socket, ownsSocket: false);
        return await ExchangeAsync(stream, candidate.Pid, payload).ConfigureAwait(false);
    }

    static async Task<SendOutcome> ExchangeAsync(Stream stream, int pid, byte[] payload)
    {
        using var timeout = new CancellationTokenSource(ExchangeTimeoutMs);
        try
        {
            await stream.WriteAsync(payload, timeout.Token).ConfigureAwait(false);
            await stream.FlushAsync(timeout.Token).ConfigureAwait(false);
            var reply = await ReadLineAsync(stream, 64, timeout.Token).ConfigureAwait(false);
            return reply is not null && reply.AsSpan().SequenceEqual("ok"u8) ? SendOutcome.Delivered : SendOutcome.TransientFailure;
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            return !IsProcessAlive(pid) ? SendOutcome.DeadEndpoint : SendOutcome.TransientFailure;
        }
    }

    static async Task<byte[]?> ReadLineAsync(Stream stream, int maxBytes, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[1024];
        while (buffer.Length <= maxBytes)
        {
            var read = await stream.ReadAsync(chunk, token).ConfigureAwait(false);
            if (read == 0) return buffer.Length > 0 ? TrimCr(buffer.ToArray()) : null;
            var nl = Array.IndexOf(chunk, (byte)'\n', 0, read);
            if (nl >= 0)
            {
                buffer.Write(chunk, 0, nl);
                return buffer.Length <= maxBytes ? TrimCr(buffer.ToArray()) : null;
            }
            buffer.Write(chunk, 0, read);
        }
        return null;

        static byte[] TrimCr(byte[] bytes) => bytes is [.., (byte)'\r'] ? bytes[..^1] : bytes;
    }

    static byte[] SerializeDiscovery(int pid, string root, string endpoint, long updated)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("pid"u8, pid);
            writer.WriteString("root"u8, root);
            writer.WriteString("endpoint"u8, endpoint);
            writer.WriteNumber("updated"u8, updated);
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }

    static bool TryReadDiscovery(string filePath, out InstanceRecord record, out bool invalidJson)
    {
        record = default;
        invalidJson = false;
        byte[] bytes;
        try { bytes = File.ReadAllBytes(filePath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }

        try
        {
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("pid"u8, out var pidProp) || !pidProp.TryGetInt32(out var pid)
                || !root.TryGetProperty("root"u8, out var rootProp) || rootProp.GetString() is not { Length: > 0 } rootPath
                || !root.TryGetProperty("endpoint"u8, out var endpointProp) || endpointProp.GetString() is not { Length: > 0 } endpoint)
            {
                invalidJson = true;
                return false;
            }
            var updated = root.TryGetProperty("updated"u8, out var updatedProp) && updatedProp.TryGetInt64(out var ticks)
                ? ticks
                : SafeLastWriteTicks(filePath);
            record = new(filePath, pid, rootPath, endpoint, updated);
            return true;
        }
        catch (JsonException)
        {
            invalidJson = true;
            return false;
        }
    }

    static byte[] SerializeRequest(string? folder, IReadOnlyList<string> targets)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            if (folder is not null) writer.WriteString("folder"u8, folder);
            else writer.WriteNull("folder"u8);
            writer.WriteStartArray("targets"u8);
            foreach (var target in targets) writer.WriteStringValue(target);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    static bool TryParseRequest(byte[] utf8, out OpenRequest request)
    {
        request = default;
        try
        {
            using var doc = JsonDocument.Parse(utf8);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            string? folder = null;
            if (root.TryGetProperty("folder"u8, out var folderProp))
            {
                if (folderProp.ValueKind == JsonValueKind.String) folder = folderProp.GetString();
                else if (folderProp.ValueKind != JsonValueKind.Null) return false;
            }
            if (!root.TryGetProperty("targets"u8, out var targetsProp) || targetsProp.ValueKind != JsonValueKind.Array) return false;
            var targets = new List<string>();
            foreach (var item in targetsProp.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || item.GetString() is not { Length: > 0 } value) return false;
                targets.Add(value);
            }
            request = new(folder, [.. targets]);
            return true;
        }
        catch (JsonException) { return false; }
    }

    static string InstancesDirectory(string settingsPath, string? baseDirectory = null)
    {
        var full = baseDirectory is null ? Path.GetFullPath(settingsPath) : Path.GetFullPath(settingsPath, baseDirectory);
        return Path.Combine(Path.GetDirectoryName(FileNames.Canonical(full))!, "instances");
    }

    [UnsupportedOSPlatform("windows")]
    static string UnixSocketDirectory()
    {
        const UnixFileMode privateDir = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        var baseDir = Directory.Exists("/tmp") ? "/tmp" : Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        var dir = Path.Combine(baseDir, $"tue-{geteuid()}");
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir, privateDir);
        if (new DirectoryInfo(dir).LinkTarget is not null) throw new IOException($"Socket directory is a symbolic link: {dir}");
        File.SetUnixFileMode(dir, privateDir);
        return dir;
    }

    static bool IsOwnedSocketPath(string endpoint)
    {
        if (OperatingSystem.IsWindows() || !endpoint.EndsWith(".sock", StringComparison.Ordinal)) return false;
        if (Path.GetDirectoryName(endpoint) is not { } dir) return false;
        var uid = $"tue-{geteuid()}";
        return dir == $"/tmp/{uid}" || dir == $"/private/tmp/{uid}" || dir == Path.Combine(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), uid);
    }

    static NamedPipeServerStream CreatePipeServer(string pipeName) => new(
        pipeName,
        PipeDirection.InOut,
        NamedPipeServerStream.MaxAllowedServerInstances,
        PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    static bool IsPipeMissing(string pipeName)
        => !WaitNamedPipe($@"\\.\pipe\{pipeName}", 1) && Marshal.GetLastPInvokeError() == ErrorFileNotFound;

    static bool IsProcessAlive(int pid)
    {
        if (pid <= 0) return false;
        if (pid == Environment.ProcessId) return true;
        if (!OperatingSystem.IsWindows()) return kill(pid, 0) == 0;
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    static void CleanupDeadRecord(InstanceRecord record)
    {
        DeleteQuietly(record.FilePath);
        if (IsOwnedSocketPath(record.Endpoint)) DeleteQuietly(record.Endpoint);
    }

    static void WritePrivateAtomic(string path, byte[] content)
    {
        var dir = Path.GetDirectoryName(path)!;
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(dir);
        else Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var temp = Path.Combine(dir, $".{Path.GetRandomFileName()}.tmp");
        try
        {
            using (var stream = TextFile.CreatePrivate(temp))
                stream.Write(content);
            // Windows rejects moves while virus scanners hold a freshly written file open.
            for (var tries = 50; ; tries--)
            {
                try { File.Move(temp, path, overwrite: true); return; }
                catch (Exception e) when (OperatingSystem.IsWindows() && tries > 1 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(10); }
            }
        }
        finally { DeleteQuietly(temp); }
    }

    static long NextStamp()
    {
        var now = DateTime.UtcNow.Ticks;
        while (true)
        {
            var last = Volatile.Read(ref _lastStamp);
            var next = Math.Max(now, last + 1);
            if (Interlocked.CompareExchange(ref _lastStamp, next, last) == last) return next;
        }
    }

    static long SafeLastWriteTicks(string path)
    {
        try { return File.GetLastWriteTimeUtc(path).Ticks; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    static void DeleteQuietly(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    [DllImport("libc")]
    static extern uint geteuid();

    [DllImport("libc", SetLastError = true)]
    static extern int kill(int pid, int sig);

    [DllImport("kernel32.dll", EntryPoint = "WaitNamedPipeW", SetLastError = true, ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool WaitNamedPipe(string lpNamedPipeName, uint nTimeOut);

    readonly record struct InstanceRecord(string FilePath, int Pid, string Root, string Endpoint, long Updated);
    readonly record struct OpenRequest(string? Folder, string[] Targets);

    enum SendOutcome { Delivered, DeadEndpoint, TransientFailure }

    sealed class NoOpDisposable : IDisposable
    {
        public static readonly NoOpDisposable Instance = new();
        public void Dispose() { }
    }
}
