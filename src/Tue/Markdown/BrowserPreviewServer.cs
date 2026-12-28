using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tue.Files;

namespace Tue.Markdown;

sealed class BrowserPreviewServer : IDisposable
{
    const int MaxHeaderBytes = 16 * 1024;
    const long MaxAssetBytes = 20L * 1024 * 1024;
    static readonly TimeSpan HeaderTimeout = TimeSpan.FromSeconds(5);

    static readonly FrozenDictionary<string, (byte[] Bytes, string ContentType)> EmbeddedAssets =
        new Dictionary<string, (byte[] Bytes, string ContentType)>(StringComparer.Ordinal)
        {
            ["github-markdown-light.css"] = (LoadAsset("github-markdown-light.css"), "text/css; charset=utf-8"),
            ["github-markdown-dark.css"] = (LoadAsset("github-markdown-dark.css"), "text/css; charset=utf-8"),
            ["hljs-github.min.css"] = (LoadAsset("hljs-github.min.css"), "text/css; charset=utf-8"),
            ["hljs-github-dark.min.css"] = (LoadAsset("hljs-github-dark.min.css"), "text/css; charset=utf-8"),
            ["purify.min.js"] = (LoadAsset("purify.min.js"), "text/javascript; charset=utf-8"),
            ["highlight.min.js"] = (LoadAsset("highlight.min.js"), "text/javascript; charset=utf-8"),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    static readonly FrozenDictionary<string, string> ImageTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".gif"] = "image/gif",
            [".webp"] = "image/webp",
            [".svg"] = "image/svg+xml",
            [".avif"] = "image/avif",
            [".ico"] = "image/x-icon",
            [".bmp"] = "image/bmp",
        }.ToFrozenDictionary(StringComparer.Ordinal);

    readonly string _workspaceRoot;
    readonly string _token;
    readonly byte[] _tokenBytes;
    readonly TcpListener _listener;
    readonly CancellationTokenSource _cts = new();
    readonly ConcurrentDictionary<string, PreviewSnapshot> _snapshots = new(StringComparer.Ordinal);
    int _disposed;

    public BrowserPreviewServer(string workspaceRoot)
    {
        _workspaceRoot = FileNames.Real(Path.GetFullPath(workspaceRoot));
        _token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        _tokenBytes = Encoding.ASCII.GetBytes(_token);
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoopAsync(_cts.Token);
    }

    public int Port { get; }

    public string UrlOf(string id) => $"http://127.0.0.1:{Port}/{_token}/preview/{id}/";

    public string ApiUrlOf(string id) => $"http://127.0.0.1:{Port}/{_token}/api/preview/{id}";

    public void Set(string id, PreviewSnapshot snapshot) => _snapshots[id] = snapshot;

    public void Remove(string id) => _snapshots.TryRemove(id, out _);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { _cts.Cancel(); } catch (ObjectDisposedException) { }
        try { _listener.Stop(); } catch (SocketException) { } catch (ObjectDisposedException) { }
        _cts.Dispose();
    }

    async Task AcceptLoopAsync(CancellationToken cancel)
    {
        while (!cancel.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(cancel).ConfigureAwait(false); }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { break; }
            _ = HandleClientAsync(client, cancel);
        }
    }

    async Task HandleClientAsync(TcpClient client, CancellationToken serverCancel)
    {
        using (client)
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(serverCancel))
        {
            timeout.CancelAfter(HeaderTimeout);
            try
            {
                var stream = client.GetStream();
                var (status, requestLine) = await ReadRequestLineAsync(stream, timeout.Token).ConfigureAwait(false);
                if (status == 0) return;
                if (status != 200)
                {
                    await WriteResponseAsync(stream, status, "text/plain; charset=utf-8", [], headOnly: false, [], timeout.Token).ConfigureAwait(false);
                    return;
                }
                await DispatchAsync(stream, requestLine!, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or OperationCanceledException) { }
        }
    }

    async Task DispatchAsync(NetworkStream stream, string requestLine, CancellationToken cancel)
    {
        var parts = requestLine.Split(' ');
        if (parts.Length != 3 || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
        {
            await WriteResponseAsync(stream, 400, "text/plain; charset=utf-8", [], headOnly: false, [], cancel).ConfigureAwait(false);
            return;
        }
        var (method, target) = (parts[0], parts[1]);
        if (method is not ("GET" or "HEAD"))
        {
            await WriteResponseAsync(stream, 405, "text/plain; charset=utf-8", [], headOnly: false, ["Allow: GET, HEAD"], cancel).ConfigureAwait(false);
            return;
        }
        var headOnly = method == "HEAD";
        var cut = target.AsSpan().IndexOfAny('?', '#');
        var rawPath = cut >= 0 ? target[..cut] : target;
        if (!rawPath.StartsWith('/'))
        {
            await WriteResponseAsync(stream, 400, "text/plain; charset=utf-8", [], headOnly, [], cancel).ConfigureAwait(false);
            return;
        }

        var segments = rawPath[1..].Split('/');
        if (segments.Length < 2 || !ConstantTimeEquals(segments[0], _tokenBytes))
        {
            await WriteNotFoundAsync(stream, headOnly, cancel).ConfigureAwait(false);
            return;
        }

        var rest = segments[1..];
        if (rest is ["assets", var assetName])
        {
            if (!EmbeddedAssets.TryGetValue(assetName, out var asset))
            {
                await WriteNotFoundAsync(stream, headOnly, cancel).ConfigureAwait(false);
                return;
            }
            await WriteResponseAsync(stream, 200, asset.ContentType, asset.Bytes, headOnly,
                ["Cache-Control: public, max-age=3600", "X-Content-Type-Options: nosniff"], cancel).ConfigureAwait(false);
            return;
        }

        if (rest is ["api", "preview", var apiId])
        {
            if (!_snapshots.TryGetValue(apiId, out var snapshot))
            {
                await WriteNotFoundAsync(stream, headOnly, cancel).ConfigureAwait(false);
                return;
            }
            var body = JsonSerializer.SerializeToUtf8Bytes(MarkdownHtml.BuildPayload(snapshot), PreviewJson.Default.PreviewPayload);
            await WriteResponseAsync(stream, 200, "application/json; charset=utf-8", body, headOnly,
                ["Cache-Control: no-store", "X-Content-Type-Options: nosniff"], cancel).ConfigureAwait(false);
            return;
        }

        if (rest is ["preview", var redirectId])
        {
            if (!_snapshots.ContainsKey(redirectId))
            {
                await WriteNotFoundAsync(stream, headOnly, cancel).ConfigureAwait(false);
                return;
            }
            await WriteResponseAsync(stream, 302, "text/plain; charset=utf-8", [], headOnly,
                [$"Location: /{_token}/preview/{redirectId}/", "Cache-Control: no-store"], cancel).ConfigureAwait(false);
            return;
        }

        if (rest is ["preview", var pageId, ""])
        {
            if (!_snapshots.TryGetValue(pageId, out var snapshot))
            {
                await WriteNotFoundAsync(stream, headOnly, cancel).ConfigureAwait(false);
                return;
            }
            var nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            var html = MarkdownHtml.RenderPage(MarkdownHtml.BuildPayload(snapshot), $"/{_token}", $"/{_token}/api/preview/{pageId}", nonce);
            var body = Encoding.UTF8.GetBytes(html);
            var csp = $"Content-Security-Policy: default-src 'none'; script-src 'self' 'nonce-{nonce}' https://cdn.jsdelivr.net; style-src 'self' 'unsafe-inline'; img-src 'self' data: https: http:; font-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
            await WriteResponseAsync(stream, 200, "text/html; charset=utf-8", body, headOnly,
                ["Cache-Control: no-store", "X-Content-Type-Options: nosniff", csp], cancel).ConfigureAwait(false);
            return;
        }

        if (rest is ["preview", var assetId, .. var assetSegments] && assetSegments.Length > 0)
        {
            await ServeRelativeAssetAsync(stream, assetId, assetSegments, headOnly, cancel).ConfigureAwait(false);
            return;
        }

        await WriteNotFoundAsync(stream, headOnly, cancel).ConfigureAwait(false);
    }

    async Task ServeRelativeAssetAsync(NetworkStream stream, string id, string[] rawSegments, bool headOnly, CancellationToken cancel)
    {
        if (!_snapshots.TryGetValue(id, out var snapshot) || snapshot.BaseDirectory is null)
        {
            await WriteNotFoundAsync(stream, headOnly, cancel).ConfigureAwait(false);
            return;
        }

        var parts = new List<string>(rawSegments.Length);
        foreach (var raw in rawSegments)
        {
            if (raw.Length == 0)
            {
                await WriteNotFoundAsync(stream, headOnly, cancel).ConfigureAwait(false);
                return;
            }
            string part;
            try { part = Uri.UnescapeDataString(raw); }
            catch (UriFormatException)
            {
                await WriteResponseAsync(stream, 400, "text/plain; charset=utf-8", [], headOnly, [], cancel).ConfigureAwait(false);
                return;
            }
            if (part == ".") continue;
            if (part.Length == 0 || part == ".." || part.IndexOfAny(['/', '\\', '\0']) >= 0 || part.Any(char.IsControl)
                || Path.IsPathRooted(part) || (OperatingSystem.IsWindows() && part.Contains(':')))
            {
                await WriteNotFoundAsync(stream, headOnly, cancel).ConfigureAwait(false);
                return;
            }
            parts.Add(part);
        }
        if (parts.Count == 0)
        {
            await WriteNotFoundAsync(stream, headOnly, cancel).ConfigureAwait(false);
            return;
        }

        var candidate = Path.GetFullPath(Path.Combine([snapshot.BaseDirectory, .. parts]));
        var realPath = ResolveFinalPath(candidate);
        var realBase = FileNames.Real(snapshot.BaseDirectory);
        if (!FileNames.IsSameOrUnder(realPath, realBase) && !FileNames.IsSameOrUnder(realPath, _workspaceRoot))
        {
            await WriteNotFoundAsync(stream, headOnly, cancel).ConfigureAwait(false);
            return;
        }
        if (!File.Exists(realPath) || !ImageTypes.TryGetValue(Path.GetExtension(realPath).ToLowerInvariant(), out var contentType))
        {
            await WriteNotFoundAsync(stream, headOnly, cancel).ConfigureAwait(false);
            return;
        }

        byte[] bytes;
        long length;
        try
        {
            using var file = File.OpenRead(realPath);
            length = file.Length;
            if (length > MaxAssetBytes)
            {
                await WriteResponseAsync(stream, 413, "text/plain; charset=utf-8", [], headOnly, [], cancel).ConfigureAwait(false);
                return;
            }
            if (headOnly)
            {
                bytes = [];
            }
            else
            {
                bytes = new byte[length];
                await file.ReadExactlyAsync(bytes, cancel).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await WriteNotFoundAsync(stream, headOnly, cancel).ConfigureAwait(false);
            return;
        }

        string[] headers = ["Cache-Control: no-store", "X-Content-Type-Options: nosniff", "Content-Security-Policy: sandbox"];
        await WriteResponseAsync(stream, 200, contentType, bytes, headOnly, headers, cancel, contentLengthOverride: length).ConfigureAwait(false);
    }

    static string ResolveFinalPath(string path)
    {
        var resolved = FileNames.Real(path);
        try
        {
            if (File.ResolveLinkTarget(resolved, returnFinalTarget: true) is { } target)
                return FileNames.Real(target.FullName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return resolved;
    }

    static async Task<(int Status, string? RequestLine)> ReadRequestLineAsync(NetworkStream stream, CancellationToken cancel)
    {
        var buffer = new byte[MaxHeaderBytes];
        var total = 0;
        while (total < MaxHeaderBytes)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total, MaxHeaderBytes - total), cancel).ConfigureAwait(false);
            if (read == 0) return total == 0 ? (0, null) : (400, null);
            total += read;
            var span = buffer.AsSpan(0, total);
            var endOfHeaders = span.IndexOf("\r\n\r\n"u8);
            if (endOfHeaders >= 0)
            {
                var lineEnd = span.IndexOf("\r\n"u8);
                if (lineEnd <= 0) return (400, null);
                return (200, Encoding.ASCII.GetString(span[..lineEnd]));
            }
        }
        return (431, null);
    }

    static Task WriteNotFoundAsync(NetworkStream stream, bool headOnly, CancellationToken cancel)
        => WriteResponseAsync(stream, 404, "text/plain; charset=utf-8", [], headOnly, ["Cache-Control: no-store"], cancel);

    static async Task WriteResponseAsync(NetworkStream stream, int status, string contentType, byte[] body, bool headOnly, string[] extraHeaders, CancellationToken cancel, long? contentLengthOverride = null)
    {
        var reason = status switch
        {
            200 => "OK",
            302 => "Found",
            400 => "Bad Request",
            404 => "Not Found",
            405 => "Method Not Allowed",
            413 => "Payload Too Large",
            431 => "Request Header Fields Too Large",
            _ => "Error",
        };
        var length = contentLengthOverride ?? body.Length;
        var header = new StringBuilder();
        header.Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n");
        header.Append("Content-Type: ").Append(contentType).Append("\r\n");
        header.Append("Content-Length: ").Append(length).Append("\r\n");
        header.Append("Connection: close\r\n");
        foreach (var h in extraHeaders) header.Append(h).Append("\r\n");
        header.Append("\r\n");
        var headerBytes = Encoding.ASCII.GetBytes(header.ToString());
        await stream.WriteAsync(headerBytes, cancel).ConfigureAwait(false);
        if (!headOnly && body.Length > 0) await stream.WriteAsync(body, cancel).ConfigureAwait(false);
    }

    static bool ConstantTimeEquals(string candidate, byte[] expected)
    {
        var actual = Encoding.UTF8.GetBytes(candidate);
        return actual.Length == expected.Length && CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    static byte[] LoadAsset(string name)
    {
        using var stream = typeof(BrowserPreviewServer).Assembly.GetManifestResourceStream("markdown-preview/" + name)
            ?? throw new InvalidOperationException($"Missing embedded asset: {name}");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var bytes = memory.ToArray();
        if (bytes.Length == 0) throw new InvalidOperationException($"Empty embedded asset: {name}");
        return bytes;
    }
}
