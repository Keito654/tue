using CsTtt.App;
using CsTtt.Editing;
using CsTtt.Files;

namespace CsTtt.Lsp;

/// <summary>Runs the servers that the open tabs need, and keeps them up to date about the text.</summary>
sealed class LanguageServers
{
    /// <summary>Servers read a text into structures of many times its size.</summary>
    const int LargestFile = 10_000_000;

    readonly record struct Choice(bool IsKnown, string? Server);

    readonly Workbench _workbench;
    readonly Debounce _pause;
    readonly Dictionary<string, LanguageServer> _servers = [];
    readonly Dictionary<Document, OpenDocument> _open = [];
    readonly Dictionary<string, (LanguageServer Server, IReadOnlyList<Diagnostic> Problems)> _elsewhere = [];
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
        workbench.Closing += () => Task.WaitAll([.. _servers.Values.Select(server => server.StopAsync())], TimeSpan.FromSeconds(1));
        Configure();
    }

    /// <summary>The problems that the servers found in all files.</summary>
    public IEnumerable<(string Path, Document? Document, Diagnostic Problem)> Problems
        => _open.Values.SelectMany(open => open.Document.Problems.Select(problem => (open.Path, (Document?)open.Document, problem)))
            .Concat(_elsewhere.SelectMany(file => file.Value.Problems.Select(problem => (file.Key, (Document?)null, problem))));

    void Configure()
    {
        (_definitions, var error) = ServerCatalog.Merge(_workbench.Settings.Lsp);
        if (error is not null) _workbench.Error(error);
        foreach (var server in _servers.Values.ToArray())
            if (!_workbench.Settings.Lsp.Enabled || _definitions.FirstOrDefault(d => d.Name == server.Name)?.RunsLike(server.Definition) != true) Stop(server);
        _choices = [];
        Sync();
    }

    void Stop(LanguageServer server)
    {
        _ = server.StopAsync();
        _servers.Remove(server.Name);
        _choices = [];
        Forget(server);
    }

    void Forget(LanguageServer server)
    {
        foreach (var known in _open.Values.Where(known => known.Server == server).ToArray()) Close(known);
        foreach (var (path, _) in _elsewhere.Where(file => file.Value.Server == server).ToArray()) _elsewhere.Remove(path);
        _workbench.RedrawStatus();
    }

    void Close(OpenDocument known)
    {
        _open.Remove(known.Document);
        known.Document.Buffer.Changed -= SendSoon;
        // Servers that report on their own do not repeat what they reported about a file, only because its tab was closed.
        if (known.Document.Problems.Where(problem => !problem.IsPulled).ToArray() is { Length: > 0 } problems) _elsewhere[known.Path] = (known.Server, problems);
        known.Close();
    }

    /// <summary>Stops the server of a document, if it has one, and looks again for what is installed.</summary>
    public void Restart(Document document)
    {
        if (ServerOf(document).Server is { } server) Stop(server);
        _choices = [];
        Sync();
    }

    void Sync()
    {
        var wanted = new Dictionary<Document, LanguageServer>();
        foreach (var document in _workbench.Editors.Tabs.Select(tab => tab.Document).OfType<Document>().Distinct())
        {
            var (isKnown, server) = ServerOf(document);
            // While the choice is open, the last one goes on.
            if (!isKnown) server = _open.GetValueOrDefault(document)?.Server;
            if (server?.State == ServerState.Ready) wanted[document] = server;
        }
        foreach (var (document, known) in _open.ToArray())
            if (known.Server != wanted.GetValueOrDefault(document) || known.Path != document.Path) Close(known);
        foreach (var (document, server) in wanted)
        {
            if (_open.TryGetValue(document, out var known)) { known.SendSave(); continue; }
            _open[document] = known = new OpenDocument(_workbench, server, document);
            document.Buffer.Changed += SendSoon;
            if (_elsewhere.Remove(known.Path, out var found)) document.SetProblems(found.Problems);
            known.Diagnose();
        }
    }

    (bool IsKnown, LanguageServer? Server) ServerOf(Document document)
    {
        if (!_workbench.Settings.Lsp.Enabled || document is not { IsReadOnly: false, Storage: null, Path: { } path, Stamp: not { Size: > LargestFile } }) return (true, null);
        var fitting = _definitions.Where(definition => definition.LanguageOf(path) is not null).ToArray();
        if (fitting.Length == 0) return (true, null);
        var key = string.Join(' ', fitting.Select(definition => definition.Name));
        if (!_choices.TryGetValue(key, out var choice)) Choose(key, fitting);
        return (choice.IsKnown, choice.Server is { } name ? _servers.GetValueOrDefault(name) : null);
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
        var server = _servers[definition.Name] = new(definition, program, _workbench.Root, _workbench.Post);
        server.StateChanged += () =>
        {
            if (server.State == ServerState.Failed) Forget(server);
            Sync();
            _workbench.RedrawStatus();
        };
        server.Reported += (path, version, problems) =>
        {
            if (_open.Values.FirstOrDefault(known => FileNames.IsSame(known.Path, path)) is { } known) known.Accept(problems, version ?? known.SentVersion, isPulled: false);
            else if (problems.Count > 0) _elsewhere[path] = (server, problems);
            else _elsewhere.Remove(path);
            _workbench.RedrawStatus();
        };
        server.DiagnosesOutdated += () => { foreach (var known in _open.Values.Where(known => known.Server == server)) known.Diagnose(); };
        _workbench.RedrawStatus();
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

    /// <summary>The document as its server knows it, with every edit sent. Otherwise null, and the user learns why unless it <paramref name="isQuiet"/>.</summary>
    public OpenDocument? Get(Document document, string feature, bool isQuiet = false)
    {
        var problem = ServerOf(document).Server switch
        {
            null => "このファイルに使える言語サーバーがありません",
            { State: ServerState.Starting } => "言語サーバーを起動しています。少し待ってからやり直してください",
            { State: ServerState.Failed } => "言語サーバーが止まっています。ステータスバーの言語名を押すと理由を表示します",
            var server when !server.Can(feature) => $"{server.Name} はこの操作に対応していません",
            _ => "",
        };
        if (problem.Length > 0 && !isQuiet) _workbench.Info(problem);
        if (problem.Length > 0) return null;
        Send();
        return _open.GetValueOrDefault(document);
    }

    /// <summary>The documents that a server knows, with the versions that it got.</summary>
    public IReadOnlyDictionary<Document, int> Versions(LanguageServer server) => _open.Values.Where(known => known.Server == server).ToDictionary(known => known.Document, known => known.SentVersion);

    /// <summary>Where a position of an earlier version of a document is now, or null when that is not known.</summary>
    public Text.Position? Map(Document document, int version, Text.Position position) => _open.GetValueOrDefault(document)?.Map(version, position);

    /// <summary>What the status bar adds to the name of the language.</summary>
    public string Describe(Document document) => ServerOf(document).Server?.State switch
    {
        ServerState.Starting => "(LSP 起動中)", ServerState.Ready => "(LSP)", ServerState.Failed => "(LSP エラー)", _ => "",
    };

    /// <summary>Why the server of a document does not work, or null when it does.</summary>
    public string? ProblemOf(Document document) => ServerOf(document).Server is { State: ServerState.Failed } server ? server.Problem : null;
}
