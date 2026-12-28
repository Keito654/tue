using System.Text.Json.Nodes;
using Tue.Tests;

namespace Tue.Tests.Lsp;

sealed class LspApp : IDisposable
{
    public const string AllFeatures = """
        "completionProvider": { "triggerCharacters": ["."] }, "hoverProvider": true, "definitionProvider": true, "implementationProvider": true, "typeDefinitionProvider": true,
        "referencesProvider": true, "renameProvider": true, "documentFormattingProvider": true, "documentRangeFormattingProvider": true,
        "documentSymbolProvider": true, "codeActionProvider": { "resolveProvider": true }, "signatureHelpProvider": { "triggerCharacters": ["(", ","] }, "executeCommandProvider": { "commands": ["fix"] }
        """;

    /// <param name="answers">The script of the server, without its braces and "capabilities".</param>
    public LspApp(string answers = "", string capabilities = AllFeatures, string sync = "2", string languages = """{ ".fk": "fake" }""", params (string Path, string Text)[] files)
    {
        App = new TestApp(100, 30, root =>
        {
            Directory.CreateDirectory(Path.Combine(root, ".server"));
            File.WriteAllText(Path.Combine(root, ".server", "script"), $$"""{ "capabilities": { "textDocumentSync": {{sync}}, {{capabilities}} } {{(answers.Length > 0 ? "," : "")}} {{answers.Replace("$root", Tue.Lsp.DocumentUri.From(root))}} }""");
            WriteSettings(root, languages);
        }, files);
        App.Workbench.ShowSidebar(false);
    }

    void WriteSettings(string root, string languages)
    {
        Directory.CreateDirectory(Path.Combine(root, ".settings"));
        var command = new JsonArray([.. FakeServer.CommandFor(Path.Combine(root, ".server", "script")).Select(part => JsonValue.Create(part))]);
        File.WriteAllText(Path.Combine(root, ".settings", "settings.json"), $$"""{ "lsp": { "servers": { "fake": { "command": {{command.ToJsonString()}}, "languages": {{languages}}, "initializationOptions": { "o": 1 }, "settings": { "a": { "b": 2 } } } } } }""");
    }

    public TestApp App { get; }

    public IReadOnlyList<JsonNode> Log
    {
        get
        {
            var path = App.PathOf(".server/log");
            if (!File.Exists(path)) return [];
            using var file = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            var text = file.ReadToEnd();
            return [.. text[..(text.LastIndexOf('\n') + 1)].Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!)];
        }
    }

    public IEnumerable<JsonNode> Got(string method) => Log.Where(message => (string?)message["method"] == method);

    public void WaitForMessage(string method, int count = 1) => App.WaitFor(() => Got(method).Count() >= count, $"{count} x {method}");

    public void Open(string path)
    {
        var before = Got("textDocument/didOpen").Count();
        App.Open(path);
        WaitForMessage("textDocument/didOpen", before + 1);
        App.WaitFor(() => App.Screen.Contains("(LSP)"), "the server");
    }

    /// <summary>Gives a late answer time to do something wrong.</summary>
    public void Idle()
    {
        for (var i = 0; i < 30; i++) { App.Tick(); Thread.Sleep(5); }
    }

    public string TextAtServer => (string)Log.Last(message => message["text"] is not null)["text"]!;

    public void Dispose()
    {
        App.Workbench.Quit();
        App.Dispose();
    }
}
