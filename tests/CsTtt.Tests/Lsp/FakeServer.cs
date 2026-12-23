using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CsTtt.Lsp;

namespace CsTtt.Tests.Lsp;

/// <summary>A language server that does what a script says. The test program itself runs it, in a process of its own, so that the tests cover the launch, the framing and the end on every system.</summary>
/// <remarks>
/// The script is a JSON object. "capabilities" is what the server announces. Every other name is a method with its answer, in which "$text" stands
/// for the text that the server has of the document. An answer { "#error": "message" } is an error, { "#wait": "file", "then": answer } waits until the
/// file exists, and { "#exit": 3 } ends the process. "#notify" sends { "method": parameters } after a document was opened or changed.
/// Everything that arrives is written to the file "log" next to the script, one message in a line.
/// </remarks>
static class FakeServer
{
    const string Option = "--fake-language-server";

    [ModuleInitializer]
    internal static void Start()
    {
        // Servers that happen to be installed on this computer must not take part in the tests.
        Programs.SearchPath = "";
        if (Environment.GetCommandLineArgs() is not [_, Option, var script]) return;
        Run(script);
        Environment.Exit(0);
    }

    public static string[] CommandFor(string script) => [Environment.ProcessPath!, Option, script];

    static void Run(string scriptPath)
    {
        var script = JsonNode.Parse(File.ReadAllText(scriptPath))!.AsObject();
        var log = Path.Combine(Path.GetDirectoryName(scriptPath)!, "log");
        var texts = new Dictionary<string, string>();
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        Console.Error.WriteLine("fake server started");
        if (script["#exit"] is { } atOnce) Environment.Exit((int)atOnce);

        while (Receive(input) is { } message)
        {
            var (method, parameters) = ((string?)message["method"] ?? "answer", message["params"]);
            var uri = (string?)parameters?["textDocument"]?["uri"] ?? "";
            if (method == "textDocument/didOpen") texts[uri] = (string)parameters!["textDocument"]!["text"]!;
            if (method == "textDocument/didChange") foreach (var change in parameters!["contentChanges"]!.AsArray()) texts[uri] = Changed(texts[uri], change!);
            if (method is "textDocument/didOpen" or "textDocument/didChange") message["text"] = texts[uri];
            File.AppendAllText(log, message.ToJsonString() + "\n");
            if (method is "textDocument/didOpen" or "textDocument/didChange" && script["#notify"] is JsonObject notes)
                foreach (var (name, note) in notes) Send(new() { ["method"] = name, ["params"] = Filled(note, uri) });
            if (method == "exit") return;
            if (message["id"] is not { } id || method == "answer") continue;

            var answer = method switch
            {
                "initialize" => new JsonObject { ["capabilities"] = script["capabilities"]?.DeepClone() ?? new JsonObject() },
                _ => Filled(script[method], uri),
            };
            if (script["#exitOn"] is { } fatal && (string?)fatal == method) Environment.Exit(3);
            if (script["#silentOn"] is { } silent && (string?)silent == method) continue;
            while (answer is JsonObject waiting && waiting["#wait"] is { } file)
            {
                while (!File.Exists(Path.Combine(Path.GetDirectoryName(scriptPath)!, (string)file!))) Thread.Sleep(5);
                answer = waiting["then"]?.DeepClone();
            }
            if (answer is JsonObject failed && failed["#error"] is { } error) Send(new() { ["id"] = id.DeepClone(), ["error"] = new JsonObject { ["code"] = -32603, ["message"] = (string)error! } });
            else Send(new() { ["id"] = id.DeepClone(), ["result"] = answer });
        }

        JsonNode? Filled(JsonNode? answer, string uri)
            => answer is null ? null : JsonNode.Parse(answer.ToJsonString().Replace("\"$text\"", JsonValue.Create(texts.GetValueOrDefault(uri, "")).ToJsonString()).Replace("$uri", uri));

        void Send(JsonObject message)
        {
            var content = Encoding.UTF8.GetBytes(message.ToJsonString());
            output.Write(Encoding.ASCII.GetBytes($"Content-Length: {content.Length}\r\n\r\n"));
            output.Write(content);
            output.Flush();
        }
    }

    static JsonNode? Receive(Stream input)
    {
        var header = new StringBuilder();
        while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            if (input.ReadByte() is var next && next < 0) return null;
            header.Append((char)next);
        }
        var content = new byte[int.Parse(header.ToString().Split(':')[1])];
        input.ReadExactly(content);
        return JsonNode.Parse(content);
    }

    /// <summary>Counts on the whole text with its line feeds, unlike the editor, which counts on lines.</summary>
    static string Changed(string text, JsonNode change)
    {
        if (change["range"] is not { } range) return (string)change["text"]!;
        return text[..OffsetOf(range["start"]!)] + (string)change["text"]! + text[OffsetOf(range["end"]!)..];

        int OffsetOf(JsonNode position)
        {
            var start = 0;
            for (var line = (int)position["line"]!; line > 0; line--) start = text.IndexOf('\n', start) + 1;
            return start + (int)position["character"]!;
        }
    }
}
