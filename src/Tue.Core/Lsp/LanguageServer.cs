using System.Text.Json;
using System.Text.Json.Nodes;
using Tue.Text;

namespace Tue.Lsp;

public enum ServerState { Starting, Ready, Failed, Stopped }

public sealed class LspConnection(Stream input, Stream output, Func<ValueTask>? disposeAsync = null) : IAsyncDisposable
{
    public Stream Input { get; } = input;
    public Stream Output { get; } = output;
    public ValueTask DisposeAsync() => disposeAsync?.Invoke() ?? ValueTask.CompletedTask;
}

public delegate Task<LspConnection> SharedLspConnector(ServerDefinition definition, string program, string root, int maxThreads, CancellationToken cancel);

public sealed class LanguageServer
{
    static readonly TimeSpan LongestStart = TimeSpan.FromSeconds(30), LongestAnswer = TimeSpan.FromSeconds(10);
    /// <summary>The daemon answers only after it has stopped the server.</summary>
    static TimeSpan LongestSharedStop => 2 * LspProcess.LongestStop;
    /// <summary>While a server loads a project, it lets the question for problems wait.</summary>
    static readonly TimeSpan LongestDiagnosis = TimeSpan.FromMinutes(5);
    /// <summary>The server waits for the user when its command changes files that are not open.</summary>
    static readonly TimeSpan LongestCommand = TimeSpan.FromMinutes(5);

    readonly string _program;
    readonly string _root;
    readonly Action<Action> _post;
    readonly SharedLspConnector? _shared;
    readonly CancellationTokenSource _stop = new();
    readonly List<(string Path, int? Version, IReadOnlyList<Diagnostic> Diagnostics)> _earlyDiagnostics = [];
    readonly Task _running;
    JsonRpc? _rpc;
    Action<IReadOnlyList<FileEdit>, Action<bool>>? _apply;
    volatile LspProcess? _process;
    volatile LspConnection? _activeShared;
    volatile ServerState _state;
    volatile bool _wasRestarted;
    volatile IOException? _refusal;

    /// <param name="program">The path that <see cref="Programs.Find"/> found for the command.</param>
    public LanguageServer(ServerDefinition definition, string program, string root, Action<Action> post, int maxThreads = 0, SharedLspConnector? shared = null)
    {
        (Definition, _program, _root, _post, MaxThreads, _shared) = (definition, program, root, post, maxThreads, shared);
        _running = Task.Run(RunAsync);
    }

    public ServerDefinition Definition { get; }
    public int MaxThreads { get; }
    public string Name => Definition.Name;
    public bool IsShared => _shared is not null;
    public ServerState State { get => _state; private set => _state = value; }
    /// <summary>True when another window restarted the shared server, so that this one only has to connect again.</summary>
    public bool WasRestarted => _wasRestarted;
    public string Problem { get; private set; } = "";
    public ServerCapabilities Capabilities { get; private set; } = ServerCapabilities.None;

    public event Action? StateChanged;
    public event Action<string, int?, IReadOnlyList<Diagnostic>>? Reported;
    public event Action? DiagnosesOutdated;

    public bool Can(string feature) => State == ServerState.Ready && Capabilities.Features.Contains(feature);

    /// <summary>Asks the server to end, and ends it when it takes too long.</summary>
    public Task StopAsync()
    {
        State = ServerState.Stopped;
        _stop.Cancel();
        return _running;
    }

    public void Kill()
    {
        State = ServerState.Stopped;
        if (_process is { } running) running.Kill();
        _stop.Cancel();
        if (_process is { } started) started.Kill();
        if (_shared is not null)
        {
            _rpc?.End(new("言語サーバーを終了しました"));
            if (_activeShared is { } conn) _ = conn.DisposeAsync();
        }
    }

    public Task RestartSharedAsync()
    {
        State = ServerState.Stopped;
        return SendRestartAndStopAsync();
    }

    async Task SendRestartAndStopAsync()
    {
        if (_shared is not null && _rpc is { HasEnded: false } rpc)
        {
            try { await rpc.RequestAsync(LspMultiplexer.RestartMethod, null, _ => true, LongestSharedStop).ConfigureAwait(false); }
            catch (Exception e) when (e is IOException or OperationCanceledException) { }
        }
        _stop.Cancel();
        await _running.ConfigureAwait(false);
    }

    async Task RunAsync()
    {
        string problem;
        try
        {
            if (_shared is { } shared)
            {
                problem = await TalkSharedAsync(shared).ConfigureAwait(false);
            }
            else
            {
                using var process = _process = LspProcess.Start(Definition, _program, _root, MaxThreads);
                try
                {
                    if (_stop.IsCancellationRequested) return;
                    problem = await TalkDirectAsync(process).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return; }
                catch (Exception e) { problem = process.FormatProblem(e.Message); }
                finally
                {
                    _process = null;
                    process.Kill();
                }
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return; }
        catch (Exception e) { problem = e.Message; }
        Become(ServerState.Failed, () => Problem = problem);
    }

    void Become(ServerState state, Action also) => _post(() =>
    {
        if (State == ServerState.Stopped) return;
        also();
        State = state;
        StateChanged?.Invoke();
    });

    void BecomeReady(ServerCapabilities capabilities) => _post(() =>
    {
        if (State == ServerState.Stopped) return;
        Capabilities = capabilities;
        State = ServerState.Ready;
        StateChanged?.Invoke();
        if (_earlyDiagnostics.Count == 0) return;
        foreach (var (path, version, diagnostics) in _earlyDiagnostics) Reported?.Invoke(path, version, diagnostics);
        _earlyDiagnostics.Clear();
    });

    async Task<string> TalkDirectAsync(LspProcess process)
    {
        var rpc = _rpc = new JsonRpc(process.Input, process.Output) { OnRequest = Answer, OnNotification = OnNotification };
        var connection = rpc.RunAsync();
        // A process that the server started may keep the output open after the server is gone.
        _ = process.Process.WaitForExitAsync().ContinueWith(_ => Task.Delay(LspProcess.LongestStop).ContinueWith(_ => rpc.End(new("言語サーバーが終了しました")), TaskScheduler.Default), TaskScheduler.Default);
        try
        {
            ServerCapabilities capabilities;
            try { capabilities = await rpc.RequestAsync("initialize", Introduction(), Protocol.ReadCapabilities, LongestStart, _stop.Token).ConfigureAwait(false); }
            catch (IOException e) when (rpc.HasEnded) { return await process.FormatProblemAsync(e).ConfigureAwait(false); }
            rpc.Notify("initialized", new JsonObject());
            if (Definition.Settings is { } settings) rpc.Notify("workspace/didChangeConfiguration", new JsonObject { ["settings"] = JsonNode.Parse(settings) });
            BecomeReady(capabilities);
            return await process.FormatProblemAsync(await connection.WaitAsync(_stop.Token).ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.PrepareStop();
            using var patience = new CancellationTokenSource(LspProcess.LongestStop);
            try
            {
                await rpc.RequestAsync("shutdown", null, _ => true, LspProcess.LongestStop, patience.Token).ConfigureAwait(false);
                rpc.Notify("exit", null);
                rpc.End(new("言語サーバーを終了しました"));
                await process.Process.WaitForExitAsync(patience.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException) { }
            throw;
        }
    }

    async Task<string> TalkSharedAsync(SharedLspConnector connector)
    {
        for (var attempt = 0; ; attempt++)
        {
            _stop.Token.ThrowIfCancellationRequested();
            await using var conn = _activeShared = await connector(Definition, _program, _root, MaxThreads, _stop.Token).ConfigureAwait(false);
            try
            {
                var attached = false;
                string? endedProblem = null;
                var rpc = _rpc = new JsonRpc(conn.Input, conn.Output)
                {
                    OnRequest = Answer,
                    OnNotification = (method, parameters) =>
                    {
                        if (method == LspMultiplexer.AttachedMethod) attached = true;
                        else if (method == LspMultiplexer.RestartedMethod) _wasRestarted = true;
                        else if (method == LspMultiplexer.ServerEndedMethod
                            && parameters.ValueKind == JsonValueKind.Object
                            && parameters.TryGetProperty("problem", out var problem)
                            && problem.ValueKind == JsonValueKind.String)
                            endedProblem = problem.GetString();
                        else OnNotification(method, parameters);
                    },
                };
                var connection = rpc.RunAsync();
                try
                {
                    ServerCapabilities capabilities;
                    try { capabilities = await rpc.RequestAsync("initialize", Introduction(), Protocol.ReadCapabilities, LongestStart, _stop.Token).ConfigureAwait(false); }
                    catch (IOException e) when (rpc.HasEnded)
                    {
                        await connection.ConfigureAwait(false);
                        if (endedProblem is not null) return endedProblem;
                        if (!attached && attempt < 5 && !_stop.IsCancellationRequested)
                        {
                            await Task.Delay(25 * (attempt + 1), _stop.Token).ConfigureAwait(false);
                            continue;
                        }
                        return e.Message;
                    }
                    rpc.Notify("initialized", new JsonObject());
                    if (Definition.Settings is { } settings) rpc.Notify("workspace/didChangeConfiguration", new JsonObject { ["settings"] = JsonNode.Parse(settings) });
                    BecomeReady(capabilities);
                    var end = await connection.WaitAsync(_stop.Token).ConfigureAwait(false);
                    return endedProblem ?? end.Message;
                }
                catch (OperationCanceledException)
                {
                    using var patience = new CancellationTokenSource(LongestSharedStop);
                    try
                    {
                        await rpc.RequestAsync("shutdown", null, _ => true, LongestSharedStop, patience.Token).ConfigureAwait(false);
                        rpc.Notify("exit", null);
                        rpc.End(new("言語サーバーを終了しました"));
                    }
                    catch (Exception e) when (e is IOException or OperationCanceledException) { rpc.End(new("言語サーバーを終了しました")); }
                    throw;
                }
            }
            finally { _activeShared = null; }
        }
    }

    JsonObject Introduction() => new()
    {
        ["processId"] = Environment.ProcessId,
        ["clientInfo"] = new JsonObject { ["name"] = "tue" },
        ["rootPath"] = _root,
        ["rootUri"] = DocumentUri.From(_root),
        ["workspaceFolders"] = Folders(),
        ["initializationOptions"] = Definition.InitializationOptions is { } options ? JsonNode.Parse(options) : null,
        ["capabilities"] = JsonNode.Parse("""
            {
              "general": { "positionEncodings": ["utf-16"] },
              "workspace": { "configuration": true, "workspaceFolders": true, "applyEdit": true, "executeCommand": {}, "workspaceEdit": { "documentChanges": true }, "didChangeConfiguration": {}, "diagnostics": { "refreshSupport": true } },
              "textDocument": {
                "synchronization": { "didSave": true },
                "publishDiagnostics": { "versionSupport": true, "dataSupport": true },
                "diagnostic": {},
                "completion": { "contextSupport": true, "completionItem": { "snippetSupport": false, "labelDetailsSupport": true, "resolveSupport": { "properties": ["additionalTextEdits"] } } },
                "hover": { "contentFormat": ["markdown", "plaintext"] },
                "definition": { "linkSupport": true }, "implementation": { "linkSupport": true }, "typeDefinition": { "linkSupport": true },
                "references": {}, "rename": {}, "formatting": {}, "rangeFormatting": {},
                "documentSymbol": { "hierarchicalDocumentSymbolSupport": true, "symbolKind": { "valueSet": [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26] } },
                "signatureHelp": { "contextSupport": true, "signatureInformation": { "activeParameterSupport": true, "parameterInformation": { "labelOffsetSupport": true } } },
                "codeAction": {
                  "codeActionLiteralSupport": { "codeActionKind": { "valueSet": ["", "quickfix", "refactor", "refactor.extract", "refactor.inline", "refactor.rewrite", "source", "source.organizeImports", "source.fixAll"] } },
                  "dataSupport": true, "disabledSupport": true, "resolveSupport": { "properties": ["edit", "command"] }
                }
              }
            }
            """),
    };

    // A collection expression would call the generic Add, which native AOT does not allow.
    JsonArray Folders() => new(new JsonObject { ["uri"] = DocumentUri.From(_root), ["name"] = Path.GetFileName(_root) });

    async Task<JsonNode?> Answer(string method, JsonElement parameters)
    {
        switch (method)
        {
            case "workspace/configuration":
                return new JsonArray([.. parameters.GetProperty("items").EnumerateArray().Select(item => ServerCatalog.Section(Definition.Settings, item.TryGetProperty("section", out var section) ? section.GetString() : null))]);
            case "workspace/workspaceFolders": return Folders();
            case "workspace/applyEdit": return new JsonObject { ["applied"] = await ApplyAsync(parameters.GetProperty("edit")).ConfigureAwait(false) };
            case "workspace/diagnostic/refresh": _post(() => DiagnosesOutdated?.Invoke()); return null;
            case "client/registerCapability" or "client/unregisterCapability" or "window/workDoneProgress/create": return null;
            default: throw new RpcException(RpcException.MethodNotFound, method);
        }
    }

    async Task<bool> ApplyAsync(JsonElement edit)
    {
        IReadOnlyList<FileEdit> files;
        try { files = Protocol.ReadWorkspaceEdit(edit); }
        catch (IOException e) { _refusal = e; return false; }
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _post(() =>
        {
            if (_apply is { } apply) apply(files, applied => done.TrySetResult(applied));
            else done.TrySetResult(false);
        });
        return await done.Task.ConfigureAwait(false);
    }

    void OnNotification(string method, JsonElement parameters)
    {
        if (method != "textDocument/publishDiagnostics" || Protocol.ReadPublished(parameters) is not ({ } path, var version, var diagnostics)) return;
        _post(() =>
        {
            if (State == ServerState.Ready) Reported?.Invoke(path, version, diagnostics);
            else if (State == ServerState.Starting) _earlyDiagnostics.Add((path, version, diagnostics));
        });
    }

    static JsonObject Named(string uri) => new() { ["uri"] = uri };
    static JsonObject At(Position p) => new() { ["line"] = p.Line, ["character"] = p.Column };
    static JsonObject At(string uri, Position p) => new() { ["textDocument"] = Named(uri), ["position"] = At(p) };
    static JsonObject At(TextSpan span) => new() { ["start"] = At(span.Start), ["end"] = At(span.End) };

    public void Open(string uri, string language, int version, string text)
        => _rpc!.Notify("textDocument/didOpen", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri, ["languageId"] = language, ["version"] = version, ["text"] = text } });

    /// <param name="edits">Each one counts on the text after the one before it.</param>
    public void Change(string uri, int version, IEnumerable<TextEdit> edits)
        => SendChange(uri, version, [.. edits.Select(edit => new JsonObject { ["range"] = At(edit.Span), ["text"] = edit.Text })]);

    public void Replace(string uri, int version, string text) => SendChange(uri, version, new JsonObject { ["text"] = text });

    void SendChange(string uri, int version, params JsonNode[] changes)
        => _rpc!.Notify("textDocument/didChange", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = version }, ["contentChanges"] = new JsonArray(changes) });

    public void Save(string uri, Func<string> text)
    {
        if (!Capabilities.WantsSaves) return;
        var parameters = new JsonObject { ["textDocument"] = Named(uri) };
        if (Capabilities.WantsTextOfSaves) parameters["text"] = text();
        _rpc!.Notify("textDocument/didSave", parameters);
    }

    public void Close(string uri) => _rpc!.Notify("textDocument/didClose", new JsonObject { ["textDocument"] = Named(uri) });

    public void NoteChangedFiles(IEnumerable<string> paths)
        => _rpc!.Notify("workspace/didChangeWatchedFiles", new JsonObject { ["changes"] = new JsonArray([.. paths.Select(path => new JsonObject { ["uri"] = DocumentUri.From(path), ["type"] = 2 })]) });

    Task<T> AskAsync<T>(string method, JsonObject parameters, Func<JsonElement, T> read) => _rpc!.RequestAsync(method, parameters, read, LongestAnswer);

    public Task<CompletionList> CompleteAsync(string uri, Position at, string? typed)
    {
        var parameters = At(uri, at);
        parameters["context"] = typed is null ? new JsonObject { ["triggerKind"] = 1 } : new JsonObject { ["triggerKind"] = 2, ["triggerCharacter"] = typed };
        return AskAsync("textDocument/completion", parameters, Protocol.ReadCompletions);
    }

    /// <summary>Asks for what the server left out of an item to answer faster.</summary>
    public Task<CompletionItem> ResolveAsync(CompletionItem item) => AskAsync("completionItem/resolve", JsonObject.Create(item.Raw)!, Protocol.ReadCompletion);

    public Task<Hover> HoverAsync(string uri, Position at) => AskAsync("textDocument/hover", At(uri, at), Protocol.ReadHover);

    /// <param name="feature">"definition", "implementation", "typeDefinition" or "references".</param>
    public Task<IReadOnlyList<Location>> FindAsync(string feature, string uri, Position at)
    {
        var parameters = At(uri, at);
        if (feature == "references") parameters["context"] = new JsonObject { ["includeDeclaration"] = true };
        return AskAsync($"textDocument/{feature}", parameters, Protocol.ReadLocations);
    }

    public Task<IReadOnlyList<FileEdit>> RenameAsync(string uri, Position at, string name)
    {
        var parameters = At(uri, at);
        parameters["newName"] = name;
        return AskAsync("textDocument/rename", parameters, Protocol.ReadWorkspaceEdit);
    }

    /// <param name="span">What to format, or null for the whole text.</param>
    public Task<IReadOnlyList<TextEdit>> FormatAsync(string uri, Indentation indentation, TextSpan? span = null)
    {
        var parameters = new JsonObject { ["textDocument"] = Named(uri), ["options"] = new JsonObject { ["tabSize"] = indentation.Size, ["insertSpaces"] = !indentation.UseTabs } };
        if (span is { } part) parameters["range"] = At(part);
        return AskAsync(span is null ? "textDocument/formatting" : "textDocument/rangeFormatting", parameters, Protocol.ReadEdits);
    }

    public Task<IReadOnlyList<Symbol>> SymbolsAsync(string uri) => AskAsync("textDocument/documentSymbol", new() { ["textDocument"] = Named(uri) }, Protocol.ReadSymbols);

    /// <param name="typed">The character that led to the question, or null when it was a command or another edit.</param>
    public Task<Signature?> SignatureAsync(string uri, Position at, string? typed, bool isShown)
    {
        var parameters = At(uri, at);
        var context = new JsonObject { ["triggerKind"] = typed is not null ? 2 : isShown ? 3 : 1, ["isRetrigger"] = isShown };
        if (typed is not null) context["triggerCharacter"] = typed;
        parameters["context"] = context;
        return AskAsync("textDocument/signatureHelp", parameters, Protocol.ReadSignature);
    }

    public Task<IReadOnlyList<CodeAction>> ActionsAsync(string uri, TextSpan span, IEnumerable<Diagnostic> problems)
    {
        var resolves = Capabilities.ResolvesActions;
        return AskAsync("textDocument/codeAction", new()
        {
            ["textDocument"] = Named(uri), ["range"] = At(span),
            ["context"] = new JsonObject { ["diagnostics"] = new JsonArray([.. problems.Select(Raw)]), ["triggerKind"] = 1 },
        }, result => Protocol.ReadActions(result, resolves));

        static JsonNode Raw(Diagnostic problem)
        {
            var raw = JsonObject.Create(problem.Raw)!;
            raw["range"] = At(problem.Span);
            return raw;
        }
    }

    /// <summary>What an action changes, and the command to run after that. A server can leave both out of the list to answer faster.</summary>
    public async Task<(IReadOnlyList<FileEdit> Edits, ServerCommand? Command)> OpenAsync(CodeAction action)
    {
        var (edits, command) = Protocol.ReadAction(action.Raw);
        if (edits.Count > 0 || Protocol.IsCommand(action.Raw) || !Capabilities.ResolvesActions) return (edits, command);
        try
        {
            var full = await AskAsync("codeAction/resolve", JsonObject.Create(action.Raw)!, Protocol.ReadAction).ConfigureAwait(false);
            return (full.Edits, command ?? full.Command);
        }
        // VS Code too runs the command when the server cannot tell the edit.
        catch (RpcException) when (command is not null) { return (edits, command); }
    }

    /// <summary>Runs a command that the user chose. Only until it ends can the server edit files.</summary>
    /// <param name="apply">Gets the edits, and has to say whether it made them.</param>
    /// <exception cref="IOException">The command failed, or it wanted an edit that the editor cannot make.</exception>
    public async Task<bool> RunAsync(ServerCommand command, Action<IReadOnlyList<FileEdit>, Action<bool>> apply)
    {
        (_apply, _refusal) = (apply, null);
        var parameters = new JsonObject { ["command"] = command.Name };
        if (command.Arguments.ValueKind == JsonValueKind.Array) parameters["arguments"] = JsonArray.Create(command.Arguments);
        try
        {
            var isDone = await _rpc!.RequestAsync("workspace/executeCommand", parameters, _ => true, LongestCommand).ConfigureAwait(false);
            return _refusal is { } refusal ? throw refusal : isDone;
        }
        finally { _post(() => { if (_apply == apply) _apply = null; }); }
    }

    /// <param name="previous">The id of the last report, so that the server can say that nothing changed.</param>
    public Task<(string? Id, IReadOnlyList<Diagnostic>? Diagnostics)> DiagnoseAsync(string uri, string? previous, CancellationToken cancel)
    {
        var parameters = new JsonObject { ["textDocument"] = Named(uri) };
        if (Capabilities.DiagnosticsName is { } name) parameters["identifier"] = name;
        if (previous is not null) parameters["previousResultId"] = previous;
        return _rpc!.RequestAsync("textDocument/diagnostic", parameters, Protocol.ReadReport, LongestDiagnosis, cancel);
    }
}
