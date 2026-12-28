using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Nodes;

namespace Tue.Tests.Lsp;

[TestClass]
public class SyncTests
{
    [TestMethod]
    [DataRow("2")]
    [DataRow("1")]
    [DataRow("""{ "openClose": true, "change": 2, "save": { "includeText": true } }""")]
    public void The_server_has_the_text_that_the_user_sees(string sync)
    {
        using var lsp = new LspApp(sync: sync, files: ("dir a/日本 #1.fk", "一\r\n𠮟る👍 two\r\n"));
        lsp.Open("dir a/日本 #1.fk");
        var opened = lsp.Got("textDocument/didOpen").Single()["params"]!["textDocument"]!;
        Assert.AreEqual("fake", (string?)opened["languageId"]);
        Assert.AreEqual(lsp.App.PathOf("dir a/日本 #1.fk").Replace('/', Path.DirectorySeparatorChar), Tue.Lsp.DocumentUri.ToPath((string)opened["uri"]!));
        lsp.App.Press("down", "end");
        lsp.App.Type("あ");
        lsp.App.Press("enter", "ctrl+z", "up");
        lsp.App.Type("x");
        lsp.App.WaitFor(() => lsp.TextAtServer == lsp.App.Text, "the edits");
        Assert.Contains("𠮟る👍 two", lsp.TextAtServer);
        lsp.App.Press("ctrl+s");
        lsp.WaitForMessage("textDocument/didSave");
        if (sync.StartsWith('{')) Assert.AreEqual(lsp.App.Text, (string?)lsp.Got("textDocument/didSave").Single()["params"]!["text"]);
        lsp.App.Press("ctrl+w");
        lsp.WaitForMessage("textDocument/didClose");
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    public void The_server_still_has_the_text_after_random_edits(int seed)
    {
        string[] keys = ["left", "right", "up", "down", "home", "end", "shift+left", "shift+down", "enter", "backspace", "delete", "tab", "shift+tab", "ctrl+z", "ctrl+z", "ctrl+y", "alt+up", "alt+down", "ctrl+x", "ctrl+v", "ctrl+k k", "ctrl+k j", "ctrl+a", "ctrl+s"];
        string[] texts = ["日本語", "𠮟", "👨‍👩‍👧", "ﾊﾞ", "a b", "{", "}", "x\ty"];
        var random = new Random(seed);
        using var lsp = new LspApp(files: ("a.fk", "class 日本\r\n{\r\n    // 𠮟る and 👨‍👩‍👧\r\n\tf(\"が\");\r\n}\r\n"));
        lsp.Open("a.fk");
        for (var i = 1; i <= 400; i++)
        {
            if (random.Next(3) == 0) lsp.App.Driver.SendRaw(texts[random.Next(texts.Length)]);
            else lsp.App.Press(keys[random.Next(keys.Length)]);
            lsp.App.Tick();
            if (random.Next(80) == 0) File.WriteAllText(lsp.App.PathOf("a.fk"), $"another program\n{random.Next()}\n日本語\n");
            if (random.Next(80) == 0) lsp.App.Workbench.NotifyFilesChanged();
            if (i % 100 == 0) lsp.App.WaitFor(() => lsp.TextAtServer == lsp.App.Text, $"the text after {i} edits");
        }
    }

    [TestMethod]
    public void Another_path_or_a_closed_tab_reaches_the_server()
    {
        using var lsp = new LspApp(files: [("a.fk", "a"), ("b.fk", "b"), ("c.txt", "c")]);
        lsp.Open("a.fk");
        lsp.Open("b.fk");
        lsp.App.Open("c.txt");
        lsp.App.Workbench.OnPathRenamed(lsp.App.PathOf("a.fk"), lsp.App.PathOf("d.fk"));
        lsp.WaitForMessage("textDocument/didOpen", 3);
        Assert.EndsWith("a.fk", (string)lsp.Got("textDocument/didClose").Single()["params"]!["textDocument"]!["uri"]!);
        Assert.EndsWith("d.fk", (string)lsp.Got("textDocument/didOpen").Last()["params"]!["textDocument"]!["uri"]!);
        Assert.HasCount(1, lsp.Got("initialize"));
        Assert.DoesNotContain("LSP", lsp.App.Screen);
    }

    [TestMethod]
    public void The_server_learns_its_settings()
    {
        using var lsp = new LspApp(files: ("a.fk", ""));
        lsp.Open("a.fk");
        var start = lsp.Got("initialize").Single()["params"]!;
        Assert.AreEqual(1, (int?)start["initializationOptions"]!["o"]);
        Assert.AreEqual(Environment.ProcessId, (int?)start["processId"]);
        Assert.AreEqual(2, (int?)lsp.Got("workspace/didChangeConfiguration").Single()["params"]!["settings"]!["a"]!["b"]);
    }

    [TestMethod]
    public void The_server_ends_with_the_editor()
    {
        using var lsp = new LspApp(""" "#exitAfter": 400 """, files: ("a.fk", ""));
        lsp.Open("a.fk");
        lsp.App.Workbench.Quit();
        lsp.WaitForMessage("exit");
        Assert.HasCount(1, lsp.Got("shutdown"));
        Assert.HasCount(1, lsp.Got("exit"));
    }

    [TestMethod]
    [DataRow("signatureHelp", """{ "signatures": [{ "label": "foo(a)", "parameters": [{ "label": [2] }] }] }""", "ctrl+k shift+i")]
    [DataRow("formatting", """[{ "range": RANGE, "newText": null }]""", "shift+alt+f")]
    [DataRow("completion", """[{ "label": null }]""", "ctrl+k space")]
    [DataRow("definition", """[{ "range": RANGE }]""", "f12")]
    public void An_answer_that_breaks_the_protocol_is_told_and_does_no_harm(string method, string answer, string key)
    {
        const string range = """{ "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 3 } }""";
        using var lsp = new LspApp($"\"textDocument/{method}\": {answer.Replace("RANGE", range)}, \"textDocument/hover\": {{ \"contents\": \"still there\" }}", files: ("a.fk", "foo"));
        lsp.Open("a.fk");
        lsp.App.Press(key);
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("言語サーバーの答え"), "the message");
        lsp.App.Press("ctrl+k i");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("still there"), "the next answer");
        Assert.AreEqual("foo", lsp.App.Text);
    }

    [TestMethod]
    [DataRow("\"#exit\": 7", "終了コード 7")]
    [DataRow("\"#exitOn\": \"initialize\"", "終了コード 3")]
    public void A_server_that_ends_at_the_start_tells_why(string script, string reason)
    {
        using var lsp = new LspApp(script, files: ("a.fk", ""));
        lsp.App.Open("a.fk");
        lsp.App.WaitFor(() => lsp.App.Screen.Contains("(LSP エラー)"), "the failure");
        lsp.App.Type("x");
        Assert.AreEqual("x", lsp.App.Text);
        lsp.App.ClickOn("(LSP エラー)");
        Assert.Contains(reason, lsp.App.Screen);
        Assert.Contains("fake server started", lsp.App.Screen);
    }

    [TestMethod]
    public void A_missing_program_is_no_error_and_a_wrong_entry_is_one()
    {
        using var app = new TestApp(100, 30, root => { }, (".settings/settings.json", """{ "lsp": { "servers": { "x": { "command": ["surely-not-installed"], "languages": { ".fk": "f" } } } } }"""), ("a.fk", ""));
        app.Open("a.fk");
        app.Type("x");
        Assert.DoesNotContain("LSP", app.Screen);
        app.Write(".settings/settings.json", """{ "lsp": { "servers": { "x": {} } } }""");
        app.Open(".settings/settings.json");
        app.Type(" ");
        app.Press("ctrl+s");
        Assert.Contains("lsp.servers.x", app.Screen);
    }

    [TestMethod]
    public void Saved_settings_restart_only_a_server_that_changed()
    {
        using var lsp = new LspApp(files: ("a.fk", ""));
        lsp.Open("a.fk");
        void Save(string from, string to)
        {
            var editor = lsp.App.Open(".settings/settings.json");
            editor.Document.Buffer.SetLines([lsp.App.Text.Replace(from, to)]);
            lsp.App.Press("ctrl+s", "ctrl+w");
        }
        Save("{ \"lsp\"", "{ \"editor\": { \"tabSize\": 2 }, \"lsp\"");
        lsp.App.Type("x");
        lsp.App.WaitFor(() => lsp.TextAtServer == "x", "the edit");
        Assert.HasCount(1, lsp.Got("initialize"));
        Save("\"b\": 2", "\"b\": 3");
        lsp.WaitForMessage("textDocument/didOpen", 2);
        Assert.AreEqual(3, (int?)lsp.Got("workspace/didChangeConfiguration").Last()["params"]!["settings"]!["a"]!["b"]);
        Assert.AreEqual("x", lsp.TextAtServer);
        Save("\"lsp\": {", "\"lsp\": { \"enabled\": false,");
        Assert.DoesNotContain("LSP", lsp.App.Screen);
        lsp.WaitForMessage("shutdown", 2);
    }

    [TestMethod]
    public void Another_folder_gets_another_server()
    {
        using var lsp = new LspApp(files: [("a.fk", ""), ("sub/b.fk", "")]);
        lsp.Open("a.fk");
        lsp.App.Workbench.OpenFolder("sub");
        lsp.WaitForMessage("initialize", 2);
        Assert.EndsWith("/sub", (string)lsp.Got("initialize").Last()["params"]!["rootUri"]!);
    }

    [TestMethod]
    public void An_unused_server_stops_after_the_idle_timeout_and_starts_again_when_needed()
    {
        using var lsp = new LspApp(files: ("a.fk", "first"));
        Assert.IsTrue(lsp.App.Workbench.ChangeSettings(("lsp.idleTimeout", 1)));
        lsp.Open("a.fk");
        var firstPid = (int)lsp.Got("initialize").Single()["pid"]!;

        lsp.App.Press("ctrl+w");
        lsp.WaitForMessage("textDocument/didClose");
        lsp.WaitForMessage("shutdown");
        lsp.WaitForMessage("exit");

        lsp.Open("a.fk");
        Assert.HasCount(2, lsp.Got("initialize"));
        Assert.AreNotEqual(firstPid, (int)lsp.Got("initialize").Last()["pid"]!);
        lsp.App.Type("!");
        lsp.App.WaitFor(() => lsp.TextAtServer == "!first", "the edit on the fresh server");
    }

    [TestMethod]
    public void Thread_limits_and_server_environment_reach_the_server_and_restart_it_on_change()
    {
        using var lsp = new LspApp(files: [("a.fk", ""), ("b.c", "")]);
        var wrapper = lsp.App.PathOf(OperatingSystem.IsWindows() ? ".server/clangd.cmd" : ".server/clangd");
        File.WriteAllText(wrapper, OperatingSystem.IsWindows()
            ? $"@\"{Environment.ProcessPath}\" %*\r\n"
            : $"#!/bin/sh\nexec \"{Environment.ProcessPath}\" \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(wrapper, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var fakeCommand = new JsonArray([.. FakeServer.CommandFor(lsp.App.PathOf(".server/script")).Select(p => (JsonNode)p!)]);
        var clangdCommand = new JsonArray((JsonNode)wrapper, "--fake-language-server", lsp.App.PathOf(".server/script"));
        lsp.App.Write(".settings/settings.json", $$"""
            {
              "lsp": {
                "maxThreads": 3,
                "servers": {
                  "fake": {
                    "command": {{fakeCommand.ToJsonString()}},
                    "languages": { ".fk": "fake" },
                    "env": { "TUE_TEST_ENV": "日本語", "NoDefaultCurrentDirectoryInExePath": "0" }
                  },
                  "clangd": {
                    "command": {{clangdCommand.ToJsonString()}}
                  }
                }
              }
            }
            """);
        lsp.App.Workbench.ChangeSettings();

        lsp.Open("a.fk");
        var firstEnv = lsp.Got("initialize").Single()["env"]!;
        Assert.AreEqual("3", (string?)firstEnv["GOMAXPROCS"]);
        Assert.AreEqual("3", (string?)firstEnv["RAYON_NUM_THREADS"]);
        Assert.AreEqual("3", (string?)firstEnv["OMP_NUM_THREADS"]);
        Assert.AreEqual("3", (string?)firstEnv["UV_THREADPOOL_SIZE"]);
        Assert.AreEqual("日本語", (string?)firstEnv["TUE_TEST_ENV"]);
        Assert.AreEqual("1", (string?)firstEnv["NoDefaultCurrentDirectoryInExePath"]);

        Assert.IsTrue(lsp.App.Workbench.ChangeSettings(("lsp.maxThreads", 5)));
        lsp.WaitForMessage("initialize", 2);
        var secondEnv = lsp.Got("initialize").Last()["env"]!;
        Assert.AreEqual("5", (string?)secondEnv["GOMAXPROCS"]);
        Assert.AreEqual("日本語", (string?)secondEnv["TUE_TEST_ENV"]);

        lsp.App.Write(".settings/settings.json", lsp.App.Read(".settings/settings.json")
            .Replace("\"TUE_TEST_ENV\": \"日本語\"", "\"TUE_TEST_ENV\": \"変更後\", \"GOMAXPROCS\": \"8\""));
        lsp.App.Workbench.ChangeSettings();
        lsp.WaitForMessage("initialize", 3);
        var thirdEnv = lsp.Got("initialize").Last()["env"]!;
        Assert.AreEqual("8", (string?)thirdEnv["GOMAXPROCS"]);
        Assert.AreEqual("5", (string?)thirdEnv["RAYON_NUM_THREADS"]);
        Assert.AreEqual("変更後", (string?)thirdEnv["TUE_TEST_ENV"]);

        lsp.Open("b.c");
        Assert.HasCount(4, lsp.Got("initialize"));
        CollectionAssert.AreEqual(new[] { "-j=5" }, lsp.Got("initialize").Last()["args"]!.AsArray().Select(a => (string)a!).ToArray());
    }

    [TestMethod]
    public void A_killed_editor_kills_the_whole_server_process_tree_at_once()
    {
        using var lsp = new LspApp("\"#child\": true", files: ("a.fk", ""));
        lsp.Open("a.fk");
        var started = lsp.Got("initialize").Single();
        using var server = Process.GetProcessById((int)started["pid"]!);
        using var child = Process.GetProcessById((int)started["childPid"]!);
        try
        {
            Assert.IsFalse(server.HasExited);
            Assert.IsFalse(child.HasExited);

            var killed = (Action?)typeof(Tue.App.Workbench).GetField("Killed", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(lsp.App.Workbench);
            killed!.Invoke();

            lsp.App.WaitFor(() => server.HasExited && child.HasExited, "the killed server process tree");
            Assert.IsEmpty(lsp.Got("shutdown"));
        }
        finally
        {
            try { if (!child.HasExited) child.Kill(entireProcessTree: true); } catch { }
            try { if (!server.HasExited) server.Kill(entireProcessTree: true); } catch { }
        }
    }
}
