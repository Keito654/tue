using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace Tue.Lsp;

public sealed class RpcException(int code, string message) : IOException(message)
{
    public const int MethodNotFound = -32601, InvalidParams = -32602;
    public int Code => code;
}

/// <summary>JSON-RPC over two streams, in the framing of the Language Server Protocol.</summary>
public sealed class JsonRpc(Stream input, Stream output)
{
    const int MaxHeader = 4096;
    const int MaxContent = 128 * 1024 * 1024;

    static readonly JsonWriterOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 512 };

    readonly Channel<JsonObject> _outgoing = Channel.CreateUnbounded<JsonObject>(new() { SingleReader = true });
    readonly ConcurrentDictionary<int, (Action<JsonElement> Read, Action<Exception> Fail)> _pending = [];
    volatile IOException? _end;
    int _lastId;

    /// <summary>Answers a request of the other side, or throws an <see cref="RpcException"/>. Other messages go on while an answer takes longer.</summary>
    public required Func<string, JsonElement, Task<JsonNode?>> OnRequest { get; init; }
    public required Action<string, JsonElement> OnNotification { get; init; }

    /// <summary>Is true before the first request fails because of the end, while the task of <see cref="RunAsync"/> may complete after that.</summary>
    public bool HasEnded => _end is not null;

    /// <summary>Reads and writes until the connection ends, and returns the reason.</summary>
    public async Task<IOException> RunAsync()
    {
        _ = WriteAsync();
        try
        {
            await ReadAsync().ConfigureAwait(false);
            End(new IOException("言語サーバーとの接続が切れました"));
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { End(e as IOException ?? new IOException(e.Message, e)); }
        return _end!;
    }

    /// <summary>Closes the output, so that the other side knows that nothing follows, and fails every request that has no answer yet.</summary>
    public void End(IOException reason)
    {
        Interlocked.CompareExchange(ref _end, reason, null);
        _outgoing.Writer.TryComplete();
        foreach (var id in _pending.Keys) if (_pending.TryRemove(id, out var request)) request.Fail(_end!);
    }

    /// <remarks>Puts the message in line before it returns, so messages keep the order of the calls.</remarks>
    /// <exception cref="IOException">The other side gave an error, no answer in time, or one that cannot be read.</exception>
    /// <exception cref="OperationCanceledException">The caller or the other side gave the request up.</exception>
    public async Task<T> RequestAsync<T>(string method, JsonNode? parameters, Func<JsonElement, T> read, TimeSpan timeout, CancellationToken cancel = default)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var id = Interlocked.Increment(ref _lastId);
        _pending[id] = (Read, e => done.TrySetException(e));
        if (_end is { } end && _pending.TryRemove(id, out _)) throw end;
        Send(new() { ["id"] = id, ["method"] = method }, parameters);
        try { return await done.Task.WaitAsync(timeout, cancel).ConfigureAwait(false); }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            if (_pending.TryRemove(id, out _)) Notify("$/cancelRequest", new JsonObject { ["id"] = id });
            if (e is TimeoutException) throw new IOException("言語サーバーから答えがありません", e);
            throw;
        }

        void Read(JsonElement answer)
        {
            try { done.TrySetResult(read(answer)); }
            catch (Exception e) when (e is IOException || IsMalformed(e)) { done.TrySetException(e as IOException ?? new IOException("言語サーバーの答えを読めません", e)); }
        }
    }

    public void Notify(string method, JsonNode? parameters) => Send(new() { ["method"] = method }, parameters);

    void Send(JsonObject message, JsonNode? parameters = null)
    {
        message["jsonrpc"] = "2.0";
        if (parameters is not null) message["params"] = parameters;
        _outgoing.Writer.TryWrite(message);
    }

    async Task WriteAsync()
    {
        var content = new ArrayBufferWriter<byte>();
        try
        {
            await using (output.ConfigureAwait(false))
                await foreach (var message in _outgoing.Reader.ReadAllAsync().ConfigureAwait(false))
                    await WriteFrameAsync(output, message, content).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { /* The other side is gone. The reading side finds out why. */ }
    }

    internal static async Task WriteFrameAsync(Stream output, JsonObject message, ArrayBufferWriter<byte> content, CancellationToken cancel = default)
    {
        content.ResetWrittenCount();
        using (var json = new Utf8JsonWriter(content, Compact)) message.WriteTo(json);
        await output.WriteAsync(Encoding.ASCII.GetBytes($"Content-Length: {content.WrittenCount}\r\n\r\n"), cancel).ConfigureAwait(false);
        await output.WriteAsync(content.WrittenMemory, cancel).ConfigureAwait(false);
        await output.FlushAsync(cancel).ConfigureAwait(false);
    }

    async Task ReadAsync()
    {
        var reader = PipeReader.Create(input, new(bufferSize: 64 * 1024));
        while (true)
        {
            var read = await reader.ReadAsync().ConfigureAwait(false);
            var buffer = read.Buffer;
            while (Take(ref buffer) is { } message) Handle(message);
            if (read.IsCompleted && buffer.Length > 0) throw Unreadable(buffer);
            reader.AdvanceTo(buffer.Start, buffer.End);
            if (read.IsCompleted) return;
        }
    }

    internal static JsonElement? Take(ref ReadOnlySequence<byte> buffer)
    {
        // Whatever a server prints by mistake would otherwise wait for the rest of a header that never comes.
        var name = "Content-"u8;
        Span<byte> start = stackalloc byte[(int)Math.Min(name.Length, buffer.Length)];
        buffer.Slice(0, start.Length).CopyTo(start);
        if (!Ascii.EqualsIgnoreCase(start, name[..start.Length])) throw Unreadable(buffer);

        var reader = new SequenceReader<byte>(buffer);
        if (!reader.TryReadTo(out ReadOnlySequence<byte> header, "\r\n\r\n"u8)) return buffer.Length <= MaxHeader ? null : throw Unreadable(buffer);
        if (LengthIn(Encoding.ASCII.GetString(header)) is not { } length) throw Unreadable(buffer);
        if (reader.Remaining < length) return null;
        var content = buffer.Slice(reader.Position, length);
        buffer = buffer.Slice(content.End);
        try { return JsonElement.Parse(content.IsSingleSegment ? content.FirstSpan : content.ToArray()); }
        catch (JsonException e) { throw new IOException("言語サーバーの出力を読めません", e); }
    }

    static int? LengthIn(string header)
    {
        foreach (var line in header.Split("\r\n"))
            if (line.Split(':', 2) is [var name, var value] && name.Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                return int.TryParse(value, out var length) && length is >= 0 and <= MaxContent ? length : null;
        return null;
    }

    internal static IOException Unreadable(ReadOnlySequence<byte> buffer) => new($"言語サーバーの出力を読めません: {Encoding.UTF8.GetString(buffer.Slice(0, Math.Min(buffer.Length, 200)))}");

    void Handle(JsonElement message)
    {
        if (message.ValueKind != JsonValueKind.Object) throw new IOException("言語サーバーの出力を読めません");
        var parameters = message.TryGetProperty("params", out var given) ? given : default;
        var hasId = message.TryGetProperty("id", out var id);
        if (message.TryGetProperty("method", out var named) && named.ValueKind == JsonValueKind.String)
        {
            var method = named.GetString()!;
            if (hasId) _ = AnswerAsync(id, method, parameters);
            else
                try { OnNotification(method, parameters); }
                catch (Exception e) when (IsMalformed(e)) { /* Nobody waits for an answer. */ }
        }
        else if (hasId && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var number) && _pending.TryRemove(number, out var request))
        {
            if (message.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object) request.Fail(ErrorIn(error));
            else request.Read(message.TryGetProperty("result", out var result) ? result : default);
        }
    }

    async Task AnswerAsync(JsonElement id, string method, JsonElement parameters)
    {
        var reply = new JsonObject { ["id"] = JsonNode.Parse(id.GetRawText()) };
        try { reply["result"] = await OnRequest(method, parameters).ConfigureAwait(false); }
        catch (RpcException e) { reply["error"] = new JsonObject { ["code"] = e.Code, ["message"] = e.Message }; }
        catch (Exception e) when (IsMalformed(e)) { reply["error"] = new JsonObject { ["code"] = RpcException.InvalidParams, ["message"] = e.Message }; }
        Send(reply);
    }

    static Exception ErrorIn(JsonElement error)
    {
        var code = error.TryGetProperty("code", out var number) && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out var value) ? value : 0;
        // RequestCancelled, ContentModified and ServerCancelled: the answer would be out of date.
        if (code is -32800 or -32801 or -32802) return new OperationCanceledException();
        return new RpcException(code, error.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String ? message.GetString()! : "言語サーバーでエラーが起きました");
    }

    /// <summary>What reading a <see cref="JsonElement"/> throws when it is not as expected.</summary>
    internal static bool IsMalformed(Exception e) => e is InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException or FormatException or JsonException or ArgumentException;
}
