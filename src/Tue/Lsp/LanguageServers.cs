using System.Diagnostics;
using Tue.App;
using Tue.Editing;
using Tue.Files;

namespace Tue.Lsp;

sealed class LanguageServers
{
    /// <summary>Servers read a text into structures of many times its size.</summary>
    const int LargestFile = 10_000_000;

    readonly record struct Choice(bool IsKnown, string? Server);

    readonly Workbench _workbench;
    readonly Debounce _pause;
    readonly Dictionary<string, LanguageServer> _servers = [];
    readonly Dictionary<LanguageServer, long> _unusedSince = [];
    readonly Dictionary<Document, OpenDocument> _open = [];
    readonly Dictionary<string, (LanguageServer Server, IReadOnlyList<Diagnostic> Problems)> _elsewhere = [];
    volatile LanguageServer[] _running = [];
    IReadOnlyList<ServerDefinition> _definitions = [];
    /// <summary>By the names of all servers that fit, the first that is installed.</summary>
    Dictionary<string, Choice> _choices = [];

    public LanguageServers(Workbench workbench)
    {
        (_workbench, _pause) = (workbench, new(workbench, 150));
        workbench.ActiveEditorChanged += () =>
        {
            Sync();
            if (workbench.ActiveEditor is { } editor) _open.GetValueOrDefault(editor.Document)?.Diagnose();
        };
        workbench.Editors.TabChanged += Sync;
        workbench.SettingsChanged += Configure;
        workbench.RootChanged += () => { foreach (var server in _servers.Values.ToArray()) Stop(server); Sync(); };
        workbench.Tick += StopIdle;
        workbench.Closing += () => Task.WaitAll([.. _servers.Values.Select(server => server.StopAsync())], TimeSpan.FromSeconds(1));
        workbench.Killed += () => { foreach (var server in _running) server.Kill(); };
        Configure();
    }

    public IEnumerable<(string Path, Document? Document, Diagnostic Problem)> Problems
        => _open.Values.SelectMany(open => open.Document.Problems.Select(problem => (open.Path, (Document?)open.Document, problem)))
            .Concat(_elsewhere.SelectMany(file => file.Value.Problems.Select(problem => (file.Key, (Document?)null, problem))));

    public event Action? ProblemsChanged;

    void OnProblemsChanged()
    {
        _workbench.RedrawStatus();
        ProblemsChanged?.Invoke();
    }

    void Snapshot() => _running = [.. _servers.Values];

    SharedLspConnector? SharedConnector => _workbench.Settings.Lsp.Shared ? _workbench.SharedLsp : null;

    void Configure()
    {
        (_definitions, var error) = ServerCatalog.Merge(_workbench.Settings.Lsp);
        if (error is not null) _workbench.Error(error);
        var isShared = SharedConnector is not null;
        foreach (var server in _servers.Values.ToArray())
            if (!_workbench.Settings.Lsp.Enabled || server.IsShared != isShared || server.MaxThreads != _workbench.Settings.Lsp.MaxThreads
                || _definitions.FirstOrDefault(d => d.Name == server.Name)?.RunsLike(server.Definition) != true) Stop(server);
        _choices = [];
        Sync();
    }

    void Stop(LanguageServer server)
    {
        _ = server.StopAsync();
        _unusedSince.Remove(server);
        if (_servers.GetValueOrDefault(server.Name) == server)
        {
            _servers.Remove(server.Name);
            Snapshot();
        }
        _choices = [];
        Forget(server);
    }

    void Forget(LanguageServer server)
    {
        _unusedSince.Remove(server);
        foreach (var known in _open.Values.Where(known => known.Server == server).ToArray()) Close(known);
        foreach (var (path, _) in _elsewhere.Where(file => file.Value.Server == server).ToArray()) _elsewhere.Remove(path);
        OnProblemsChanged();
    }

    void StopIdle()
    {
        if (_unusedSince.Count == 0 || _workbench.Settings.Lsp.IdleTimeout is not (> 0 and var timeout)) return;
        foreach (var (server, since) in _unusedSince.ToArray())
            if (_servers.ContainsValue(server) && Stopwatch.GetElapsedTime(since).TotalSeconds >= timeout)
                Stop(server);
    }

    void Close(OpenDocument known)
    {
        _open.Remove(known.Document);
        known.Document.Buffer.Changed -= SendSoon;
        // Servers that report on their own do not repeat what they reported about a file, only because its tab was closed.
        if (known.Document.Problems.Where(problem => !problem.IsPulled).ToArray() is { Length: > 0 } problems) _elsewhere[known.Path] = (known.Server, problems);
        known.Close();
    }

    public void Restart(Document document)
    {
        if (ServerOf(document) is not { } server) return;
        _unusedSince.Remove(server);
        if (_servers.GetValueOrDefault(server.Name) == server)
        {
            _servers.Remove(server.Name);
            Snapshot();
        }
        _choices = [];
        Forget(server);
        if (server.IsShared)
        {
            var restarting = server.RestartSharedAsync();
            _workbench.Start(async () => { await restarting.ConfigureAwait(false); return true; }, _ => Sync());
        }
        else { _ = server.StopAsync(); Sync(); }
    }

    void Sync()
    {
        var wanted = new Dictionary<Document, LanguageServer>();
        var needed = new HashSet<LanguageServer>();
        foreach (var document in _workbench.Editors.Tabs.Select(tab => tab.Document).OfType<Document>().Distinct())
            if (ServerOf(document) is { } server)
            {
                needed.Add(server);
                if (server.State == ServerState.Ready) wanted[document] = server;
            }
        foreach (var server in _servers.Values)
            if (needed.Contains(server)) _unusedSince.Remove(server);
            else _unusedSince.TryAdd(server, Stopwatch.GetTimestamp());
        foreach (var (document, known) in _open.ToArray())
            if (known.Server != wanted.GetValueOrDefault(document) || known.Path != document.Path) Close(known);
        foreach (var (document, server) in wanted)
        {
            if (_open.TryGetValue(document, out var known)) { known.SendSave(); continue; }
            _open[document] = known = new OpenDocument(_workbench, server, document, OnProblemsChanged);
            document.Buffer.Changed += SendSoon;
            if (_elsewhere.Remove(known.Path, out var found)) known.Accept(found.Problems, known.SentVersion, isPulled: false);
            known.Diagnose();
        }
    }

    LanguageServer? ServerOf(Document document)
    {
        if (!_workbench.Settings.Lsp.Enabled || document is not { IsReadOnly: false, Storage: null, Path: { } path, Stamp: not { Size: > LargestFile } }) return null;
        var fitting = _definitions.Where(definition => definition.LanguageOf(path) is not null).ToArray();
        if (fitting.Length == 0) return null;
        var key = string.Join(' ', fitting.Select(definition => definition.Name));
        if (!_choices.TryGetValue(key, out var choice)) Choose(key, fitting);
        if (!choice.IsKnown) return _open.GetValueOrDefault(document)?.Server;
        return choice.Server is { } name ? _servers.GetValueOrDefault(name) : null;
    }

    void Choose(string key, ServerDefinition[] fitting)
    {
        var choices = _choices;
        choices[key] = default;
        _workbench.Start(() => Task.FromResult(fitting.Select(definition => (Definition: definition, Program: Programs.Find(definition.Command[0]))).FirstOrDefault(found => found.Program is not null)), found =>
        {
            if (choices != _choices) return;
            choices[key] = new(true, found.Definition?.Name);
            if (found is ({ } definition, { } program) && !_servers.ContainsKey(definition.Name)) Launch(definition, program);
            Sync();
        });
    }

    void Launch(ServerDefinition definition, string program)
    {
        var server = _servers[definition.Name] = new(definition, program, _workbench.Root, _workbench.Post, _workbench.Settings.Lsp.MaxThreads, SharedConnector);
        Snapshot();
        server.StateChanged += () =>
        {
            if (server is { State: ServerState.Failed, WasRestarted: true }) Stop(server);
            else if (server.State == ServerState.Failed) Forget(server);
            Sync();
            OnProblemsChanged();
        };
        server.Reported += (path, version, problems) =>
        {
            if (_open.Values.FirstOrDefault(known => FileNames.IsSame(known.Path, path)) is { } known) known.Accept(problems, version ?? known.SentVersion, isPulled: false);
            else if (problems.Count > 0) _elsewhere[path] = (server, problems);
            else _elsewhere.Remove(path);
            OnProblemsChanged();
        };
        server.DiagnosesOutdated += () => { foreach (var known in _open.Values.Where(known => known.Server == server)) known.Diagnose(); };
        OnProblemsChanged();
    }

    void SendSoon(Text.TextChange _) => _pause.Run(() =>
    {
        Send();
        // An edit here can cause problems in the files next to it.
        foreach (var group in _workbench.Editors.Groups) if (group.Current?.Document is { } shown) _open.GetValueOrDefault(shown)?.Diagnose();
    });

    void Send()
    {
        foreach (var known in _open.Values) known.Send();
    }

    public string WhyNot(Document document, string feature) => ServerOf(document) switch
    {
        null => "このファイルに使える言語サーバーがありません",
        { State: ServerState.Starting } => "言語サーバーを起動しています。少し待ってからやり直してください",
        { State: ServerState.Failed } => "言語サーバーが止まっています。ステータスバーの言語名を押すと理由を表示します",
        var server when !server.Can(feature) => $"{server.Name} はこの操作に対応していません",
        _ => "",
    };

    /// <summary>The document as its server knows it, with every edit sent. Otherwise null, and the user learns why unless it <paramref name="isQuiet"/>.</summary>
    public OpenDocument? Get(Document document, string feature, bool isQuiet = false)
    {
        var problem = WhyNot(document, feature);
        if (problem.Length > 0 && !isQuiet) _workbench.Info(problem);
        if (problem.Length > 0) return null;
        Send();
        return _open.GetValueOrDefault(document);
    }

    public IReadOnlyDictionary<Document, int> Versions(LanguageServer server)
    {
        Send();
        return _open.Values.Where(known => known.Server == server).ToDictionary(known => known.Document, known => known.SentVersion);
    }

    public Text.Position? Map(Document document, int version, Text.Position position) => _open.GetValueOrDefault(document)?.Map(version, position);

    public string Describe(Document document) => ServerOf(document)?.State switch
    {
        ServerState.Starting => "(LSP 起動中)", ServerState.Ready => "(LSP)", ServerState.Failed => "(LSP エラー)", _ => "",
    };

    public string? ProblemOf(Document document) => ServerOf(document) is { State: ServerState.Failed } server ? server.Problem : null;
}
