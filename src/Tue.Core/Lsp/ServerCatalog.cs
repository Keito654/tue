using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Tue.Settings;

namespace Tue.Lsp;

/// <param name="OldestMajor">The first major version of the program that is a language server, or null when every version is one.</param>
public sealed record ServerDefinition(string Name, IReadOnlyList<string> Command, IReadOnlyDictionary<string, string> Languages, string? InitializationOptions = null, string? Settings = null, IReadOnlyDictionary<string, string>? Env = null, int? OldestMajor = null)
{
    public string? LanguageOf(string path) => Languages.GetValueOrDefault(Path.GetExtension(path)) ?? Languages.GetValueOrDefault(Path.GetFileName(path));

    public bool RunsLike(ServerDefinition other) => Command.SequenceEqual(other.Command) && (InitializationOptions, Settings) == (other.InitializationOptions, other.Settings) && EnvEquals(Env, other.Env);

    static bool EnvEquals(IReadOnlyDictionary<string, string>? first, IReadOnlyDictionary<string, string>? second)
    {
        var (firstCount, secondCount) = (first?.Count ?? 0, second?.Count ?? 0);
        if (firstCount != secondCount) return false;
        if (firstCount == 0 || ReferenceEquals(first, second)) return true;
        foreach (var (name, value) in first!)
            if (!second!.TryGetValue(name, out var other) || value != other) return false;
        return true;
    }
}

public static partial class ServerCatalog
{
    static readonly TimeSpan LongestVersion = TimeSpan.FromSeconds(10);
    const string TypeScript = ".ts=typescript .tsx=typescriptreact .js=javascript .jsx=javascriptreact .mjs=javascript .mts=typescript .cjs=javascript .cts=typescript";
    const string WithFormatter = """{"provideFormatter":true}""";

    /// <summary>For one file type, the first that is installed is used.</summary>
    static readonly ServerDefinition[] BuiltIn =
    [
        Server("roslyn", "roslyn-language-server --stdio --autoLoadProjects", ".cs=csharp"),
        Server("csharp-ls", "csharp-ls", ".cs=csharp"),
        Server("pyright", "pyright-langserver --stdio", ".py=python .pyi=python"),
        Server("ruff", "ruff server", ".py=python .pyi=python"),
        // The other one needs the tsserver of TypeScript 6 or older, which does not have --lsp.
        Server("tsc", "tsc --lsp --stdio", TypeScript) with { OldestMajor = 7 },
        Server("typescript-language-server", "typescript-language-server --stdio", TypeScript),
        Server("bash-language-server", "bash-language-server start", ".sh=sh .bash=bash"),
        Server("clangd", "clangd", ".c=c .h=c .cpp=cpp .hpp=cpp .cc=cpp .cxx=cpp"),
        Server("gopls", "gopls", ".go=go"),
        Server("rust-analyzer", "rust-analyzer", ".rs=rust"),
        Server("vscode-css-language-server", "vscode-css-language-server --stdio", ".css=css .scss=scss .less=less", WithFormatter),
        Server("vscode-html-language-server", "vscode-html-language-server --stdio", ".html=html .htm=html", WithFormatter),
        Server("vscode-json-language-server", "vscode-json-language-server --stdio", ".json=json .jsonc=jsonc", WithFormatter),
        Server("yaml-language-server", "yaml-language-server --stdio", ".yaml=yaml .yml=yaml"),
        Server("marksman", "marksman server", ".md=markdown .markdown=markdown"),
        Server("docker-langserver", "docker-langserver --stdio", "Dockerfile=dockerfile .dockerfile=dockerfile"),
        Server("dart", "dart language-server --protocol=lsp", ".dart=dart"),
        Server("elixir-ls", "elixir-ls", ".ex=elixir .exs=elixir"),
        Server("haskell-language-server", "haskell-language-server-wrapper --lsp", ".hs=haskell .lhs=lhaskell"),
        Server("lathe", "lathe-launcher.sh", ".java=java"),
        Server("jdtls", "jdtls", ".java=java"),
        Server("kotlin-language-server", "kotlin-language-server", ".kt=kotlin .kts=kotlin"),
        Server("lua-language-server", "lua-language-server", ".lua=lua"),
        Server("phpactor", "phpactor language-server", ".php=php"),
        Server("ruby-lsp", "ruby-lsp", ".rb=ruby"),
        Server("svelteserver", "svelteserver --stdio", ".svelte=svelte"),
        Server("terraform-ls", "terraform-ls serve", ".tf=terraform .tfvars=terraform"),
        Server("vue-language-server", "vue-language-server --stdio", ".vue=vue"),
        Server("zls", "zls", ".zig=zig"),
    ];

    public static string? LanguageOf(string path) => BuiltIn.Select(server => server.LanguageOf(path)).FirstOrDefault(language => language is not null);

    static ServerDefinition Server(string name, string command, string languages, string? options = null)
        => new(name, command.Split(' '), Endings(languages.Split(' ').Select(pair => pair.Split('=')).Select(pair => KeyValuePair.Create(pair[0], pair[1]))), options);

    static Dictionary<string, string> Endings(IEnumerable<KeyValuePair<string, string>> languages)
    {
        var endings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (ending, language) in languages) endings[ending] = language;
        return endings;
    }

    /// <summary>The servers of the settings and then the built-in ones, so that an entry in the settings also decides which of several is used.</summary>
    /// <returns>An error leaves out the entry that it is about.</returns>
    public static (IReadOnlyList<ServerDefinition> Servers, string? Error) Merge(LspSettings settings)
    {
        var (servers, error) = (new List<ServerDefinition>(), (string?)null);
        foreach (var (name, entry) in settings.Servers)
        {
            var known = Array.Find(BuiltIn, server => server.Name == name);
            if (Problem(entry, known) is { } problem) error ??= $"settings.json の lsp.servers.{name}: {problem}";
            else servers.Add(new(name, entry.Command ?? known!.Command, entry.Languages is { } languages ? Endings(languages) : known!.Languages,
                entry.InitializationOptions is { } options ? options.GetRawText() : known?.InitializationOptions, entry.Settings?.GetRawText(),
                entry.Env is { } env ? new Dictionary<string, string>(env) : known?.Env, entry.Command is null ? known!.OldestMajor : null));
        }
        return ([.. servers, .. BuiltIn.Where(server => !settings.Servers.ContainsKey(server.Name))], error);
    }

    /// <summary>The first server that is installed in a version that works.</summary>
    /// <param name="root">The folder that the server would run in. Version managers choose the version by it.</param>
    public static async Task<(ServerDefinition Definition, string Program)?> FindAsync(IEnumerable<ServerDefinition> servers, string root)
    {
        foreach (var server in servers)
            if (Programs.Find(server.Command[0]) is { } program && await IsNewEnoughAsync(server, program, root).ConfigureAwait(false)) return (server, program);
        return null;
    }

    static async Task<bool> IsNewEnoughAsync(ServerDefinition server, string program, string root)
    {
        if (server.OldestMajor is not { } oldest) return true;
        try
        {
            using var process = LspProcess.Start(server with { Command = [server.Command[0], "--version"] }, program, root);
            process.Output.Close();
            var answer = await new StreamReader(process.Input).ReadLineAsync().WaitAsync(LongestVersion).ConfigureAwait(false);
            return int.TryParse(MajorVersion().Match(answer ?? "").Value, CultureInfo.InvariantCulture, out var major) && major >= oldest;
        }
        // A slow computer says nothing about the version. If the server does not start either, the user learns why.
        catch (TimeoutException) { return true; }
        catch (Exception e) when (e is IOException or Win32Exception) { return false; }
    }

    [GeneratedRegex(@"\d+(?=\.\d)")]
    private static partial Regex MajorVersion();

    static string? Problem(ServerSettings? entry, ServerDefinition? known)
    {
        if (entry is null) return "内容がありません";
        if (entry.Command is { } command ? command is [] or ["", ..] || command.Contains(null) : known is null) return "command にプログラムの名前を書いてください";
        if (entry.Command is [var program, ..] && Path.GetFileName(program) != program && !Path.IsPathFullyQualified(program)) return "command は、名前だけか絶対パスで書いてください";
        if (entry.Languages is { } languages ? languages.Count == 0 || languages.ContainsValue(null!) : known is null) return "languages に { \".py\": \"python\" } のような組を書いてください";
        if (entry.Env is { } env && (env.ContainsKey("") || env.ContainsValue(null!))) return "env は { \"NAME\": \"VALUE\" } で書いてください";
        return entry.Settings is { ValueKind: not JsonValueKind.Object } ? "settings は { } で書いてください" : null;
    }

    /// <summary>The part of the settings that a server asks for, such as "python.analysis".</summary>
    public static JsonNode? Section(string? settings, string? section)
    {
        var at = settings is null ? null : JsonNode.Parse(settings);
        foreach (var name in (section ?? "").Split('.', StringSplitOptions.RemoveEmptyEntries)) at = (at as JsonObject)?[name];
        return at?.DeepClone();
    }
}
