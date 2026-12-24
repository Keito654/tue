using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CsTtt.Text;

namespace CsTtt.Lsp;

public enum ServerState { Starting, Ready, Failed, Stopped }

/// <summary>One process that knows a language. Everything public belongs to the thread that <c>post</c> leads to.</summary>
public sealed partial class LanguageServer
{
    static readonly TimeSpan LongestStart = TimeSpan.FromSeconds(30), LongestAnswer = TimeSpan.FromSeconds(10), LongestStop = TimeSpan.FromMilliseconds(300);
    /// <summary>While a server loads a project, it lets the question for problems wait.</summary>
    static readonly TimeSpan LongestDiagnosis = TimeSpan.FromMinutes(5);

    readonly string _program;
    readonly string _root;
    readonly Action<Action> _post;
    readonly CancellationTokenSource _stop = new();
    readonly StringBuilder _errors = new();
    readonly Task _running;
    JsonRpc? _rpc;

    /// <param name="program">The path that <see cref="Programs.Find"/> found for the command.</param>
    public LanguageServer(ServerDefinition definition, string program, string root, Action<Action> post)
    {
        (Definition, _program, _root, _post) = (definition, program, root, post);
        _running = Task.Run(RunAsync);
    }

    public ServerDefinition Definition { get; }
    public string Name => Definition.Name;
    public ServerState State { get; private set; }
    /// <summary>Why the server failed, with the end of what it wrote about it.</summary>
    public string Problem { get; private set; } = "";
    public ServerCapabilities Capabilities { get; private set; } = ServerCapabilities.None;

    public event Action? StateChanged;
    public event Action<string, int?, IReadOnlyList<Diagnostic>>? Reported;
    /// <summary>The answers to <see cref="DiagnoseAsync"/> would be different now.</summary>
    public event Action? DiagnosesOutdated;

    public bool Can(string feature) => State == ServerState.Ready && Capabilities.Features.Contains(feature);

    /// <summary>Asks the server to end, and ends it when it takes too long.</summary>
    public Task StopAsync()
    {
        State = ServerState.Stopped;
        _stop.Cancel();
        return _running;
    }

    async Task RunAsync()
    {
        string problem;
        try
        {
            using var process = Launch();
            try { problem = await TalkAsync(process).ConfigureAwait(false); }
            finally { Kill(process); }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return; }
        catch (Exception e) { problem = e.Message; }
        lock (_errors) problem = $"{problem}\n\n{OtherControls().Replace(_errors.ToString(), "")}".Trim();
        Become(ServerState.Failed, () => Problem = problem);
    }

    void Become(ServerState state, Action also) => _post(() =>
    {
        if (State == ServerState.Stopped) return;
        also();
        State = state;
        StateChanged?.Invoke();
    });

    Process Launch()
    {
        var start = new ProcessStartInfo(_program, Definition.Command.Skip(1))
        {
            WorkingDirectory = _root, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        start.Environment["NO_COLOR"] = "1";
        // The scripts of npm start "node" by its name. The opened folder must not be able to supply it.
        start.Environment["NoDefaultCurrentDirectoryInExePath"] = "1";
        start.Environment["PATH"] = string.Join(Path.PathSeparator, Programs.Folders);
        return Process.Start(start)!;
    }

    /// <returns>Why the server ended.</returns>
    async Task<string> TalkAsync(Process process)
    {
        _ = KeepErrorsAsync(process.StandardError);
        var rpc = _rpc = new JsonRpc(process.StandardOutput.BaseStream, process.StandardInput.BaseStream) { OnRequest = Answer, OnNotification = OnNotification };
        var connection = rpc.RunAsync();
        // A process that the server started may keep the output open after the server is gone.
        _ = process.WaitForExitAsync().ContinueWith(_ => Task.Delay(LongestStop).ContinueWith(_ => rpc.End(new("言語サーバーが終了しました")), TaskScheduler.Default), TaskScheduler.Default);
        try
        {
            ServerCapabilities capabilities;
            try { capabilities = await rpc.RequestAsync("initialize", Introduction(), Protocol.ReadCapabilities, LongestStart, _stop.Token).ConfigureAwait(false); }
            catch (IOException e) when (connection.IsCompleted) { return await ReasonAsync(process, e).ConfigureAwait(false); }
            rpc.Notify("initialized", new JsonObject());
            if (Definition.Settings is { } settings) rpc.Notify("workspace/didChangeConfiguration", new JsonObject { ["settings"] = JsonNode.Parse(settings) });
            Become(ServerState.Ready, () => Capabilities = capabilities);
            return await ReasonAsync(process, await connection.WaitAsync(_stop.Token).ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            using var patience = new CancellationTokenSource(LongestStop);
            try
            {
                await rpc.RequestAsync("shutdown", null, _ => true, LongestStop, patience.Token).ConfigureAwait(false);
                rpc.Notify("exit", null);
                rpc.End(new("言語サーバーを終了しました"));
                await process.WaitForExitAsync(patience.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException) { /* It is killed instead. */ }
            throw;
        }
    }

    static async Task<string> ReasonAsync(Process process, IOException end)
    {
        await Task.WhenAny(process.WaitForExitAsync(), Task.Delay(LongestStop)).ConfigureAwait(false);
        return process.HasExited ? $"言語サーバーが終了しました (終了コード {process.ExitCode})" : end.Message;
    }

    static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { /* It ended meanwhile. */ }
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
        catch (Exception e) when (e is IOException or ObjectDisposedException) { /* The process is gone. */ }
    }

    [GeneratedRegex(@"\e\[[0-9;?]*[A-Za-z]|[\x00-\x08\x0b-\x1f\x7f]")]
    private static partial Regex OtherControls();

    JsonObject Introduction() => new()
    {
        ["processId"] = Environment.ProcessId,
        ["clientInfo"] = new JsonObject { ["name"] = "cs-ttt" },
        ["rootPath"] = _root,
        ["rootUri"] = DocumentUri.From(_root),
        ["workspaceFolders"] = Folders(),
        ["initializationOptions"] = Definition.InitializationOptions is { } options ? JsonNode.Parse(options) : null,
        ["capabilities"] = JsonNode.Parse("""
            {
              "general": { "positionEncodings": ["utf-16"] },
              "workspace": { "configuration": true, "workspaceFolders": true, "workspaceEdit": { "documentChanges": true }, "didChangeConfiguration": {}, "diagnostics": { "refreshSupport": true } },
              "textDocument": {
                "synchronization": { "didSave": true },
                "publishDiagnostics": { "versionSupport": true },
                "diagnostic": {},
                "completion": { "contextSupport": true, "completionItem": { "snippetSupport": false, "labelDetailsSupport": true, "resolveSupport": { "properties": ["additionalTextEdits"] } } },
                "hover": { "contentFormat": ["markdown", "plaintext"] },
                "definition": { "linkSupport": true }, "implementation": { "linkSupport": true }, "typeDefinition": { "linkSupport": true },
                "references": {}, "rename": {}, "formatting": {}
              }
            }
            """),
    };

    // A collection expression would call the generic Add, which native AOT does not allow.
    JsonArray Folders() => new(new JsonObject { ["uri"] = DocumentUri.From(_root), ["name"] = Path.GetFileName(_root) });

    JsonNode? Answer(string method, JsonElement parameters)
    {
        switch (method)
        {
            case "workspace/configuration":
                return new JsonArray([.. parameters.GetProperty("items").EnumerateArray().Select(item => ServerCatalog.Section(Definition.Settings, item.TryGetProperty("section", out var section) ? section.GetString() : null))]);
            case "workspace/workspaceFolders": return Folders();
            case "workspace/applyEdit": return new JsonObject { ["applied"] = false };
            case "workspace/diagnostic/refresh": _post(() => DiagnosesOutdated?.Invoke()); return null;
            case "client/registerCapability" or "client/unregisterCapability" or "window/workDoneProgress/create": return null;
            default: throw new RpcException(RpcException.MethodNotFound, method);
        }
    }

    void OnNotification(string method, JsonElement parameters)
    {
        if (method != "textDocument/publishDiagnostics" || Protocol.ReadPublished(parameters) is not ({ } path, var version, var diagnostics)) return;
        _post(() => { if (State == ServerState.Ready) Reported?.Invoke(path, version, diagnostics); });
    }

    static JsonObject Named(string uri) => new() { ["uri"] = uri };
    static JsonObject At(Position p) => new() { ["line"] = p.Line, ["character"] = p.Column };
    static JsonObject At(string uri, Position p) => new() { ["textDocument"] = Named(uri), ["position"] = At(p) };

    public void Open(string uri, string language, int version, string text)
        => _rpc!.Notify("textDocument/didOpen", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri, ["languageId"] = language, ["version"] = version, ["text"] = text } });

    /// <param name="edits">Each one counts on the text after the one before it.</param>
    public void Change(string uri, int version, IEnumerable<TextEdit> edits)
        => SendChange(uri, version, [.. edits.Select(edit => new JsonObject { ["range"] = new JsonObject { ["start"] = At(edit.Span.Start), ["end"] = At(edit.Span.End) }, ["text"] = edit.Text })]);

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

    /// <summary>Tells about files that changed on the disk while they were not open.</summary>
    public void NoteChangedFiles(IEnumerable<string> paths)
        => _rpc!.Notify("workspace/didChangeWatchedFiles", new JsonObject { ["changes"] = new JsonArray([.. paths.Select(path => new JsonObject { ["uri"] = DocumentUri.From(path), ["type"] = 2 })]) });

    Task<T> AskAsync<T>(string method, JsonObject parameters, Func<JsonElement, T> read) => _rpc!.RequestAsync(method, parameters, read, LongestAnswer);

    /// <param name="typed">The character that asks for a list, or null.</param>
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

    public Task<IReadOnlyList<TextEdit>> FormatAsync(string uri, Indentation indentation) => AskAsync("textDocument/formatting", new()
    {
        ["textDocument"] = Named(uri), ["options"] = new JsonObject { ["tabSize"] = indentation.Size, ["insertSpaces"] = !indentation.UseTabs },
    }, Protocol.ReadEdits);

    /// <param name="previous">The id of the last report, so that the server can say that nothing changed.</param>
    public Task<(string? Id, IReadOnlyList<Diagnostic>? Diagnostics)> DiagnoseAsync(string uri, string? previous, CancellationToken cancel)
    {
        var parameters = new JsonObject { ["textDocument"] = Named(uri) };
        if (Capabilities.DiagnosticsName is { Length: > 0 } name) parameters["identifier"] = name;
        if (previous is not null) parameters["previousResultId"] = previous;
        return _rpc!.RequestAsync("textDocument/diagnostic", parameters, Protocol.ReadReport, LongestDiagnosis, cancel);
    }
}
