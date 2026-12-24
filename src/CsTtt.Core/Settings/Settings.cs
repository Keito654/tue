using System.Text.Json;
using System.Text.Json.Serialization;
using CsTtt.Text;

namespace CsTtt.Settings;

/// <summary>Contents of settings.json. Every key is optional and names follow ttt where both have the feature.</summary>
public sealed record AppSettings
{
    public EditorSettings Editor { get; init; } = new();
    public ExplorerSettings Explorer { get; init; } = new();
    public SearchSettings Search { get; init; } = new();
    public GitSettings Git { get; init; } = new();
    public TerminalSettings Terminal { get; init; } = new();
    public LspSettings Lsp { get; init; } = new();
}

public sealed record EditorSettings
{
    public int TabSize { get; init; } = 4;
    public bool InsertSpaces { get; init; } = true;
    public bool AutoIndent { get; init; } = true;
    public bool AutoDedent { get; init; } = true;
    public bool LineNumbers { get; init; } = true;
    public bool WordWrap { get; init; }
    /// <summary>Takes over what other programs write to an open file, unless it has unsaved changes.</summary>
    public bool AutoReload { get; init; } = true;
    public bool SyntaxHighlighting { get; init; } = true;
    /// <summary>Encoding of new files, and of files with only ASCII, where it cannot be detected: "utf-8", "utf-8-bom" or "shift_jis".</summary>
    public TextEncoding Encoding { get; init; } = TextEncoding.Utf8;
    public bool InsertFinalNewline { get; init; } = true;
    public bool TrimTrailingWhitespace { get; init; }
    /// <summary>"split" or "unified".</summary>
    public string DiffMode { get; init; } = "split";
    /// <summary>"changes" hides unchanged regions, "full" shows the whole file.</summary>
    public string DiffContext { get; init; } = "changes";

    [JsonIgnore] public Indentation Indentation => new(!InsertSpaces, Math.Clamp(TabSize, 1, 16));
}

public sealed record ExplorerSettings
{
    public bool ShowHidden { get; init; } = true;
    public bool ShowGitIgnored { get; init; } = true;
    public bool GitStatusColors { get; init; } = true;
    public bool UseTrash { get; init; } = true;
}

public sealed record SearchSettings
{
    /// <summary>Milliseconds to wait after typing before searching.</summary>
    public int Debounce { get; init; } = 350;
}

public sealed record GitSettings
{
    /// <summary>Seconds between status checks while the Changes panel is visible. 0 turns polling off.</summary>
    public int PollInterval { get; init; } = 5;
}

public sealed record TerminalSettings
{
    /// <summary>Program to run. Empty means the system default shell.</summary>
    public string Shell { get; init; } = "";
    public string[] Args { get; init; } = [];
    public int Scrollback { get; init; } = 1000;
    /// <summary>False sends Ctrl+V to the program instead of pasting.</summary>
    public bool CtrlVPastes { get; init; } = true;
}

public sealed record LspSettings
{
    public bool Enabled { get; init; } = true;
    /// <summary>Servers by name. One with the name of a built-in server replaces the parts that it states.</summary>
    public Dictionary<string, ServerSettings> Servers { get; init; } = [];
}

public sealed record ServerSettings
{
    public string[]? Command { get; init; }
    /// <summary>File endings such as ".py", or whole file names, to the language ids of the protocol.</summary>
    public Dictionary<string, string>? Languages { get; init; }
    public JsonElement? InitializationOptions { get; init; }
    /// <summary>What the server gets when it asks for its configuration.</summary>
    public JsonElement? Settings { get; init; }
}

[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, UseStringEnumConverter = true, RespectNullableAnnotations = true)]
sealed partial class SettingsJson : JsonSerializerContext;

public static class SettingsFile
{
    public static string DefaultPath { get; } = Path.Combine(ConfigDirectory(), "cs-ttt", "settings.json");

    static string ConfigDirectory()
    {
        if (OperatingSystem.IsWindows())
            return Environment.GetEnvironmentVariable("APPDATA") is { Length: > 0 } appData
                ? appData
                : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg) return xdg;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
    }

    /// <summary>Reads settings. A missing file gives the defaults, a broken one gives the defaults and an error to show.</summary>
    public static (AppSettings Settings, string? Error) Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return (new(), null);
            return (JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJson.Default.AppSettings) ?? new(), null);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return (new(), $"settings.json を読めません: {e.Message}");
        }
    }

    public static void EnsureExists(string path)
    {
        if (File.Exists(path)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(new AppSettings(), SettingsJson.Default.AppSettings) + Environment.NewLine);
    }
}
