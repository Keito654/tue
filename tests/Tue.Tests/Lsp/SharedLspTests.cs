using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Tue.Files;
using Tue.Lsp;
using Tue.Text;

namespace Tue.Tests.Lsp;

static class TestDaemonEntry
{
    internal const string DaemonOption = "--test-lsp-daemon";
    internal const string ClientOption = "--test-lsp-client";

    [ModuleInitializer]
    internal static void Start()
    {
        var args = Environment.GetCommandLineArgs();
        if (args is [_, DaemonOption])
        {
            Environment.Exit(LspDaemon.Run());
        }
        else if (args is [_, ClientOption, var ipcDir, var root, var scriptPath, var readyFile])
        {
            RunExternalClient(ipcDir, root, scriptPath, readyFile);
            Environment.Exit(0);
        }
    }

    static void RunExternalClient(string ipcDir, string root, string scriptPath, string readyFile)
    {
        var command = FakeServer.CommandFor(scriptPath);
        var def = new ServerDefinition("fake", command, new Dictionary<string, string> { [".fk"] = "fake" }, """{"o":1}""", """{"a":{"b":2}}""");
        var options = new LspDaemonOptions(ipcDir, [Environment.ProcessPath!, DaemonOption]);
        var ready = new TaskCompletionSource<ServerState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new LanguageServer(def, command[0], root, action => action(), maxThreads: 0, (d, p, r, mt, c) => LspDaemon.ConnectAsync(d, p, r, mt, c, options));
        server.StateChanged += () =>
        {
            if (server.State is ServerState.Ready or ServerState.Failed) ready.TrySetResult(server.State);
        };
        var state = ready.Task.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
        if (state != ServerState.Ready)
        {
            Console.Error.WriteLine(server.Problem);
            Environment.Exit(1);
        }
        var fileUri = DocumentUri.From(Path.Combine(root, "a.fk"));
        server.Open(fileUri, "fake", 1, "from external client");
        // The test reads the file as soon as it is there.
        File.WriteAllText(readyFile + ".new", Environment.ProcessId.ToString());
        File.Move(readyFile + ".new", readyFile);
        Thread.Sleep(Timeout.Infinite);
    }
}

[TestClass]
public class SharedLspTests
{
    sealed class EditorClient : IDisposable
    {
        readonly BlockingCollection<Action> _queue = [];
        readonly Thread _thread;
        TestApp _app = null!;
        bool _disposed;

        public EditorClient(string root, SharedLspConnector? connector)
        {
            var started = new ManualResetEventSlim();
            Exception? initError = null;
            _thread = new Thread(() =>
            {
                try
                {
                    _app = new TestApp(root, connector);
                    _app.Workbench.ShowSidebar(false);
                }
                catch (Exception e) { initError = e; }
                finally { started.Set(); }
                if (initError is not null) return;

                foreach (var work in _queue.GetConsumingEnumerable()) work();
                _app.Dispose();
            }) { IsBackground = true };
            _thread.Start();
            started.Wait();
            if (initError is not null) ExceptionDispatchInfo.Capture(initError).Throw();
        }

        public T Run<T>(Func<TestApp, T> work)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _queue.Add(() =>
            {
                try { done.SetResult(work(_app)); }
                catch (Exception e) { done.SetException(e); }
            });
            return done.Task.GetAwaiter().GetResult();
        }

        public void Run(Action<TestApp> work) => Run(app => { work(app); return true; });
        public void Open(string path) => Run(app => app.Open(path));
        public void OpenReady(string path) => Run(app => { app.Open(path); app.WaitFor(() => app.Screen.Contains("(LSP)"), $"LSP ready on {path}"); });
        public void Type(string text) => Run(app => app.Type(text));
        public void Press(params string[] keys) => Run(app => app.Press(keys));
        public void ClickOn(string text) => Run(app => app.ClickOn(text));
        public void Tick() => Run(app => app.Tick());
        public void WaitFor(Func<TestApp, bool> condition, string what) => Run(app => app.WaitFor(() => condition(app), what));
        public string Screen => Run(app => app.Screen);
        public string Text => Run(app => app.Text);
        public void Quit() => Run(app => app.Workbench.Quit());

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _queue.CompleteAdding();
            _thread.Join(TimeSpan.FromSeconds(10));
        }
    }

    sealed class SharedWorkspace : IDisposable
    {
        readonly List<EditorClient> _clients = [];

        public SharedWorkspace(string answers = "", string capabilities = LspApp.AllFeatures, string sync = "2", bool shared = true, int maxThreads = 0, string envJson = "null", params (string Path, string Text)[] files)
        {
            Root = FileNames.Real((OperatingSystem.IsWindows()
                ? Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"tue-{Path.GetRandomFileName()[..6]}"))
                : Directory.CreateTempSubdirectory("tue-")).FullName);
            Directory.CreateDirectory(Path.Combine(Root, ".server"));
            Directory.CreateDirectory(Path.Combine(Root, ".settings"));
            ScriptPath = Path.Combine(Root, ".server", "script");
            File.WriteAllText(ScriptPath, $$"""{ "capabilities": { "textDocumentSync": {{sync}}, {{capabilities}} } {{(answers.Length > 0 ? "," : "")}} {{answers.Replace("$root", DocumentUri.From(Root))}} }""");
            var command = new JsonArray([.. FakeServer.CommandFor(ScriptPath).Select(part => JsonValue.Create(part))]);
            var envPart = envJson == "null" ? "" : $""", "env": {envJson}""";
            File.WriteAllText(Path.Combine(Root, ".settings", "settings.json"), $$"""{ "lsp": { "shared": {{(shared ? "true" : "false")}}, "maxThreads": {{maxThreads}}, "servers": { "fake": { "command": {{command.ToJsonString()}}, "languages": { ".fk": "fake" }{{envPart}}, "initializationOptions": { "o": 1 }, "settings": { "a": { "b": 2 } } } } } }""");
            foreach (var (path, text) in files)
            {
                var full = Path.Combine(Root, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text);
            }
        }

        public string Root { get; }
        public string ScriptPath { get; }
        public SharedLspHub Hub { get; } = new();

        public EditorClient AddClient(SharedLspConnector? connector = null)
        {
            var client = new EditorClient(Root, connector ?? Hub.ConnectAsync);
            _clients.Add(client);
            return client;
        }

        public IReadOnlyList<JsonNode> Log
        {
            get
            {
                var path = Path.Combine(Root, ".server", "log");
                if (!File.Exists(path)) return [];
                using var file = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                var text = file.ReadToEnd();
                var end = text.LastIndexOf('\n');
                if (end < 0) return [];
                return [.. text[..(end + 1)].Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!)];
            }
        }

        public IEnumerable<JsonNode> Got(string method) => Log.Where(message => (string?)message["method"] == method);

        public string LatestTextOf(string relativePath)
        {
            var uri = DocumentUri.From(Path.Combine(Root, relativePath));
            return (string)Log.Last(m => m["text"] is not null && (string?)m["params"]?["textDocument"]?["uri"] == uri)["text"]!;
        }

        public void WaitFor(Func<bool> condition, string what, params EditorClient[] clients)
        {
            for (var end = DateTime.UtcNow.AddSeconds(15); !Safe(condition); Thread.Sleep(5))
            {
                if (DateTime.UtcNow > end) Assert.Fail($"Timed out waiting for {what}.");
                foreach (var client in clients) client.Tick();
            }
            foreach (var client in clients) client.Tick();

            static bool Safe(Func<bool> check)
            {
                try { return check(); }
                catch (IOException) { return false; }
            }
        }

        public void Dispose()
        {
            foreach (var client in _clients) client.Dispose();
            Hub.DisposeAsync().AsTask().GetAwaiter().GetResult();
            try { if (Directory.Exists(Root)) FileOperations.Delete(Root); }
            catch (IOException) { }
        }
    }

    static ServerDefinition MakeDefinition(string scriptPath, string? initOptions = """{"o":1}""", string? settings = """{"a":{"b":2}}""", IReadOnlyDictionary<string, string>? env = null)
        => new("fake", FakeServer.CommandFor(scriptPath), new Dictionary<string, string> { [".fk"] = "fake" }, initOptions, settings, env);

    static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout, string what)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (true)
        {
            try { if (condition()) return; }
            catch (IOException) { }
            if (Environment.TickCount64 >= deadline) Assert.Fail($"Timed out waiting for {what}.");
            await Task.Delay(10);
        }
    }

    static bool IsProcessAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    static string CreateShortTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"tm-{Path.GetRandomFileName()[..6]}");
        Directory.CreateDirectory(dir);
        return FileNames.Real(dir);
    }

    [TestMethod]
    public void Two_editors_share_one_server_for_disjoint_files_and_deduplicate_handshake()
    {
        using var ws = new SharedWorkspace(
            answers: """ "#exitAfter": 400, "textDocument/hover": { "contents": { "kind": "plaintext", "value": "$text" } } """,
            files: [("a.fk", "alpha"), ("b.fk", "beta")]);

        var c1 = ws.AddClient();
        var c2 = ws.AddClient();

        c1.OpenReady("a.fk");
        c2.OpenReady("b.fk");
        ws.WaitFor(() => ws.Got("textDocument/didOpen").Count() == 2, "both files opened", c1, c2);

        Assert.HasCount(1, ws.Got("initialize"));
        Assert.HasCount(1, ws.Got("initialized"));
        Assert.HasCount(1, ws.Got("workspace/didChangeConfiguration"));

        c1.Type("1");
        c2.Type("2");
        ws.WaitFor(() => ws.LatestTextOf("a.fk") == "1alpha" && ws.LatestTextOf("b.fk") == "2beta", "edits from both clients", c1, c2);

        c1.Press("ctrl+k i");
        c1.WaitFor(app => app.Screen.Contains("│ 1alpha │"), "hover in c1");
        c2.Press("ctrl+k i");
        c2.WaitFor(app => app.Screen.Contains("│ 2beta │"), "hover in c2");

        c1.Press("escape", "ctrl+s", "ctrl+w");
        ws.WaitFor(() => ws.Got("textDocument/didClose").Count() == 1, "didClose for a.fk", c1, c2);
        c1.Quit();
        Assert.IsEmpty(ws.Got("shutdown"));

        c2.Press("escape", "ctrl+k i");
        c2.WaitFor(app => app.Screen.Contains("│ 2beta │"), "c2 still works after c1 quits");

        c2.Press("escape", "ctrl+s");
        c2.Quit();
        ws.WaitFor(() => ws.Got("exit").Any(), "the server to end with the last editor");
        Assert.HasCount(1, ws.Got("shutdown"));
        Assert.HasCount(1, ws.Got("exit"));
    }

    [TestMethod]
    [DataRow("2")]
    [DataRow("1")]
    public void Two_editors_editing_the_same_file_concurrently_work_with_both_sync_kinds(string sync)
    {
        using var ws = new SharedWorkspace(
            answers: """ "textDocument/hover": { "contents": { "kind": "plaintext", "value": "$text" } } """,
            sync: sync,
            files: ("a.fk", "hello\nworld"));

        var c1 = ws.AddClient();
        var c2 = ws.AddClient();

        c1.OpenReady("a.fk");
        c2.OpenReady("a.fk");
        ws.WaitFor(() => ws.Got("textDocument/didOpen").Count() == 1, "single didOpen", c1, c2);
        Assert.HasCount(1, ws.Got("textDocument/didOpen"));

        c1.Type("𠮟 ");
        ws.WaitFor(() => ws.LatestTextOf("a.fk") == "𠮟 hello\nworld", "c1 edit", c1, c2);

        c2.Press("down", "end");
        c2.Type(" 👍");
        ws.WaitFor(() => ws.LatestTextOf("a.fk") == "hello\nworld 👍", "c2 divergent edit reconciled", c1, c2);

        c1.Press("ctrl+k i");
        c1.WaitFor(app => app.Screen.Contains("│ 𠮟 hello │"), "hover sees c1 text");
        Assert.AreEqual("𠮟 hello\nworld", ws.LatestTextOf("a.fk"));

        c2.Press("ctrl+k i");
        c2.WaitFor(app => app.Screen.Contains("│ world 👍 │"), "hover sees c2 text");
        Assert.AreEqual("hello\nworld 👍", ws.LatestTextOf("a.fk"));

        c1.Press("escape");
        c1.Type("!");
        ws.WaitFor(() => ws.LatestTextOf("a.fk") == "𠮟 !hello\nworld", "c1 second edit", c1, c2);

        c1.Run(app => app.Workbench.CloseNow(app.Workbench.ActiveTab!));
        ws.WaitFor(() => ws.LatestTextOf("a.fk") == "hello\nworld 👍", "reconciled to remaining client c2", c1, c2);
        Assert.IsEmpty(ws.Got("textDocument/didClose"));

        c2.Run(app => app.Workbench.CloseNow(app.Workbench.ActiveTab!));
        ws.WaitFor(() => ws.Got("textDocument/didClose").Count() == 1, "didClose once last viewer closes", c1, c2);
    }

    [TestMethod]
    public async Task Concurrent_requests_remap_ids_and_forward_cancelRequest()
    {
        using var ws = new SharedWorkspace(
            answers: """
                "textDocument/diagnostic": { "#wait": "go", "then": { "kind": "full", "items": [] } },
                "textDocument/hover": { "contents": "quick hover" }
                """,
            capabilities: LspApp.AllFeatures + """, "diagnosticProvider": {} """,
            files: ("a.fk", "foo"));

        var def = MakeDefinition(ws.ScriptPath);
        var ready1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var s1 = new LanguageServer(def, def.Command[0], ws.Root, a => a(), 0, ws.Hub.ConnectAsync);
        var s2 = new LanguageServer(def, def.Command[0], ws.Root, a => a(), 0, ws.Hub.ConnectAsync);
        s1.StateChanged += () => { if (s1.State == ServerState.Ready) ready1.TrySetResult(); };
        s2.StateChanged += () => { if (s2.State == ServerState.Ready) ready2.TrySetResult(); };

        try
        {
            await Task.WhenAll(ready1.Task, ready2.Task).WaitAsync(TimeSpan.FromSeconds(10));
            var uri = DocumentUri.From(Path.Combine(ws.Root, "a.fk"));
            s1.Open(uri, "fake", 1, "foo");
            s2.Open(uri, "fake", 1, "foo");

            using var cancel = new CancellationTokenSource();
            var diagTask = s1.DiagnoseAsync(uri, null, cancel.Token);
            await WaitUntilAsync(() => ws.Got("textDocument/diagnostic").Count() == 1, TimeSpan.FromSeconds(10), "diagnostic request reached server");

            cancel.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => diagTask);

            var hoverTask = s2.HoverAsync(uri, new Position(0, 0));
            File.WriteAllText(Path.Combine(ws.Root, ".server", "go"), "");

            var hover = await hoverTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual("quick hover", hover.Text);

            await WaitUntilAsync(() => ws.Got("$/cancelRequest").Any(), TimeSpan.FromSeconds(10), "cancelRequest forwarded");
            var diagUpstreamId = (int)ws.Got("textDocument/diagnostic").Single()["id"]!;
            var hoverUpstreamId = (int)ws.Got("textDocument/hover").Single()["id"]!;
            var canceledUpstreamId = (int)ws.Got("$/cancelRequest").Single()["params"]!["id"]!;
            Assert.AreNotEqual(diagUpstreamId, hoverUpstreamId);
            Assert.AreEqual(diagUpstreamId, canceledUpstreamId);
        }
        finally
        {
            await Task.WhenAll(s1.StopAsync(), s2.StopAsync());
        }
    }

    [TestMethod]
    public void Server_to_client_requests_preserve_string_and_numeric_ids_and_route_applyEdit()
    {
        const string edit1 = """{ "changes": { "$root/a.fk": [{ "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 3 } }, "newText": "bar" }] } }""";
        const string edit2 = """{ "changes": { "$root/a.fk": [{ "range": { "start": { "line": 0, "character": 3 }, "end": { "line": 0, "character": 3 } }, "newText": "!" }] } }""";
        using var ws = new SharedWorkspace(
            answers: $$"""
                "textDocument/codeAction": [{ "title": "Fix", "command": "fix" }],
                "textDocument/diagnostic": { "kind": "full", "items": [] },
                "textDocument/hover": {
                    "#ask": { "id": 42, "method": "workspace/configuration", "params": { "items": [{ "section": "a.b" }] } },
                    "then": {
                        "#ask": { "id": "wf-1", "method": "workspace/workspaceFolders" },
                        "then": {
                            "#ask": { "id": 43, "method": "client/registerCapability", "params": { "registrations": [] } },
                            "then": {
                                "#ask": { "id": "ref-1", "method": "workspace/diagnostic/refresh" },
                                "then": {
                                    "#applyId": "unsolicited", "#apply": {{edit1}},
                                    "then": { "contents": "all answered" }
                                }
                            }
                        }
                    }
                },
                "workspace/executeCommand": {
                    "#applyId": "apply-str", "#apply": {{edit1}},
                    "then": {
                        "#applyId": 77, "#apply": {{edit2}},
                        "then": null
                    }
                }
                """,
            capabilities: LspApp.AllFeatures + """, "diagnosticProvider": {} """,
            files: [("a.fk", "foo"), ("b.fk", "baz")]);

        var c1 = ws.AddClient();
        var c2 = ws.AddClient();
        c1.OpenReady("b.fk");
        c2.OpenReady("a.fk");
        ws.WaitFor(() => ws.Got("textDocument/diagnostic").Count() >= 2, "initial diagnostics", c1, c2);
        var diagBeforeRefresh = ws.Got("textDocument/diagnostic").Count();

        c1.Press("ctrl+k i");
        c1.WaitFor(app => app.Screen.Contains("all answered"), "hover completed");

        var answers = ws.Log.Where(m => m["method"] is null).ToArray();
        var configAnswer = answers.Single(m => m["id"]?.ToJsonString() == "42");
        Assert.AreEqual(2, (int?)configAnswer["result"]![0]);

        var foldersAnswer = answers.Single(m => m["id"]?.ToJsonString() == "\"wf-1\"");
        Assert.AreEqual(DocumentUri.From(ws.Root), (string?)foldersAnswer["result"]![0]!["uri"]);

        Assert.IsTrue(answers.Any(m => m["id"]?.ToJsonString() == "43"));
        Assert.IsTrue(answers.Any(m => m["id"]?.ToJsonString() == "\"ref-1\""));

        var unsolicitedAnswer = answers.Single(m => m["id"]?.ToJsonString() == "\"unsolicited\"");
        Assert.IsFalse((bool)unsolicitedAnswer["result"]!["applied"]!);

        ws.WaitFor(() => ws.Got("textDocument/diagnostic").Count() >= diagBeforeRefresh + 2, "both clients refreshed diagnostics", c1, c2);

        c2.Press("ctrl+k .");
        c2.WaitFor(app => app.Screen.Contains("Fix"), "quick fix list");
        c2.Press("enter");
        c2.WaitFor(app => app.Text == "bar!", "both applyEdit edits applied to c2");

        ws.WaitFor(() => ws.Log.Any(m => m["id"]?.ToJsonString() == "77"), "numeric applyEdit reply logged", c1, c2);
        Assert.IsTrue((bool)ws.Log.Single(m => m["id"]?.ToJsonString() == "\"apply-str\"")["result"]!["applied"]!);
        Assert.IsTrue((bool)ws.Log.Single(m => m["id"]?.ToJsonString() == "77")["result"]!["applied"]!);
        Assert.AreEqual("baz", c1.Text);
    }

    [TestMethod]
    public void Disconnecting_an_editor_mid_applyEdit_unblocks_the_server_for_remaining_editors()
    {
        const string editClosed = """{ "changes": { "$root/closed.fk": [{ "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 3 } }, "newText": "bar" }] } }""";
        using var ws = new SharedWorkspace(
            answers: $$"""
                "textDocument/codeAction": [{ "title": "FixClosed", "command": "fix" }],
                "workspace/executeCommand": { "#apply": {{editClosed}}, "then": null },
                "textDocument/hover": { "contents": "still responsive" }
                """,
            files: [("a.fk", "foo"), ("b.fk", "ok"), ("closed.fk", "foo")]);

        var second = ws.AddClient();
        second.OpenReady("b.fk");

        using (var first = new EditorClient(ws.Root, ws.Hub.ConnectAsync))
        {
            first.OpenReady("a.fk");
            first.Press("ctrl+k .");
            first.WaitFor(app => app.Screen.Contains("FixClosed"), "quick fix list");
            first.Press("enter");
            first.WaitFor(app => app.Screen.Contains("開いていない 1 個のファイル"), "confirmation dialog blocking applyEdit");
        }

        ws.WaitFor(() => ws.Log.Any(m => m["id"]?.ToJsonString() == "\"apply\"" && m["method"] is null), "fallback applyEdit response sent", second);
        var applyReply = ws.Log.Single(m => m["id"]?.ToJsonString() == "\"apply\"" && m["method"] is null);
        Assert.IsFalse((bool)applyReply["result"]!["applied"]!);
        Assert.AreEqual("foo", File.ReadAllText(Path.Combine(ws.Root, "closed.fk")));

        second.Press("ctrl+k i");
        second.WaitFor(app => app.Screen.Contains("still responsive"), "second editor still responsive");
    }

    [TestMethod]
    public void Published_diagnostics_broadcast_to_all_clients_and_replay_to_late_joiners()
    {
        const string diag = """{ "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 3 } }, "severity": 1, "message": "bad symbol", "source": "fake" }""";
        using var ws = new SharedWorkspace(
            answers: $$"""
                "textDocument/hover": {
                    "#send": { "method": "textDocument/publishDiagnostics", "params": { "uri": "$root/a.fk", "version": 1, "diagnostics": [{{diag}}] } },
                    "then": { "contents": "published" }
                },
                "textDocument/definition": {
                    "#send": { "method": "textDocument/publishDiagnostics", "params": { "uri": "$root/a.fk", "diagnostics": [] } },
                    "then": null
                }
                """,
            files: [("a.fk", "bad"), ("b.fk", "ok")]);

        var c1 = ws.AddClient();
        var c2 = ws.AddClient();
        c1.OpenReady("a.fk");
        c2.OpenReady("b.fk");

        c1.Press("ctrl+k i");
        c1.WaitFor(app => app.Screen.Contains("エラー 1"), "c1 sees error");
        c2.WaitFor(app => app.Screen.Contains("エラー 1"), "c2 receives broadcast error");

        var c3 = ws.AddClient();
        c3.OpenReady("b.fk");
        c3.WaitFor(app => app.Screen.Contains("エラー 1"), "c3 receives replayed cached diagnostics");

        c1.Press("escape", "f12");
        c1.WaitFor(app => !app.Screen.Contains("エラー 1"), "c1 cleared");
        c2.WaitFor(app => !app.Screen.Contains("エラー 1"), "c2 cleared");
        c3.WaitFor(app => !app.Screen.Contains("エラー 1"), "c3 cleared");

        var c4 = ws.AddClient();
        c4.OpenReady("b.fk");
        c4.Press("ctrl+k shift+m");
        c4.WaitFor(app => app.Screen.Contains("問題はありません"), "c4 sees no stale errors");
    }

    [TestMethod]
    public void Upstream_startup_failure_and_mid_session_crash_propagate_exit_code_and_stderr_to_all_clients()
    {
        using (var ws = new SharedWorkspace(answers: "\"#exit\": 5", files: ("a.fk", "x")))
        {
            var c1 = ws.AddClient();
            var c2 = ws.AddClient();
            c1.Open("a.fk");
            c2.Open("a.fk");
            c1.WaitFor(app => app.Screen.Contains("(LSP エラー)"), "c1 failure");
            c2.WaitFor(app => app.Screen.Contains("(LSP エラー)"), "c2 failure");

            c1.ClickOn("(LSP エラー)");
            Assert.Contains("終了コード 5", c1.Screen);
            Assert.Contains("fake server started", c1.Screen);

            c2.ClickOn("(LSP エラー)");
            Assert.Contains("終了コード 5", c2.Screen);
            Assert.Contains("fake server started", c2.Screen);
        }

        using (var ws = new SharedWorkspace(answers: "\"#exitOn\": \"textDocument/hover\"", files: ("a.fk", "foo")))
        {
            var c1 = ws.AddClient();
            var c2 = ws.AddClient();
            c1.OpenReady("a.fk");
            c2.OpenReady("a.fk");

            c1.Press("ctrl+k i");
            c1.WaitFor(app => app.Screen.Contains("(LSP エラー)"), "c1 crash");
            c2.WaitFor(app => app.Screen.Contains("(LSP エラー)"), "c2 crash");

            c2.ClickOn("(LSP エラー)");
            Assert.Contains("終了コード 3", c2.Screen);
            Assert.Contains("fake server started", c2.Screen);

            c1.Press("f1");
            c1.Type("lsp.restart");
            c1.Press("enter");
            c1.WaitFor(app => app.Screen.Contains("(LSP)"), "c1 recovered after restart");
        }
    }

    [TestMethod]
    public void Restarting_in_one_editor_connects_the_others_to_the_new_server()
    {
        using var ws = new SharedWorkspace(files: [("a.fk", "one"), ("b.fk", "two")]);
        var c1 = ws.AddClient();
        var c2 = ws.AddClient();
        c1.OpenReady("a.fk");
        c2.OpenReady("b.fk");

        c1.Press("f1");
        c1.Type("lsp.restart");
        c1.Press("enter");
        ws.WaitFor(() => ws.Got("textDocument/didOpen").Count() == 4, "both files at the new server", c1, c2);
        Assert.HasCount(2, ws.Got("initialize"));

        c2.Type("!");
        ws.WaitFor(() => ws.LatestTextOf("b.fk") == "!two", "the edit at the new server", c1, c2);
        Assert.Contains("(LSP)", c1.Screen);
        Assert.Contains("(LSP)", c2.Screen);
    }

    [TestMethod]
    public void A_malformed_message_of_the_server_does_not_stop_the_ones_after_it()
    {
        using var ws = new SharedWorkspace(
            answers: """ "#notify": { "textDocument/publishDiagnostics": { "uri": 5 } }, "textDocument/hover": { "contents": "still here" } """,
            files: ("a.fk", "foo"));
        var c1 = ws.AddClient();
        c1.OpenReady("a.fk");
        c1.Press("ctrl+k i");
        c1.WaitFor(app => app.Screen.Contains("still here"), "the answer after the malformed message");
    }

    [TestMethod]
    public async Task A_socket_in_a_folder_that_someone_else_controls_is_not_used()
    {
        if (OperatingSystem.IsWindows()) return;
        // The path of a socket has to be short. Otherwise it goes to another folder.
        var theirs = Directory.CreateDirectory($"/tmp/tm-{Path.GetRandomFileName()[..6]}").FullName;
        var link = theirs + "-l";
        Directory.CreateSymbolicLink(link, theirs);
        using var ws = new SharedWorkspace(files: ("a.fk", "secret"));
        var def = MakeDefinition(ws.ScriptPath);
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(Path.Combine(theirs, $"{LspDaemon.KeyOf(def, def.Command[0], ws.Root)}.sock")));
        listener.Listen();
        try
        {
            var error = await Assert.ThrowsExactlyAsync<IOException>(() => LspDaemon.ConnectAsync(def, def.Command[0], ws.Root, 0, CancellationToken.None, new LspDaemonOptions(link)));
            Assert.Contains("安全でない", error.Message);
            Assert.IsFalse(listener.Poll(0, SelectMode.SelectRead), "Nothing may connect to the socket.");
        }
        finally
        {
            Directory.Delete(link);
            FileOperations.Delete(theirs);
        }
    }

    [TestMethod]
    public void Setting_lsp_shared_false_uses_direct_mode_and_toggling_restarts_server()
    {
        using var ws = new SharedWorkspace(shared: false, files: ("a.fk", "hello"));
        var c1 = ws.AddClient();
        var c2 = ws.AddClient();
        c1.OpenReady("a.fk");
        c2.OpenReady("a.fk");
        ws.WaitFor(() => ws.Got("initialize").Count() == 2, "two separate servers in direct mode", c1, c2);

        Assert.IsTrue(c1.Run(app => app.Workbench.ChangeSettings(("lsp.shared", true))));
        ws.WaitFor(() => ws.Got("initialize").Count() == 3 && ws.Got("shutdown").Count() == 1, "c1 restarted into shared mode", c1, c2);
        c1.WaitFor(app => app.Screen.Contains("(LSP)"), "c1 ready in shared mode");
    }

    [TestMethod]
    public void Daemon_identity_key_groups_equivalent_definitions_and_separates_differences()
    {
        var root = CreateShortTempDir();
        var otherRoot = CreateShortTempDir();
        try
        {
            var env1 = new Dictionary<string, string> { ["A"] = "1", ["B"] = "2" };
            var env1Reordered = new Dictionary<string, string> { ["B"] = "2", ["A"] = "1" };
            var envDiff = new Dictionary<string, string> { ["A"] = "9", ["B"] = "2" };

            var a = new ServerDefinition("one", ["srv", "--stdio"], new Dictionary<string, string> { [".a"] = "a" }, """{"x": 1, "y": 2}""", """{"k": {"b": 2, "a": 1}}""", env1);
            var equivalent = new ServerDefinition("two", ["/usr/bin/srv", "--stdio"], new Dictionary<string, string> { [".b"] = "b" }, """{"y":2,"x":1}""", """{"k":{"a":1,"b":2}}""", env1Reordered);
            var diffArgs = a with { Command = ["srv", "--tcp"] };
            var diffInit = a with { InitializationOptions = """{"x": 2}""" };
            var diffSettings = a with { Settings = """{"k": {"a": 9}}""" };
            var diffEnv = a with { Env = envDiff };

            var keyA = LspDaemon.KeyOf(a, "/usr/bin/srv", root, maxThreads: 4);
            Assert.AreEqual(keyA, LspDaemon.KeyOf(equivalent, "/usr/bin/srv", root, maxThreads: 4));
            Assert.AreNotEqual(keyA, LspDaemon.KeyOf(a, "/usr/bin/srv", root, maxThreads: 2));
            Assert.AreNotEqual(keyA, LspDaemon.KeyOf(diffEnv, "/usr/bin/srv", root, maxThreads: 4));
            Assert.AreNotEqual(keyA, LspDaemon.KeyOf(diffArgs, "/usr/bin/srv", root, maxThreads: 4));
            Assert.AreNotEqual(keyA, LspDaemon.KeyOf(diffInit, "/usr/bin/srv", root, maxThreads: 4));
            Assert.AreNotEqual(keyA, LspDaemon.KeyOf(diffSettings, "/usr/bin/srv", root, maxThreads: 4));
            Assert.AreNotEqual(keyA, LspDaemon.KeyOf(a, "/opt/bin/srv", root, maxThreads: 4));
            Assert.AreNotEqual(keyA, LspDaemon.KeyOf(a, "/usr/bin/srv", otherRoot, maxThreads: 4));
        }
        finally
        {
            Directory.Delete(root, true);
            Directory.Delete(otherRoot, true);
        }
    }

    [TestMethod]
    public async Task Real_ipc_daemon_shares_across_clients_survives_sigkill_and_sighup_and_ends_with_the_last_client()
    {
        var ipcDir = CreateShortTempDir();
        using var ws = new SharedWorkspace(
            answers: """ "#pidFile": "upstream.pid", "#child": true, "#exitAfter": 400, "textDocument/hover": { "contents": "$text" } """,
            files: [("a.fk", "hello"), ("b.fk", "world")]);
        var options = new LspDaemonOptions(ipcDir, [Environment.ProcessPath!, TestDaemonEntry.DaemonOption]);
        var readyFile = Path.Combine(ws.Root, ".server", "client1.ready");
        Process? externalClient = null;
        LanguageServer? client2 = null;

        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!, [TestDaemonEntry.ClientOption, ipcDir, ws.Root, ws.ScriptPath, readyFile])
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            externalClient = Process.Start(psi)!;
            await WaitUntilAsync(() => File.Exists(readyFile), TimeSpan.FromSeconds(15), "external client 1 ready");
            var client1Pid = int.Parse(File.ReadAllText(readyFile).Trim());

            await WaitUntilAsync(() => ws.Got("textDocument/didOpen").Count() == 1, TimeSpan.FromSeconds(10), "client 1 didOpen reached upstream");
            var upstreamPid = int.Parse(File.ReadAllLines(Path.Combine(ws.Root, ".server", "upstream.pid")).Single().Trim());
            var initMsg = ws.Got("initialize").Single();
            var childPid = (int)initMsg["childPid"]!;
            var daemonPid = (int)initMsg["params"]!["processId"]!;
            Assert.IsTrue(IsProcessAlive(upstreamPid));
            Assert.IsTrue(IsProcessAlive(childPid));
            Assert.AreNotEqual(client1Pid, daemonPid);
            Assert.AreNotEqual(Environment.ProcessId, daemonPid);

            if (!OperatingSystem.IsWindows())
            {
                Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(ipcDir));
                var sock = Directory.EnumerateFileSystemEntries(ipcDir, "*.sock").Single();
                Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(sock));
                Assert.AreEqual(0, kill(daemonPid, SIGHUP));
                Assert.IsTrue(IsProcessAlive(daemonPid), "daemon survived SIGHUP");
            }

            var def = MakeDefinition(ws.ScriptPath);
            var ready2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            client2 = new LanguageServer(def, def.Command[0], ws.Root, a => a(), 0, (d, p, r, mt, c) => LspDaemon.ConnectAsync(d, p, r, mt, c, options));
            client2.StateChanged += () => { if (client2.State == ServerState.Ready) ready2.TrySetResult(); };
            await ready2.Task.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.HasCount(1, ws.Got("initialize"));

            var bUri = DocumentUri.From(Path.Combine(ws.Root, "b.fk"));
            client2.Open(bUri, "fake", 1, "world");

            externalClient.Kill(entireProcessTree: false);
            await externalClient.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));

            await WaitUntilAsync(() => ws.Got("textDocument/didClose").Count() == 1, TimeSpan.FromSeconds(5), "client 1 file closed on disconnect");
            Assert.IsTrue(IsProcessAlive(upstreamPid));
            var hover = await client2.HoverAsync(bUri, new Position(0, 0)).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual("world", hover.Text);

            await client2.StopAsync().WaitAsync(TimeSpan.FromSeconds(15));
            await WaitUntilAsync(() => !IsProcessAlive(upstreamPid) && !IsProcessAlive(childPid) && !IsProcessAlive(daemonPid), TimeSpan.FromSeconds(15), "upstream tree exited after last client");
            Assert.HasCount(1, ws.Got("shutdown"));
            Assert.HasCount(1, ws.Got("exit"));
        }
        finally
        {
            if (client2 is not null) await client2.StopAsync();
            if (externalClient is not null)
            {
                try { if (!externalClient.HasExited) externalClient.Kill(entireProcessTree: false); } catch { }
                externalClient.Dispose();
            }
            try { if (Directory.Exists(ipcDir)) FileOperations.Delete(ipcDir); } catch (IOException) { }
        }
    }

    [TestMethod]
    public async Task Real_ipc_daemon_kills_a_hanging_upstream_when_the_last_client_is_sigkilled()
    {
        var ipcDir = CreateShortTempDir();
        using var ws = new SharedWorkspace(
            answers: """ "#pidFile": "upstream.pid", "shutdown": { "#wait": "never", "then": null } """,
            files: ("a.fk", "hello"));
        var readyFile = Path.Combine(ws.Root, ".server", "client1.ready");
        Process? externalClient = null;

        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!, [TestDaemonEntry.ClientOption, ipcDir, ws.Root, ws.ScriptPath, readyFile])
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            externalClient = Process.Start(psi)!;
            await WaitUntilAsync(() => File.Exists(readyFile), TimeSpan.FromSeconds(15), "external client ready");
            var upstreamPid = int.Parse(File.ReadAllLines(Path.Combine(ws.Root, ".server", "upstream.pid")).Single().Trim());
            Assert.IsTrue(IsProcessAlive(upstreamPid));

            externalClient.Kill(entireProcessTree: false);
            await externalClient.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(() => !IsProcessAlive(upstreamPid), TimeSpan.FromSeconds(15), "hanging upstream killed after last client SIGKILL");
        }
        finally
        {
            if (externalClient is not null)
            {
                try { if (!externalClient.HasExited) externalClient.Kill(entireProcessTree: false); } catch { }
                externalClient.Dispose();
            }
            try { if (Directory.Exists(ipcDir)) FileOperations.Delete(ipcDir); } catch (IOException) { }
        }
    }

    [TestMethod]
    public async Task Real_ipc_daemon_concurrent_startup_spawns_only_one_upstream_and_forwards_maxThreads_and_env()
    {
        var ipcDir = CreateShortTempDir();
        using var ws = new SharedWorkspace(
            answers: """ "#pidFile": "upstream.pid", "textDocument/hover": { "contents": "shared ok" } """,
            files: ("a.fk", "hello"));
        var def = MakeDefinition(ws.ScriptPath, env: new Dictionary<string, string> { ["TUE_CUSTOM_FLAG"] = "shared-env" });
        var options = new LspDaemonOptions(ipcDir, [Environment.ProcessPath!, TestDaemonEntry.DaemonOption]);

        if (!OperatingSystem.IsWindows())
        {
            var endpoint = Path.Combine(ipcDir, $"{LspDaemon.KeyOf(def, def.Command[0], ws.Root, maxThreads: 3)}.sock");
            File.WriteAllText(endpoint, "stale");
        }

        var servers = new LanguageServer[5];
        var ready = new TaskCompletionSource[5];
        try
        {
            for (var i = 0; i < servers.Length; i++)
            {
                var idx = i;
                ready[idx] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                servers[idx] = new LanguageServer(def, def.Command[0], ws.Root, a => a(), maxThreads: 3, (d, p, r, mt, c) => LspDaemon.ConnectAsync(d, p, r, mt, c, options));
                servers[idx].StateChanged += () => { if (servers[idx].State == ServerState.Ready) ready[idx].TrySetResult(); };
            }

            await Task.WhenAll(ready.Select(t => t.Task)).WaitAsync(TimeSpan.FromSeconds(15));
            Assert.HasCount(1, ws.Got("initialize"));
            var pids = File.ReadAllLines(Path.Combine(ws.Root, ".server", "upstream.pid"));
            Assert.HasCount(1, pids);

            var initEnv = ws.Got("initialize").Single()["env"]!;
            Assert.AreEqual("3", (string?)initEnv["GOMAXPROCS"]);
            Assert.AreEqual("shared-env", (string?)initEnv["TUE_CUSTOM_FLAG"]);

            var uri = DocumentUri.From(Path.Combine(ws.Root, "a.fk"));
            servers[0].Open(uri, "fake", 1, "hello");
            var hovers = await Task.WhenAll(servers.Select(s => s.HoverAsync(uri, new Position(0, 0)))).WaitAsync(TimeSpan.FromSeconds(10));
            foreach (var h in hovers) Assert.AreEqual("shared ok", h.Text);
        }
        finally
        {
            await Task.WhenAll(servers.Where(s => s is not null).Select(s => s.StopAsync()));
            try { if (Directory.Exists(ipcDir)) FileOperations.Delete(ipcDir); } catch (IOException) { }
        }
    }

    [TestMethod]
    public async Task Real_ipc_daemon_propagates_startup_exit_code_and_stderr()
    {
        var ipcDir = CreateShortTempDir();
        using var ws = new SharedWorkspace(answers: "\"#exit\": 5", files: ("a.fk", "x"));
        var def = MakeDefinition(ws.ScriptPath);
        var options = new LspDaemonOptions(ipcDir, [Environment.ProcessPath!, TestDaemonEntry.DaemonOption]);
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new LanguageServer(def, def.Command[0], ws.Root, a => a(), 0, (d, p, r, mt, c) => LspDaemon.ConnectAsync(d, p, r, mt, c, options));
        server.StateChanged += () => { if (server.State == ServerState.Failed) failed.TrySetResult(); };

        try
        {
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Contains("終了コード 5", server.Problem);
            Assert.Contains("fake server started", server.Problem);
        }
        finally
        {
            await server.StopAsync();
            try { if (Directory.Exists(ipcDir)) FileOperations.Delete(ipcDir); } catch (IOException) { }
        }
    }

    const int SIGHUP = 1;

    [DllImport("libc", ExactSpelling = true)]
    static extern int kill(int pid, int sig);
}
