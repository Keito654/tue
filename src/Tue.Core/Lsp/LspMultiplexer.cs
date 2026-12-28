using System.Buffers;
using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace Tue.Lsp;

public sealed class LspMultiplexer
{
    internal const string AttachedMethod = "$/tue/attached";
    internal const string ServerEndedMethod = "$/tue/serverEnded";
    internal const string RestartMethod = "$/tue/restart";
    internal const string RestartedMethod = "$/tue/restarted";

    static readonly TimeSpan LongestStart = TimeSpan.FromSeconds(30);
    static readonly TimeSpan FlushTimeout = TimeSpan.FromMilliseconds(500);

    enum UpstreamState { Idle, Starting, Ready, Failed, Stopping }

    sealed record ClientDocument(string Text, int ClientVersion);
    sealed record PendingClientRequest(ClientSession Client, JsonNode? ClientId, string Method);
    sealed record QueuedCommand(ClientSession Client, JsonNode? ClientId, string ClientKey, JsonNode? Parameters);

    sealed class DocumentState(string languageId, string text, int upstreamVersion, ClientSession activeOwner)
    {
        const int MaxHistory = 64;

        public string LanguageId { get; } = languageId;
        public string UpstreamText { get; set; } = text;
        public int UpstreamVersion { get; set; } = upstreamVersion;
        public ClientSession ActiveOwner { get; set; } = activeOwner;
        public Dictionary<ClientSession, ClientDocument> Clients { get; } = [];
        readonly Queue<(int UpstreamVersion, ClientSession Client, int ClientVersion)> _history = new();

        public void RecordVersion(int upstreamVersion, ClientSession client, int clientVersion)
        {
            _history.Enqueue((upstreamVersion, client, clientVersion));
            while (_history.Count > MaxHistory) _history.Dequeue();
        }

        public bool TryMapVersion(int upstreamVersion, ClientSession client, out int clientVersion)
        {
            foreach (var entry in _history)
                if (entry.UpstreamVersion == upstreamVersion && entry.Client == client)
                {
                    clientVersion = entry.ClientVersion;
                    return true;
                }
            clientVersion = 0;
            return false;
        }
    }

    sealed class ClientSession(RpcChannel channel)
    {
        public RpcChannel Channel { get; } = channel;
        public bool IsReady { get; set; }
        public bool IsRemoved { get; set; }
        public JsonNode? PendingInitId { get; set; }
        public Dictionary<string, int> PendingByClientId { get; } = new(StringComparer.Ordinal);
        public Dictionary<int, (JsonNode? UpstreamId, string Method)> PendingServerRequests { get; } = [];
        public HashSet<int> IgnoredServerRequests { get; } = [];
        public HashSet<string> OpenUris { get; } = new(StringComparer.Ordinal);
    }

    sealed class RpcChannel
    {
        readonly Stream _input;
        readonly Stream _output;
        readonly Channel<JsonObject> _outgoing = Channel.CreateUnbounded<JsonObject>(new() { SingleReader = true });
        readonly Task _writing;

        public RpcChannel(Stream input, Stream output)
        {
            (_input, _output) = (input, output);
            _writing = WriteAsync();
        }

        public void Send(JsonObject message)
        {
            message["jsonrpc"] = "2.0";
            _outgoing.Writer.TryWrite(message);
        }

        public void End() => _outgoing.Writer.TryComplete();

        public async Task FlushAndCloseAsync(CancellationToken cancel = default)
        {
            _outgoing.Writer.TryComplete();
            try { await _writing.WaitAsync(FlushTimeout, cancel).ConfigureAwait(false); }
            catch (Exception e) when (e is TimeoutException or OperationCanceledException) { }
            if (!ReferenceEquals(_input, _output))
                try { await _input.DisposeAsync().ConfigureAwait(false); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        }

        public async Task<IOException> ReadLoopAsync(Func<JsonElement, ValueTask> onMessage, CancellationToken cancel = default)
        {
            var reader = PipeReader.Create(_input, new(bufferSize: 64 * 1024));
            try
            {
                while (true)
                {
                    var read = await reader.ReadAsync(cancel).ConfigureAwait(false);
                    var buffer = read.Buffer;
                    while (JsonRpc.Take(ref buffer) is { } message)
                        try { await onMessage(message).ConfigureAwait(false); }
                        catch (Exception e) when (JsonRpc.IsMalformed(e)) { /* The messages after it still count. */ }
                    if (read.IsCompleted && buffer.Length > 0) return JsonRpc.Unreadable(buffer);
                    reader.AdvanceTo(buffer.Start, buffer.End);
                    if (read.IsCompleted) return new IOException("言語サーバーとの接続が切れました");
                }
            }
            catch (OperationCanceledException) { return new IOException("言語サーバーが終了しました"); }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { return e as IOException ?? new IOException(e.Message, e); }
            finally
            {
                try { await reader.CompleteAsync().ConfigureAwait(false); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
                if (!ReferenceEquals(_input, _output))
                    try { await _input.DisposeAsync().ConfigureAwait(false); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
            }
        }

        async Task WriteAsync()
        {
            var content = new ArrayBufferWriter<byte>();
            try
            {
                await using (_output.ConfigureAwait(false))
                    await foreach (var message in _outgoing.Reader.ReadAllAsync().ConfigureAwait(false))
                        await JsonRpc.WriteFrameAsync(_output, message, content).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        }
    }

    readonly ServerDefinition _definition;
    readonly string _program;
    readonly string _root;
    readonly int _maxThreads;
    readonly Action? _onStopping;
    readonly Lock _gate = new();
    readonly HashSet<ClientSession> _clients = [];
    readonly Dictionary<int, PendingClientRequest> _pendingClientRequests = [];
    readonly Queue<QueuedCommand> _queuedCommands = new();
    readonly Dictionary<string, DocumentState> _documents = new(StringComparer.Ordinal);
    readonly Dictionary<string, JsonObject> _diagnosticsCache = new(StringComparer.Ordinal);
    readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

    UpstreamState _state = UpstreamState.Idle;
    LspProcess? _upstreamProcess;
    RpcChannel? _upstreamChannel;
    CancellationTokenSource? _upstreamReadStop;
    ClientSession? _activeCommandClient;
    int _activeCommandUpstreamId;
    int _upstreamInitId;
    int _upstreamShutdownId;
    TaskCompletionSource? _shutdownReply;
    JsonNode? _cachedInitResult;
    SyncKind _syncKind = SyncKind.None;
    string? _lastSentConfig;
    string? _failureProblem;
    bool _everHadClient;
    int _nextUpstreamId;
    int _nextClientReqId;
    Task? _shutdownTask;

    public LspMultiplexer(ServerDefinition definition, string program, string root, int maxThreads = 0, Action? onStopping = null)
        => (_definition, _program, _root, _maxThreads, _onStopping) = (definition, program, root, maxThreads, onStopping);

    public Task Done => _done.Task;

    public bool EverHadClient
    {
        get { lock (_gate) return _everHadClient; }
    }

    public LspConnection? TryAttach()
    {
        var serverToClient = new Pipe();
        var clientToServer = new Pipe();
        var channel = new RpcChannel(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        ClientSession? client = null;
        string? failedProblem = null;
        lock (_gate)
        {
            if (_state == UpstreamState.Stopping)
            {
                serverToClient.Writer.Complete();
                clientToServer.Reader.Complete();
                return null;
            }
            if (_state == UpstreamState.Failed)
            {
                failedProblem = _failureProblem ?? "言語サーバーが終了しました";
            }
            else
            {
                client = RegisterClientLocked(channel);
            }
        }
        if (failedProblem is not null)
        {
            channel.Send(new JsonObject { ["method"] = AttachedMethod });
            channel.Send(new JsonObject { ["method"] = ServerEndedMethod, ["params"] = new JsonObject { ["problem"] = failedProblem } });
            _ = channel.FlushAndCloseAsync();
        }
        else
        {
            _ = RunClientSessionAsync(client!);
        }
        var clientInput = serverToClient.Reader.AsStream();
        var clientOutput = clientToServer.Writer.AsStream();
        return new LspConnection(clientInput, clientOutput, async () =>
        {
            try { await clientOutput.DisposeAsync().ConfigureAwait(false); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
            try { await clientInput.DisposeAsync().ConfigureAwait(false); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        });
    }

    public async Task ServeClientAsync(Stream input, Stream output)
    {
        var channel = new RpcChannel(input, output);
        ClientSession? client = null;
        string? failedProblem = null;
        lock (_gate)
        {
            if (_state == UpstreamState.Stopping)
            {
                client = null;
            }
            else if (_state == UpstreamState.Failed)
            {
                failedProblem = _failureProblem ?? "言語サーバーが終了しました";
            }
            else
            {
                client = RegisterClientLocked(channel);
            }
        }
        if (failedProblem is not null)
        {
            channel.Send(new JsonObject { ["method"] = AttachedMethod });
            channel.Send(new JsonObject { ["method"] = ServerEndedMethod, ["params"] = new JsonObject { ["problem"] = failedProblem } });
            await channel.FlushAndCloseAsync().ConfigureAwait(false);
            return;
        }
        if (client is null)
        {
            await channel.FlushAndCloseAsync().ConfigureAwait(false);
            return;
        }
        await RunClientSessionAsync(client).ConfigureAwait(false);
    }

    public async Task ShutdownAsync()
    {
        ClientSession[] remaining;
        lock (_gate)
        {
            if (_state == UpstreamState.Stopping) remaining = [];
            else
            {
                _state = UpstreamState.Stopping;
                remaining = [.. _clients];
                foreach (var client in remaining) client.IsRemoved = true;
                _clients.Clear();
                _pendingClientRequests.Clear();
                _queuedCommands.Clear();
                _activeCommandClient = null;
                _activeCommandUpstreamId = 0;
                _documents.Clear();
            }
        }
        await StopUpstreamAsync().ConfigureAwait(false);
        if (remaining.Length > 0)
            await Task.WhenAll(remaining.Select(client => client.Channel.FlushAndCloseAsync())).ConfigureAwait(false);
        _done.TrySetResult();
        await _done.Task.ConfigureAwait(false);
    }

    ClientSession RegisterClientLocked(RpcChannel channel)
    {
        var client = new ClientSession(channel);
        _clients.Add(client);
        _everHadClient = true;
        channel.Send(new JsonObject { ["method"] = AttachedMethod });
        return client;
    }

    async Task RunClientSessionAsync(ClientSession client)
    {
        try
        {
            await client.Channel.ReadLoopAsync(message => HandleClientMessageAsync(client, message)).ConfigureAwait(false);
        }
        finally
        {
            bool shouldShutdown;
            bool allGoneWhileStopping;
            lock (_gate)
            {
                shouldShutdown = RemoveClientLocked(client);
                allGoneWhileStopping = _state == UpstreamState.Stopping && _clients.Count == 0;
            }
            client.Channel.End();
            if (shouldShutdown)
            {
                await StopUpstreamAsync().ConfigureAwait(false);
                _done.TrySetResult();
            }
            else if (allGoneWhileStopping)
            {
                await StopUpstreamAsync().ConfigureAwait(false);
                _done.TrySetResult();
            }
        }
    }

    async ValueTask HandleClientMessageAsync(ClientSession client, JsonElement message)
    {
        if (message.ValueKind != JsonValueKind.Object) return;
        var hasId = message.TryGetProperty("id", out var id);
        var hasMethod = message.TryGetProperty("method", out var methodProp) && methodProp.ValueKind == JsonValueKind.String;
        var parameters = message.TryGetProperty("params", out var given) ? given : default;

        if (!hasMethod)
        {
            if (hasId) HandleClientResponse(client, id, message);
            return;
        }

        var method = methodProp.GetString()!;
        switch (method)
        {
            case "initialize" when hasId:
                HandleClientInitialize(client, id, parameters);
                return;
            case "initialized":
                HandleClientInitialized(client);
                return;
            case "workspace/didChangeConfiguration":
                HandleClientConfiguration(parameters);
                return;
            case "shutdown" when hasId:
                await HandleClientShutdownAsync(client, id).ConfigureAwait(false);
                return;
            case RestartMethod when hasId:
                await HandleClientRestartAsync(client, id).ConfigureAwait(false);
                return;
            case "exit":
                client.Channel.End();
                return;
            case "$/cancelRequest":
                HandleClientCancel(client, parameters);
                return;
            case "textDocument/didOpen":
                HandleDidOpen(client, parameters);
                return;
            case "textDocument/didChange":
                HandleDidChange(client, parameters);
                return;
            case "textDocument/didSave":
                HandleDidSave(client, parameters);
                return;
            case "textDocument/didClose":
                HandleDidClose(client, parameters);
                return;
            default:
                if (hasId) ForwardClientRequest(client, id, method, parameters);
                else ForwardClientNotification(method, parameters);
                return;
        }
    }

    void HandleClientInitialize(ClientSession client, JsonElement id, JsonElement parameters)
    {
        JsonObject? initParams = null;
        lock (_gate)
        {
            if (client.IsRemoved) return;
            switch (_state)
            {
                case UpstreamState.Ready:
                    client.Channel.Send(new JsonObject { ["id"] = CloneNode(id), ["result"] = _cachedInitResult?.DeepClone() });
                    return;
                case UpstreamState.Failed:
                    client.Channel.Send(new JsonObject { ["method"] = ServerEndedMethod, ["params"] = new JsonObject { ["problem"] = _failureProblem ?? "言語サーバーが終了しました" } });
                    client.Channel.End();
                    return;
                case UpstreamState.Stopping:
                    client.Channel.End();
                    return;
                case UpstreamState.Starting:
                    client.PendingInitId = CloneNode(id);
                    return;
                case UpstreamState.Idle:
                    _state = UpstreamState.Starting;
                    client.PendingInitId = CloneNode(id);
                    initParams = parameters.ValueKind == JsonValueKind.Object ? (JsonObject)JsonNode.Parse(parameters.GetRawText())! : new JsonObject();
                    initParams["processId"] = Environment.ProcessId;
                    break;
            }
        }
        if (initParams is not null) _ = Task.Run(() => StartUpstreamAsync(initParams));
    }

    async Task StartUpstreamAsync(JsonObject initParams)
    {
        LspProcess process;
        try { process = LspProcess.Start(_definition, _program, _root, _maxThreads); }
        catch (Exception e)
        {
            await FailUpstreamAsync(e.Message).ConfigureAwait(false);
            return;
        }

        var readStop = new CancellationTokenSource();
        var channel = new RpcChannel(process.Input, process.Output);
        int initId;
        lock (_gate)
        {
            if (_state != UpstreamState.Starting)
            {
                channel.End();
                readStop.Dispose();
                process.Dispose();
                return;
            }
            _upstreamProcess = process;
            _upstreamChannel = channel;
            _upstreamReadStop = readStop;
            initId = _upstreamInitId = Interlocked.Increment(ref _nextUpstreamId);
            channel.Send(new JsonObject { ["id"] = initId, ["method"] = "initialize", ["params"] = initParams });
        }

        // A child process spawned by the server may inherit stdout and keep it open after the server exits.
        _ = process.Process.WaitForExitAsync().ContinueWith(
            _ => Task.Delay(LspProcess.LongestStop).ContinueWith(_ => { try { readStop.Cancel(); } catch (ObjectDisposedException) { } }, TaskScheduler.Default),
            TaskScheduler.Default);

        _ = WatchInitializeTimeoutAsync(initId, readStop.Token);

        var end = await channel.ReadLoopAsync(HandleUpstreamMessageAsync, readStop.Token).ConfigureAwait(false);
        channel.End();

        UpstreamState state;
        lock (_gate) state = _state;
        if (state is UpstreamState.Stopping or UpstreamState.Failed)
        {
            // The stop closes the connection before the server has ended. Disposing of the process here would kill it in the middle of "exit".
            if (state == UpstreamState.Stopping) await StopUpstreamAsync().ConfigureAwait(false);
            process.Dispose();
            readStop.Dispose();
            return;
        }

        var problem = await process.FormatProblemAsync(end).ConfigureAwait(false);
        process.Dispose();
        readStop.Dispose();
        await FailUpstreamAsync(problem).ConfigureAwait(false);
    }

    async Task WatchInitializeTimeoutAsync(int initId, CancellationToken cancel)
    {
        try { await Task.Delay(LongestStart, cancel).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }

        bool timedOut;
        lock (_gate) timedOut = _state == UpstreamState.Starting && _upstreamInitId == initId;
        if (!timedOut) return;

        LspProcess? process;
        CancellationTokenSource? readStop;
        lock (_gate) (process, readStop) = (_upstreamProcess, _upstreamReadStop);
        var problem = process?.FormatProblem("言語サーバーから答えがありません") ?? "言語サーバーから答えがありません";
        try { readStop?.Cancel(); } catch (ObjectDisposedException) { }
        await FailUpstreamAsync(problem).ConfigureAwait(false);
    }

    void HandleClientInitialized(ClientSession client)
    {
        lock (_gate)
        {
            if (client.IsRemoved || _state != UpstreamState.Ready) return;
            client.IsReady = true;
            foreach (var diagParams in _diagnosticsCache.Values)
                client.Channel.Send(new JsonObject { ["method"] = "textDocument/publishDiagnostics", ["params"] = diagParams.DeepClone() });
        }
    }

    void HandleClientConfiguration(JsonElement parameters)
    {
        if (parameters.ValueKind == JsonValueKind.Undefined) return;
        var settingsElement = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("settings", out var s) ? s : parameters;
        var canonical = LspDaemon.CanonicalJson(settingsElement);
        lock (_gate)
        {
            if (_state != UpstreamState.Ready || _lastSentConfig == canonical) return;
            _lastSentConfig = canonical;
            _upstreamChannel!.Send(new JsonObject { ["method"] = "workspace/didChangeConfiguration", ["params"] = CloneNode(parameters) });
        }
    }

    async Task HandleClientShutdownAsync(ClientSession client, JsonElement id)
    {
        var replyId = CloneNode(id);
        bool shouldShutdown;
        lock (_gate) shouldShutdown = RemoveClientLocked(client);
        if (shouldShutdown) await StopUpstreamAsync().ConfigureAwait(false);
        client.Channel.Send(new JsonObject { ["id"] = replyId, ["result"] = null });
        if (shouldShutdown)
        {
            await client.Channel.FlushAndCloseAsync().ConfigureAwait(false);
            _done.TrySetResult();
        }
    }

    async Task HandleClientRestartAsync(ClientSession client, JsonElement id)
    {
        var replyId = CloneNode(id);
        ClientSession[] others;
        lock (_gate)
        {
            if (_state == UpstreamState.Stopping)
            {
                others = [];
            }
            else
            {
                _state = UpstreamState.Stopping;
                others = [.. _clients.Where(c => c != client)];
                foreach (var c in _clients) c.IsRemoved = true;
                _clients.Clear();
                _pendingClientRequests.Clear();
                _queuedCommands.Clear();
                _activeCommandClient = null;
                _activeCommandUpstreamId = 0;
                _documents.Clear();
            }
        }
        _onStopping?.Invoke();
        await StopUpstreamAsync().ConfigureAwait(false);
        client.Channel.Send(new JsonObject { ["id"] = replyId, ["result"] = true });
        foreach (var other in others)
            other.Channel.Send(new JsonObject { ["method"] = RestartedMethod });
        await Task.WhenAll([client.Channel.FlushAndCloseAsync(), .. others.Select(o => o.Channel.FlushAndCloseAsync())]).ConfigureAwait(false);
        _done.TrySetResult();
    }

    void HandleClientCancel(ClientSession client, JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("id", out var cancelId)) return;
        var key = CanonicalIdKey(cancelId);
        lock (_gate)
        {
            if (_state != UpstreamState.Ready) return;
            if (client.PendingByClientId.TryGetValue(key, out var upstreamId))
            {
                if (upstreamId > 0)
                    _upstreamChannel!.Send(new JsonObject { ["method"] = "$/cancelRequest", ["params"] = new JsonObject { ["id"] = upstreamId } });
                else
                    client.PendingByClientId.Remove(key);
            }
        }
    }

    void HandleDidOpen(ClientSession client, JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("textDocument", out var td) || td.ValueKind != JsonValueKind.Object) return;
        if (!td.TryGetProperty("uri", out var uriProp) || uriProp.GetString() is not { } uri) return;
        var languageId = td.TryGetProperty("languageId", out var langProp) ? langProp.GetString() ?? "" : "";
        var version = td.TryGetProperty("version", out var verProp) && verProp.TryGetInt32(out var v) ? v : 0;
        var text = td.TryGetProperty("text", out var textProp) ? textProp.GetString() ?? "" : "";

        lock (_gate)
        {
            if (client.IsRemoved || _state != UpstreamState.Ready) return;
            client.OpenUris.Add(uri);
            if (!_documents.TryGetValue(uri, out var doc))
            {
                doc = new DocumentState(languageId, text, upstreamVersion: 1, activeOwner: client);
                doc.Clients[client] = new ClientDocument(text, version);
                doc.RecordVersion(1, client, version);
                _documents[uri] = doc;
                _upstreamChannel!.Send(new JsonObject
                {
                    ["method"] = "textDocument/didOpen",
                    ["params"] = new JsonObject
                    {
                        ["textDocument"] = new JsonObject
                        {
                            ["uri"] = uri,
                            ["languageId"] = languageId,
                            ["version"] = 1,
                            ["text"] = text,
                        },
                    },
                });
            }
            else
            {
                doc.Clients[client] = new ClientDocument(text, version);
                if (doc.UpstreamText != text) SyncUpstreamTextLocked(uri, doc, client, version, text);
                else
                {
                    doc.ActiveOwner = client;
                    doc.RecordVersion(doc.UpstreamVersion, client, version);
                }
            }
        }
    }

    void HandleDidChange(ClientSession client, JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object
            || !parameters.TryGetProperty("textDocument", out var td) || td.ValueKind != JsonValueKind.Object
            || !td.TryGetProperty("uri", out var uriProp) || uriProp.GetString() is not { } uri
            || !parameters.TryGetProperty("contentChanges", out var changes) || changes.ValueKind != JsonValueKind.Array)
            return;
        var version = td.TryGetProperty("version", out var verProp) && verProp.TryGetInt32(out var v) ? v : 0;

        lock (_gate)
        {
            if (client.IsRemoved || _state != UpstreamState.Ready) return;
            if (!_documents.TryGetValue(uri, out var doc) || !doc.Clients.TryGetValue(client, out var clientDoc)) return;
            var oldText = clientDoc.Text;
            var newText = ApplyContentChanges(oldText, changes);
            doc.Clients[client] = new ClientDocument(newText, version);
            if (_syncKind == SyncKind.None)
            {
                doc.UpstreamText = newText;
                doc.ActiveOwner = client;
                return;
            }
            if (_syncKind == SyncKind.Incremental && doc.UpstreamText == oldText)
            {
                doc.UpstreamVersion++;
                doc.UpstreamText = newText;
                doc.ActiveOwner = client;
                doc.RecordVersion(doc.UpstreamVersion, client, version);
                _upstreamChannel!.Send(new JsonObject
                {
                    ["method"] = "textDocument/didChange",
                    ["params"] = new JsonObject
                    {
                        ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = doc.UpstreamVersion },
                        ["contentChanges"] = CloneNode(changes),
                    },
                });
            }
            else if (doc.UpstreamText != newText)
            {
                SyncUpstreamTextLocked(uri, doc, client, version, newText);
            }
            else
            {
                doc.RecordVersion(doc.UpstreamVersion, client, version);
            }
        }
    }

    void HandleDidSave(ClientSession client, JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object) return;
        lock (_gate)
        {
            if (client.IsRemoved || _state != UpstreamState.Ready) return;
            if (parameters.TryGetProperty("textDocument", out var td) && td.ValueKind == JsonValueKind.Object
                && td.TryGetProperty("uri", out var uriProp) && uriProp.GetString() is { } uri
                && parameters.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String && textProp.GetString() is { } savedText
                && _documents.TryGetValue(uri, out var doc))
            {
                var clientVer = doc.Clients.TryGetValue(client, out var existing) ? existing.ClientVersion : 0;
                doc.Clients[client] = new ClientDocument(savedText, clientVer);
            }
            EnsureDocumentSyncedLocked(client, parameters);
            _upstreamChannel!.Send(new JsonObject { ["method"] = "textDocument/didSave", ["params"] = CloneNode(parameters) });
        }
    }

    void HandleDidClose(ClientSession client, JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object
            || !parameters.TryGetProperty("textDocument", out var td) || td.ValueKind != JsonValueKind.Object
            || !td.TryGetProperty("uri", out var uriProp) || uriProp.GetString() is not { } uri)
            return;
        lock (_gate)
        {
            if (client.IsRemoved || _state != UpstreamState.Ready) return;
            CloseClientDocumentLocked(client, uri, notifyUpstream: true);
        }
    }

    void ForwardClientRequest(ClientSession client, JsonElement id, string method, JsonElement parameters)
    {
        lock (_gate)
        {
            if (client.IsRemoved) return;
            if (_state != UpstreamState.Ready)
            {
                client.Channel.Send(new JsonObject
                {
                    ["id"] = CloneNode(id),
                    ["error"] = new JsonObject { ["code"] = -32002, ["message"] = "言語サーバーの準備ができていません" },
                });
                return;
            }

            var clientId = CloneNode(id);
            var clientKey = CanonicalIdKey(id);
            if (method == "workspace/executeCommand")
            {
                var clonedParams = parameters.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null) ? CloneNode(parameters) : null;
                if (_activeCommandClient is not null)
                {
                    client.PendingByClientId[clientKey] = -1;
                    _queuedCommands.Enqueue(new QueuedCommand(client, clientId, clientKey, clonedParams));
                    return;
                }
                DispatchExecuteCommandLocked(client, clientId, clientKey, clonedParams);
                return;
            }

            EnsureDocumentSyncedLocked(client, parameters);
            var upstreamId = Interlocked.Increment(ref _nextUpstreamId);
            _pendingClientRequests[upstreamId] = new PendingClientRequest(client, clientId, method);
            client.PendingByClientId[clientKey] = upstreamId;
            var outgoing = new JsonObject { ["id"] = upstreamId, ["method"] = method };
            if (parameters.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null)) outgoing["params"] = CloneNode(parameters);
            _upstreamChannel!.Send(outgoing);
        }
    }

    void DispatchExecuteCommandLocked(ClientSession client, JsonNode? clientId, string clientKey, JsonNode? parameters)
    {
        var upstreamId = Interlocked.Increment(ref _nextUpstreamId);
        _activeCommandClient = client;
        _activeCommandUpstreamId = upstreamId;
        _pendingClientRequests[upstreamId] = new PendingClientRequest(client, clientId, "workspace/executeCommand");
        client.PendingByClientId[clientKey] = upstreamId;
        var outgoing = new JsonObject { ["id"] = upstreamId, ["method"] = "workspace/executeCommand" };
        if (parameters is not null) outgoing["params"] = parameters;
        _upstreamChannel!.Send(outgoing);
    }

    void AdvanceCommandQueueLocked()
    {
        _activeCommandClient = null;
        _activeCommandUpstreamId = 0;
        if (_state != UpstreamState.Ready) return;
        while (_queuedCommands.TryDequeue(out var next))
        {
            if (next.Client.IsRemoved) continue;
            if (!next.Client.PendingByClientId.TryGetValue(next.ClientKey, out var marker) || marker != -1)
            {
                next.Client.Channel.Send(new JsonObject
                {
                    ["id"] = next.ClientId,
                    ["error"] = new JsonObject { ["code"] = -32800, ["message"] = "Request cancelled" },
                });
                continue;
            }
            DispatchExecuteCommandLocked(next.Client, next.ClientId, next.ClientKey, next.Parameters);
            return;
        }
    }

    void ForwardClientNotification(string method, JsonElement parameters)
    {
        lock (_gate)
        {
            if (_state != UpstreamState.Ready) return;
            var outgoing = new JsonObject { ["method"] = method };
            if (parameters.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null)) outgoing["params"] = CloneNode(parameters);
            _upstreamChannel!.Send(outgoing);
        }
    }

    void HandleClientResponse(ClientSession client, JsonElement id, JsonElement message)
    {
        if (id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var muxReqId)) return;
        lock (_gate)
        {
            if (client.IgnoredServerRequests.Remove(muxReqId)) return;
            if (!client.PendingServerRequests.Remove(muxReqId, out var pending)) return;
            if (_state != UpstreamState.Ready) return;
            var reply = new JsonObject { ["id"] = pending.UpstreamId };
            if (message.TryGetProperty("error", out var error)) reply["error"] = CloneNode(error);
            else reply["result"] = message.TryGetProperty("result", out var result) ? CloneNode(result) : null;
            _upstreamChannel!.Send(reply);
        }
    }

    void EnsureDocumentSyncedLocked(ClientSession client, JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object
            || !parameters.TryGetProperty("textDocument", out var td) || td.ValueKind != JsonValueKind.Object
            || !td.TryGetProperty("uri", out var uriProp) || uriProp.GetString() is not { } uri)
            return;
        if (_documents.TryGetValue(uri, out var doc) && doc.Clients.TryGetValue(client, out var clientDoc) && doc.UpstreamText != clientDoc.Text)
            SyncUpstreamTextLocked(uri, doc, client, clientDoc.ClientVersion, clientDoc.Text);
    }

    void SyncUpstreamTextLocked(string uri, DocumentState doc, ClientSession client, int clientVersion, string targetText)
    {
        if (_syncKind == SyncKind.None)
        {
            doc.UpstreamText = targetText;
            doc.ActiveOwner = client;
            return;
        }
        JsonObject change;
        if (_syncKind == SyncKind.Incremental)
        {
            var (endLine, endChar) = EndPosition(doc.UpstreamText);
            change = new JsonObject
            {
                ["range"] = new JsonObject
                {
                    ["start"] = new JsonObject { ["line"] = 0, ["character"] = 0 },
                    ["end"] = new JsonObject { ["line"] = endLine, ["character"] = endChar },
                },
                ["text"] = targetText,
            };
        }
        else
        {
            change = new JsonObject { ["text"] = targetText };
        }
        doc.UpstreamVersion++;
        doc.UpstreamText = targetText;
        doc.ActiveOwner = client;
        doc.RecordVersion(doc.UpstreamVersion, client, clientVersion);
        _upstreamChannel!.Send(new JsonObject
        {
            ["method"] = "textDocument/didChange",
            ["params"] = new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = doc.UpstreamVersion },
                ["contentChanges"] = new JsonArray(change),
            },
        });
    }

    void CloseClientDocumentLocked(ClientSession client, string uri, bool notifyUpstream)
    {
        client.OpenUris.Remove(uri);
        if (!_documents.TryGetValue(uri, out var doc) || !doc.Clients.Remove(client)) return;
        if (doc.Clients.Count == 0)
        {
            _documents.Remove(uri);
            if (notifyUpstream && _state == UpstreamState.Ready)
            {
                _upstreamChannel!.Send(new JsonObject
                {
                    ["method"] = "textDocument/didClose",
                    ["params"] = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri } },
                });
            }
        }
        else if (doc.ActiveOwner == client)
        {
            var (nextClient, nextDoc) = doc.Clients.First();
            if (notifyUpstream && _state == UpstreamState.Ready && doc.UpstreamText != nextDoc.Text)
                SyncUpstreamTextLocked(uri, doc, nextClient, nextDoc.ClientVersion, nextDoc.Text);
            else
                doc.ActiveOwner = nextClient;
        }
    }

    bool RemoveClientLocked(ClientSession client)
    {
        if (client.IsRemoved) return false;
        client.IsRemoved = true;
        _clients.Remove(client);

        var isLast = _clients.Count == 0 && _everHadClient && _state is not (UpstreamState.Stopping or UpstreamState.Failed);
        if (isLast) _state = UpstreamState.Stopping;

        var releasedActiveCommand = _activeCommandClient == client;
        foreach (var (_, upstreamId) in client.PendingByClientId)
        {
            if (upstreamId <= 0) continue;
            _pendingClientRequests.Remove(upstreamId);
            if (!isLast && _state == UpstreamState.Ready)
                _upstreamChannel!.Send(new JsonObject { ["method"] = "$/cancelRequest", ["params"] = new JsonObject { ["id"] = upstreamId } });
        }
        client.PendingByClientId.Clear();

        foreach (var (_, pending) in client.PendingServerRequests)
        {
            if (!isLast && _state == UpstreamState.Ready)
            {
                var fallback = pending.Method == "workspace/applyEdit"
                    ? new JsonObject { ["id"] = pending.UpstreamId, ["result"] = new JsonObject { ["applied"] = false } }
                    : new JsonObject { ["id"] = pending.UpstreamId, ["result"] = null };
                _upstreamChannel!.Send(fallback);
            }
        }
        client.PendingServerRequests.Clear();
        client.IgnoredServerRequests.Clear();

        if (releasedActiveCommand) AdvanceCommandQueueLocked();

        foreach (var uri in client.OpenUris.ToArray())
            CloseClientDocumentLocked(client, uri, notifyUpstream: !isLast);

        return isLast;
    }

    ValueTask HandleUpstreamMessageAsync(JsonElement message)
    {
        if (message.ValueKind != JsonValueKind.Object) return ValueTask.CompletedTask;
        var hasId = message.TryGetProperty("id", out var id);
        var hasMethod = message.TryGetProperty("method", out var methodProp) && methodProp.ValueKind == JsonValueKind.String;
        var parameters = message.TryGetProperty("params", out var given) ? given : default;

        if (!hasMethod)
        {
            if (hasId) HandleUpstreamResponse(id, message);
            return ValueTask.CompletedTask;
        }

        var method = methodProp.GetString()!;
        if (hasId) HandleUpstreamRequest(id, method, parameters);
        else HandleUpstreamNotification(method, parameters);
        return ValueTask.CompletedTask;
    }

    void HandleUpstreamResponse(JsonElement id, JsonElement message)
    {
        if (id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var upstreamId)) return;

        string? initError = null;
        lock (_gate)
        {
            if (upstreamId == _upstreamShutdownId && _shutdownReply is { } shutdownReply)
            {
                shutdownReply.TrySetResult();
                return;
            }
            if (upstreamId == _upstreamInitId && _state == UpstreamState.Starting)
            {
                if (message.TryGetProperty("error", out var err))
                {
                    foreach (var client in _clients)
                    {
                        if (client.PendingInitId is not { } clientId) continue;
                        client.PendingInitId = null;
                        client.Channel.Send(new JsonObject { ["id"] = clientId, ["error"] = CloneNode(err) });
                    }
                    initError = err.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String ? msg.GetString()! : "言語サーバーでエラーが起きました";
                }
                else
                {
                    var result = message.TryGetProperty("result", out var res) ? res : default;
                    ServerCapabilities capabilities;
                    try { capabilities = Protocol.ReadCapabilities(result); }
                    catch (Exception)
                    {
                        foreach (var client in _clients)
                        {
                            if (client.PendingInitId is not { } clientId) continue;
                            client.PendingInitId = null;
                            client.Channel.Send(new JsonObject { ["id"] = clientId, ["result"] = CloneNode(result) });
                        }
                        initError = "言語サーバーの答えを読めません";
                        goto FinishInit;
                    }
                    _syncKind = capabilities.Sync;
                    _cachedInitResult = CloneNode(result);
                    _state = UpstreamState.Ready;
                    _upstreamChannel!.Send(new JsonObject { ["method"] = "initialized", ["params"] = new JsonObject() });
                    if (_definition.Settings is { } settings)
                    {
                        _lastSentConfig = LspDaemon.CanonicalJson(settings);
                        _upstreamChannel.Send(new JsonObject { ["method"] = "workspace/didChangeConfiguration", ["params"] = new JsonObject { ["settings"] = JsonNode.Parse(settings) } });
                    }
                    foreach (var client in _clients)
                    {
                        if (client.PendingInitId is not { } clientId) continue;
                        client.PendingInitId = null;
                        client.Channel.Send(new JsonObject { ["id"] = clientId, ["result"] = _cachedInitResult?.DeepClone() });
                    }
                    return;
                }
            }
            else
            {
                var finishedActiveCommand = upstreamId == _activeCommandUpstreamId;
                var hadPending = _pendingClientRequests.Remove(upstreamId, out var pending);
                if (finishedActiveCommand) AdvanceCommandQueueLocked();
                if (!hadPending || pending is null) return;

                var key = CanonicalIdKey(pending.ClientId);
                if (pending.Client.PendingByClientId.TryGetValue(key, out var mapped) && mapped == upstreamId)
                    pending.Client.PendingByClientId.Remove(key);
                if (pending.Client.IsRemoved) return;
                var reply = new JsonObject { ["id"] = pending.ClientId };
                if (message.TryGetProperty("error", out var error)) reply["error"] = CloneNode(error);
                else reply["result"] = message.TryGetProperty("result", out var result) ? CloneNode(result) : null;
                pending.Client.Channel.Send(reply);
                return;
            }
            FinishInit:;
        }

        if (initError is not null) _ = FailUpstreamAsync(initError);
    }

    void HandleUpstreamRequest(JsonElement id, string method, JsonElement parameters)
    {
        var upstreamId = CloneNode(id);
        lock (_gate)
        {
            if (_state is UpstreamState.Stopping or UpstreamState.Failed || _upstreamChannel is null) return;
            switch (method)
            {
                case "workspace/configuration":
                    try
                    {
                        var items = parameters.GetProperty("items").EnumerateArray()
                            .Select(item => ServerCatalog.Section(_definition.Settings, item.TryGetProperty("section", out var section) ? section.GetString() : null));
                        _upstreamChannel.Send(new JsonObject { ["id"] = upstreamId, ["result"] = new JsonArray([.. items]) });
                    }
                    catch (Exception e) when (JsonRpc.IsMalformed(e))
                    {
                        _upstreamChannel.Send(new JsonObject { ["id"] = upstreamId, ["error"] = new JsonObject { ["code"] = RpcException.InvalidParams, ["message"] = e.Message } });
                    }
                    return;
                case "workspace/workspaceFolders":
                    _upstreamChannel.Send(new JsonObject
                    {
                        ["id"] = upstreamId,
                        ["result"] = new JsonArray(new JsonObject { ["uri"] = DocumentUri.From(_root), ["name"] = Path.GetFileName(_root) }),
                    });
                    return;
                case "workspace/applyEdit":
                    var target = _activeCommandClient is { IsRemoved: false } active ? active : null;
                    if (target is null)
                    {
                        _upstreamChannel.Send(new JsonObject { ["id"] = upstreamId, ["result"] = new JsonObject { ["applied"] = false } });
                        return;
                    }
                    var muxReqId = Interlocked.Increment(ref _nextClientReqId);
                    target.PendingServerRequests[muxReqId] = (upstreamId, method);
                    var forwarded = new JsonObject { ["id"] = muxReqId, ["method"] = method };
                    if (parameters.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null)) forwarded["params"] = CloneNode(parameters);
                    target.Channel.Send(forwarded);
                    return;
                case "workspace/diagnostic/refresh":
                    foreach (var client in _clients)
                    {
                        if (!client.IsReady) continue;
                        var refreshId = Interlocked.Increment(ref _nextClientReqId);
                        client.IgnoredServerRequests.Add(refreshId);
                        client.Channel.Send(new JsonObject { ["id"] = refreshId, ["method"] = method });
                    }
                    _upstreamChannel.Send(new JsonObject { ["id"] = upstreamId, ["result"] = null });
                    return;
                case "client/registerCapability" or "client/unregisterCapability" or "window/workDoneProgress/create":
                    _upstreamChannel.Send(new JsonObject { ["id"] = upstreamId, ["result"] = null });
                    return;
                default:
                    _upstreamChannel.Send(new JsonObject { ["id"] = upstreamId, ["error"] = new JsonObject { ["code"] = RpcException.MethodNotFound, ["message"] = method } });
                    return;
            }
        }
    }

    void HandleUpstreamNotification(string method, JsonElement parameters)
    {
        if (method == "textDocument/publishDiagnostics")
        {
            if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("uri", out var uriProp) || uriProp.GetString() is not { } uri) return;
            int? upstreamVersion = parameters.TryGetProperty("version", out var verProp) && verProp.ValueKind == JsonValueKind.Number && verProp.TryGetInt32(out var v) ? v : null;
            var stripped = (JsonObject)JsonNode.Parse(parameters.GetRawText())!;
            stripped.Remove("version");
            var hasDiagnostics = stripped["diagnostics"] is JsonArray { Count: > 0 };

            lock (_gate)
            {
                if (_state != UpstreamState.Ready) return;
                if (hasDiagnostics) _diagnosticsCache[uri] = (JsonObject)stripped.DeepClone();
                else _diagnosticsCache.Remove(uri);

                _documents.TryGetValue(uri, out var doc);
                foreach (var client in _clients)
                {
                    if (!client.IsReady) continue;
                    var payload = (JsonObject)stripped.DeepClone();
                    if (upstreamVersion is { } uv && doc is not null && doc.Clients.TryGetValue(client, out var clientDoc))
                    {
                        if (doc.TryMapVersion(uv, client, out var cv)) payload["version"] = cv;
                        else if (uv == doc.UpstreamVersion && clientDoc.Text == doc.UpstreamText) payload["version"] = clientDoc.ClientVersion;
                    }
                    client.Channel.Send(new JsonObject { ["method"] = method, ["params"] = payload });
                }
            }
            return;
        }

        lock (_gate)
        {
            if (_state != UpstreamState.Ready) return;
            foreach (var client in _clients)
            {
                if (!client.IsReady) continue;
                var notification = new JsonObject { ["method"] = method };
                if (parameters.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null)) notification["params"] = CloneNode(parameters);
                client.Channel.Send(notification);
            }
        }
    }

    async Task FailUpstreamAsync(string problem)
    {
        ClientSession[] clients;
        LspProcess? process;
        CancellationTokenSource? readStop;
        lock (_gate)
        {
            if (_state is UpstreamState.Stopping or UpstreamState.Failed) return;
            _state = UpstreamState.Failed;
            _failureProblem = problem;
            clients = [.. _clients];
            foreach (var client in clients)
            {
                client.IsRemoved = true;
                client.Channel.Send(new JsonObject { ["method"] = ServerEndedMethod, ["params"] = new JsonObject { ["problem"] = problem } });
            }
            _clients.Clear();
            _pendingClientRequests.Clear();
            _queuedCommands.Clear();
            _activeCommandClient = null;
            _activeCommandUpstreamId = 0;
            _documents.Clear();
            (process, readStop) = (_upstreamProcess, _upstreamReadStop);
        }

        _onStopping?.Invoke();
        try { readStop?.Cancel(); } catch (ObjectDisposedException) { }
        process?.Kill();
        await Task.WhenAll(clients.Select(client => client.Channel.FlushAndCloseAsync())).ConfigureAwait(false);
        _done.TrySetResult();
    }

    Task StopUpstreamAsync()
    {
        lock (_gate)
        {
            _shutdownTask ??= StopUpstreamCoreAsync();
            return _shutdownTask;
        }
    }

    async Task StopUpstreamCoreAsync()
    {
        _onStopping?.Invoke();

        LspProcess? process;
        RpcChannel? channel;
        CancellationTokenSource? readStop;
        TaskCompletionSource? shutdownReply = null;
        int shutdownId = 0;

        lock (_gate)
        {
            (process, channel, readStop) = (_upstreamProcess, _upstreamChannel, _upstreamReadStop);
            if (process is not null && channel is not null && _cachedInitResult is not null)
            {
                shutdownId = _upstreamShutdownId = Interlocked.Increment(ref _nextUpstreamId);
                shutdownReply = _shutdownReply = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        if (process is not null && channel is not null)
        {
            process.PrepareStop();
            using var patience = new CancellationTokenSource(LspProcess.LongestStop);
            try
            {
                if (shutdownReply is not null)
                {
                    channel.Send(new JsonObject { ["id"] = shutdownId, ["method"] = "shutdown" });
                    await shutdownReply.Task.WaitAsync(patience.Token).ConfigureAwait(false);
                    channel.Send(new JsonObject { ["method"] = "exit" });
                    await channel.FlushAndCloseAsync(patience.Token).ConfigureAwait(false);
                    await process.Process.WaitForExitAsync(patience.Token).ConfigureAwait(false);
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
            finally
            {
                channel.End();
                try { readStop?.Cancel(); } catch (ObjectDisposedException) { }
                process.Kill();
            }
        }
    }

    internal static string ApplyContentChanges(string text, JsonElement contentChanges)
    {
        foreach (var change in contentChanges.EnumerateArray())
        {
            var newText = change.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
            if (!change.TryGetProperty("range", out var range) || range.ValueKind != JsonValueKind.Object)
            {
                text = newText;
                continue;
            }
            var startPos = range.GetProperty("start");
            var endPos = range.GetProperty("end");
            var startLine = (int)Math.Clamp(startPos.GetProperty("line").GetDouble(), 0, 1 << 30);
            var startChar = (int)Math.Clamp(startPos.GetProperty("character").GetDouble(), 0, 1 << 30);
            var endLine = (int)Math.Clamp(endPos.GetProperty("line").GetDouble(), 0, 1 << 30);
            var endChar = (int)Math.Clamp(endPos.GetProperty("character").GetDouble(), 0, 1 << 30);
            var start = OffsetOf(text, startLine, startChar);
            var end = OffsetOf(text, endLine, endChar);
            if (end < start) (start, end) = (end, start);
            text = string.Concat(text.AsSpan(0, start), newText, text.AsSpan(end));
        }
        return text;
    }

    internal static int OffsetOf(string text, int line, int character)
    {
        var index = 0;
        for (var currentLine = 0; currentLine < line && index < text.Length;)
        {
            if (text[index] == '\r')
            {
                index++;
                if (index < text.Length && text[index] == '\n') index++;
                currentLine++;
            }
            else if (text[index] == '\n')
            {
                index++;
                currentLine++;
            }
            else index++;
        }
        var lineEnd = index;
        while (lineEnd < text.Length && text[lineEnd] is not ('\r' or '\n')) lineEnd++;
        return Math.Min(index + Math.Max(0, character), lineEnd);
    }

    internal static (int Line, int Character) EndPosition(string text)
    {
        int line = 0, character = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                line++;
                character = 0;
            }
            else if (text[i] == '\n')
            {
                line++;
                character = 0;
            }
            else character++;
        }
        return (line, character);
    }

    static JsonNode? CloneNode(JsonElement element) => element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? null : JsonNode.Parse(element.GetRawText());

    static string CanonicalIdKey(JsonElement id) => id.ValueKind == JsonValueKind.String ? "s:" + id.GetString() : "n:" + id.GetRawText();

    static string CanonicalIdKey(JsonNode? id) => id is JsonValue value && value.GetValueKind() == JsonValueKind.String ? "s:" + value.GetValue<string>() : "n:" + (id?.ToJsonString() ?? "");
}

public sealed class SharedLspHub : IAsyncDisposable
{
    readonly Lock _gate = new();
    readonly Dictionary<string, LspMultiplexer> _active = new(StringComparer.Ordinal);

    public int ActiveCount
    {
        get { lock (_gate) return _active.Count; }
    }

    public Task<LspConnection> ConnectAsync(ServerDefinition definition, string program, string root, int maxThreads, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var key = LspDaemon.KeyOf(definition, program, root, maxThreads);
        while (true)
        {
            LspMultiplexer mux;
            lock (_gate)
            {
                if (!_active.TryGetValue(key, out mux!) || mux.Done.IsCompleted)
                {
                    LspMultiplexer created = null!;
                    created = new LspMultiplexer(definition, program, root, maxThreads, onStopping: () =>
                    {
                        lock (_gate)
                        {
                            if (_active.TryGetValue(key, out var current) && ReferenceEquals(current, created))
                                _active.Remove(key);
                        }
                    });
                    _active[key] = mux = created;
                }
            }
            if (mux.TryAttach() is { } connection) return Task.FromResult(connection);
            lock (_gate)
            {
                if (_active.TryGetValue(key, out var current) && ReferenceEquals(current, mux))
                    _active.Remove(key);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        LspMultiplexer[] all;
        lock (_gate)
        {
            all = [.. _active.Values];
            _active.Clear();
        }
        await Task.WhenAll(all.Select(mux => mux.ShutdownAsync())).ConfigureAwait(false);
    }
}
