using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Tue.Text;

namespace Tue.Settings;

/// <summary>Contents of settings.json. Every key is optional and names follow ttt where both have the feature.</summary>
public sealed record AppSettings
{
    /// <summary>File name without .json, in the "themes" folder next to settings.json or among the built-in themes.</summary>
    public string Theme { get; init => field = value == "" ? ThemeFile.DefaultName : value; } = ThemeFile.DefaultName;
    public AppearanceSettings Appearance { get; init; } = new();
    public EditorSettings Editor { get; init; } = new();
    public ExplorerSettings Explorer { get; init; } = new();
    public SidebarSettings Sidebar { get; init; } = new();
    public PanelSettings Panel { get; init; } = new();
    public QuickOpenSettings QuickOpen { get; init; } = new();
    public SearchSettings Search { get; init; } = new();
    public GitSettings Git { get; init; } = new();
    public TerminalSettings Terminal { get; init; } = new();
    public MarkdownSettings Markdown { get; init; } = new();
    public LspSettings Lsp { get; init; } = new();
    public AutocompleteSettings Autocomplete { get; init; } = new();
}

public sealed record AppearanceSettings
{
    public IconSet Icons { get; init; }
    /// <summary>Glyphs by icon name. They win over both icon sets.</summary>
    public Dictionary<string, string> Overrides { get; init => field = value.ContainsValue(null!) ? throw new JsonException() : value; } = [];
    public ScrollbarGlyphs ScrollbarGlyphs { get; init; }
    /// <summary>Takes effect at the next start, because the terminal is opened with it.</summary>
    public ColorDepth ColorDepth { get; init; }
    public bool PointerShapes { get; init; } = true;
    public bool HighlightActiveGroupBorder { get; init; } = true;
    public bool HighlightDividers { get; init; } = true;
    public bool Animations { get; init; }
    /// <summary>Milliseconds.</summary>
    public int AnimationDuration { get; init => field = Math.Clamp(value, 1, 2000); } = 150;
}

public sealed record EditorSettings
{
    public int TabSize { get; init; } = 4;
    public bool InsertSpaces { get; init; } = true;
    public bool AutoIndent { get; init; } = true;
    public bool AutoDedent { get; init; } = true;
    public bool LineNumbers { get; init; } = true;
    public bool WordWrap { get; init; }
    /// <summary>Column to wrap at. 0 wraps at the edge of the pane.</summary>
    public int WordWrapColumn { get; init => field = Math.Max(value, 0); }
    public WordWrapBreak WordWrapBreak { get; init; }
    /// <summary>By language id, such as "markdown". An entry for Markdown, even an empty one, replaces the default one.</summary>
    public Dictionary<string, LanguageOverride> LanguageOverrides { get; init => field = value.ContainsKey(Markdown) ? value : new(value) { [Markdown] = Prose }; } = Defaults;
    public bool IndentGuides { get; init; }
    public bool HighlightFirstIndentGuide { get; init; } = true;
    /// <summary>Rows that the scroll commands move. 0 is half the height.</summary>
    public int ScrollLines { get; init => field = Math.Max(value, 0); }
    public int MouseScrollLines { get; init => field = Math.Clamp(value, 1, 20); } = 3;
    public bool ShowTrailingNewline { get; init; } = true;
    public CursorStyle CursorStyle { get; init; }
    public bool GitGutter { get; init; } = true;
    public bool ScrollbarGitMarks { get; init; } = true;
    public bool InlineBlame { get; init; }
    public bool MenuBar { get; init; } = true;
    public bool TransparentBackground { get; init; }
    public TabBarStyle TabBarStyle { get; init; }
    public GutterStyle GutterStyle { get; init; } = GutterStyle.Compact;
    public BorderLines BorderStyle { get; init; } = BorderLines.Rounded;
    public SelectionStyle SelectionStyle { get; init; }
    public bool FullLineSelection { get; init; }
    public bool BracketPairColorization { get; init; }
    public bool PreviewTabs { get; init; } = true;
    public bool FocusOnOpen { get; init; }
    public bool ReuseWindow { get; init; }
    public AutoClosingSettings AutoClosing { get; init; } = new();
    public AutoSurroundSettings AutoSurround { get; init; } = new();
    /// <summary>Takes over what other programs write to an open file, unless it has unsaved changes.</summary>
    public bool AutoReload { get; init; } = true;
    public bool SyntaxHighlight { get; init; } = true;
    /// <summary>Encoding of new files, and of files with only ASCII, where it cannot be detected: "utf-8", "utf-8-bom" or "shift_jis".</summary>
    public TextEncoding Encoding { get; init; } = TextEncoding.Utf8;
    public bool InsertFinalNewline { get; init; } = true;
    public bool TrimTrailingWhitespace { get; init; }
    public DiffMode DiffMode { get; init; }
    public DiffContext DiffContext { get; init; }
    public bool DiffWordWrap { get; init; }
    public bool DiffHighContrast { get; init; }
    public bool DiffEmphasizeCollapsedRows { get; init; }
    public bool DiffSigns { get; init; }
    public bool DiffSignsColor { get; init; } = true;
    public bool DiffGutterHighlight { get; init; } = true;
    public bool DiffColorGutterNumbers { get; init; }
    public bool DiffScrollbarGitMarks { get; init; }

    const string Markdown = "markdown";
    static readonly LanguageOverride Prose = new() { WordWrap = true };
    static readonly Dictionary<string, LanguageOverride> Defaults = new() { [Markdown] = Prose };

    LanguageOverride Of(string? language) => language is null ? new() : LanguageOverrides.GetValueOrDefault(language) ?? new();

    public (bool IsOn, int Column, WordWrapBreak Break) WordWrapIn(string? language)
    {
        var own = Of(language);
        return (own.WordWrap ?? WordWrap, own.WordWrapColumn ?? WordWrapColumn, own.WordWrapBreak ?? WordWrapBreak);
    }

    public AutoSurroundSettings AutoSurroundIn(string? language)
        => Of(language).AutoSurround is { } own ? new() { Enabled = own.Enabled ?? AutoSurround.Enabled, ExtraPairs = [.. AutoSurround.ExtraPairs, .. own.ExtraPairs] } : AutoSurround;

    /// <summary>The language itself when it has a setting of its own, and null when the one for every file counts.</summary>
    public string? OwnerOfWordWrap(string? language) => Of(language).WordWrap is null ? null : language;

    /// <summary>Changes the setting that counts for the language, which can be the one for all.</summary>
    public EditorSettings WithWordWrap(string? language, bool isOn)
        => Of(language) is { WordWrap: not null } own ? this with { LanguageOverrides = new(LanguageOverrides) { [language!] = own with { WordWrap = isOn } } } : this with { WordWrap = isOn };

    [JsonIgnore] public Indentation Indentation => new(!InsertSpaces, Math.Clamp(TabSize, 1, 16));
}

public sealed record LanguageOverride
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? WordWrap { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? WordWrapColumn { get; init => field = value is { } column ? Math.Max(column, 0) : null; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WordWrapBreak? WordWrapBreak { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public AutoSurroundOverride? AutoSurround { get; init; }
}

public sealed record AutoSurroundOverride
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Enabled { get; init; }
    /// <summary>They come after those for every file, so they win.</summary>
    public string[][] ExtraPairs { get; init => field = new AutoSurroundSettings { ExtraPairs = value }.ExtraPairs; } = [];
}

public sealed record AutoClosingSettings
{
    public bool Brackets { get; init; }
    public bool Quotes { get; init; }
    /// <summary>Typing a closer that was inserted automatically moves past it.</summary>
    public bool SkipClosing { get; init; } = true;
    /// <summary>Backspace between an empty pair that was inserted automatically deletes both.</summary>
    public bool DeletePairs { get; init; } = true;
    public bool InStrings { get; init; }
    public bool PlainText { get; init; }
}

public sealed record AutoSurroundSettings
{
    public bool Enabled { get; init; } = true;
    /// <summary>Pairs of an opening and a closing character, besides the usual brackets and quotes. The last one with the same opening character counts.</summary>
    public string[][] ExtraPairs
    {
        get;
        init => field = Array.TrueForAll(value, pair => pair is [var opener, var closer] && IsOneCharacter(opener) && IsOneCharacter(closer)) ? value
            : throw new JsonException();
    } = [];

    static bool IsOneCharacter(string? text) => !string.IsNullOrWhiteSpace(text) && StringInfo.GetNextTextElementLength(text) == text.Length;
}

public sealed record ExplorerSettings
{
    public bool ShowHidden { get; init; } = true;
    public bool ShowGitIgnored { get; init; } = true;
    public bool GitStatusColors { get; init; } = true;
    public bool DimStagedGitColors { get; init; }
    public bool AutoReveal { get; init; }
    public bool CompactFolders { get; init; } = true;
    public bool FolderIcons { get; init; }
    public bool UseTrash { get; init; } = true;
}

public sealed record SidebarSettings
{
    public int Width { get; init => field = Math.Max(value, 1); } = 30;
    public SidebarTabStyle TabStyle { get; init; }
    /// <summary>Panel ids from the left. Panels that it does not name follow in the built-in order.</summary>
    public string[] PanelOrder { get; init; } = [];
}

public sealed record PanelSettings
{
    public PanelPosition Position { get; init; }
}

public sealed record QuickOpenSettings
{
    public bool ShowHidden { get; init; }
    public bool ShowGitIgnored { get; init; }
}

public sealed record SearchSettings
{
    /// <summary>Milliseconds to wait after typing before searching.</summary>
    public int Debounce { get; init; } = 350;
}

public sealed record GitSettings
{
    public GitFileView FileView { get; init; }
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
    /// <summary>Blank columns on each side of the text.</summary>
    [JsonPropertyName("padding_x")] public int PaddingX { get; init => field = Math.Max(value, 0); } = 1;
    public SelectionStyle SelectionStyle { get; init; }
}

public sealed record MarkdownSettings
{
    public bool Editing { get; init; }
    public int WrapWidth { get; init => field = Math.Max(value, 1); } = 80;
    /// <summary>Program and arguments that show a document outside the terminal. "${file}" stands for its path. Without a path, the arguments that have it are left out.</summary>
    public string[] PreviewCommand { get; init => field = value is [] or ["", ..] || value.Contains(null) ? throw new JsonException() : value; } = ["tmv", "-", "--stdin-filepath=${file}"];
}

public sealed record LspSettings
{
    public bool Enabled { get; init; } = true;
    public bool Shared { get; init; } = true;
    public int IdleTimeout { get; init => field = Math.Max(value, 0); } = 60;
    public int MaxThreads { get; init => field = Math.Max(value, 0); }
    /// <summary>Servers by name. One with the name of a built-in server replaces the parts that it states.</summary>
    public Dictionary<string, ServerSettings> Servers { get; init; } = [];
}

public sealed record AutocompleteSettings
{
    public bool SignatureHelp { get; init; } = true;
}

public sealed record ServerSettings
{
    public string[]? Command { get; init; }
    /// <summary>File endings such as ".py", or whole file names, to the language ids of the protocol.</summary>
    public Dictionary<string, string>? Languages { get; init; }
    public Dictionary<string, string>? Env { get; init; }
    public JsonElement? InitializationOptions { get; init; }
    /// <summary>What the server gets when it asks for its configuration.</summary>
    public JsonElement? Settings { get; init; }
}

sealed class Choice<T>() : JsonStringEnumConverter<T>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false) where T : struct, Enum;

[JsonConverter(typeof(Choice<IconSet>))] public enum IconSet { None, NerdFont }
[JsonConverter(typeof(Choice<ScrollbarGlyphs>))] public enum ScrollbarGlyphs { Blocks, Legacy }
[JsonConverter(typeof(Choice<ColorDepth>))] public enum ColorDepth { Auto, Truecolor, [JsonStringEnumMemberName("256")] Palette }
[JsonConverter(typeof(Choice<WordWrapBreak>))] public enum WordWrapBreak { Word, Character }
[JsonConverter(typeof(Choice<CursorStyle>))] public enum CursorStyle { [JsonStringEnumMemberName("")] Default, Block, Underline, Bar }
[JsonConverter(typeof(Choice<TabBarStyle>))] public enum TabBarStyle { Extended, Hidden, AutoHide }
[JsonConverter(typeof(Choice<GutterStyle>))] public enum GutterStyle { Minimal, Compact, Extended }
[JsonConverter(typeof(Choice<BorderLines>))] public enum BorderLines { Default, Theme, Rounded, Sharp, Double, Bold, Ascii, None }
[JsonConverter(typeof(Choice<SelectionStyle>))] public enum SelectionStyle { Background, Invert }
[JsonConverter(typeof(Choice<DiffMode>))] public enum DiffMode { Split, Unified }
[JsonConverter(typeof(Choice<DiffContext>))] public enum DiffContext { Changes, Full }
[JsonConverter(typeof(Choice<SidebarTabStyle>))] public enum SidebarTabStyle { Label, LabelIcon, Icon }
[JsonConverter(typeof(Choice<PanelPosition>))] public enum PanelPosition { Bottom, Right }
[JsonConverter(typeof(Choice<GitFileView>))] public enum GitFileView { List, Tree }

[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(Recent))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, UseStringEnumConverter = true, RespectNullableAnnotations = true)]
sealed partial class SettingsJson : JsonSerializerContext;

public static class SettingsFile
{
    public static string DefaultPath { get; } = Path.Combine(ConfigDirectory(), "tue", "settings.json");

    static string ConfigDirectory()
    {
        if (OperatingSystem.IsWindows())
            return Environment.GetEnvironmentVariable("APPDATA") is { Length: > 0 } appData
                ? appData
                : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg) return xdg;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
    }

    /// <summary>Reads settings. Without a file they are the defaults, and there are none when the file is broken. A value that a setting does not take counts as missing. The error is there to be shown.</summary>
    public static (AppSettings? Settings, string? Error) Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return (new(), null);
            var (settings, refused) = Read(WithoutBlank(Encoding.UTF8.GetBytes(File.ReadAllText(path))));
            return (settings, refused.Count == 0 ? null : $"settings.json に使えない値があります: {string.Join("、", refused)}");
        }
        catch (Exception e) when (IsExpected(e)) { return (null, $"settings.json を読めません: {e.Message}"); }
    }

    static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    static byte[] Empty => [.. "{}"u8, .. Encoding.UTF8.GetBytes(Environment.NewLine)];

    static byte[] WithoutBlank(byte[] json) => json.AsSpan().IndexOfAnyExcept(" \t\r\n"u8) < 0 ? Empty : json;

    /// <summary>Half of a character in a text makes the JSON reader throw an InvalidOperationException.</summary>
    internal static bool IsExpected(Exception e) => e is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException;

    static (AppSettings Settings, IReadOnlyList<string> Refused) Read(byte[] json)
    {
        try { return (JsonSerializer.Deserialize(json, SettingsJson.Default.AppSettings) ?? new(), []); }
        catch (JsonException) { }

        using var file = JsonDocument.Parse(json, Lenient);
        if (file.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("{ で始まっていません");
        var (settings, usable, refused) = (new AppSettings(), new JsonObject(), new List<string>());
        Take(file.RootElement, usable, ToJson(settings), "");
        return (settings, refused);

        void Take(JsonElement section, JsonObject to, JsonObject known, string prefix)
        {
            foreach (var item in section.EnumerateObject())
            {
                if (item.Value.ValueKind == JsonValueKind.Object && known[item.Name] is JsonObject inner)
                {
                    var part = new JsonObject();
                    to[item.Name] = part;
                    Take(item.Value, part, inner, $"{prefix}{item.Name}.");
                    continue;
                }
                to[item.Name] = JsonSerializer.SerializeToNode(item.Value, SettingsJson.Default.JsonElement);
                try { settings = usable.Deserialize(SettingsJson.Default.AppSettings)!; }
                catch (JsonException)
                {
                    refused.Add($"{prefix}{item.Name} {JsonEdit.Raw(to[item.Name])}");
                    to.Remove(item.Name);
                }
            }
        }
    }

    public static JsonObject ToJson(AppSettings settings) => (JsonObject)JsonSerializer.SerializeToNode(settings, SettingsJson.Default.AppSettings)!;

    /// <summary>The value at a key such as "editor.wordWrap".</summary>
    public static JsonNode? At(this JsonObject settings, string key) => key.Split('.').Aggregate((JsonNode?)settings, (node, name) => (node as JsonObject)?[name]);

    /// <summary>Writes these values and keeps the rest of the file as it is, also its comments. When it cannot, the file stays unchanged and the result is an error to show.</summary>
    /// <param name="changes">Keys name the section too, such as "editor.wordWrap".</param>
    public static string? Write(string path, params ReadOnlySpan<(string Key, JsonNode? Value)> changes)
    {
        try
        {
            var file = File.Exists(path) ? File.ReadAllBytes(path) : Empty;
            var mark = file.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
            var json = WithoutBlank(file[mark..]);
            var defaults = ToJson(new());
            var edited = json;
            foreach (var (key, value) in changes) edited = Set(edited, key.Split('.'), value, defaults);
            var written = ToJson(Read(edited).Settings);
            foreach (var (key, value) in changes)
                if (!JsonNode.DeepEquals(written.At(key), value)) throw new JsonException($"{key} に {JsonEdit.Raw(value)} は使えません");
            if (edited != json) Replace(path, [.. file[..mark], .. edited]);
            return null;
        }
        catch (Exception e) when (IsExpected(e)) { return $"settings.json に書けません: {e.Message}"; }
    }

    static byte[] Set(byte[] json, string[] path, JsonNode? value, JsonObject defaults)
    {
        static JsonNode? At(JsonNode? settings, ReadOnlySpan<string> path)
        {
            foreach (var name in path) settings = (settings as JsonObject)?[name];
            return settings;
        }
        if (path is not ["editor", "languageOverrides", _, ..]) return JsonEdit.Set(json, path, value, At(defaults, path));
        if (!Has(json, path.AsSpan(..3)) && At(defaults, path.AsSpan(..3)) is JsonObject entry)
            foreach (var (name, initial) in entry) json = JsonEdit.Set(json, [.. path[..3], name], initial, null);
        return JsonEdit.Set(json, path, value, null);
    }

    /// <remarks>A <see cref="JsonNode"/> of the file would throw where a name is there twice. This takes the last one, as everything else does.</remarks>
    static bool Has(byte[] json, ReadOnlySpan<string> path)
    {
        using var file = JsonDocument.Parse(json, Lenient);
        var at = file.RootElement;
        foreach (var name in path)
            if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(name, out at)) return false;
        return at.ValueKind != JsonValueKind.Null;
    }

    // A crash or a full disk in the middle of writing must not cost the user the old settings.
    internal static void Replace(string path, byte[] content)
    {
        if (File.Exists(path)) path = File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Another tue may be writing the same file.
        var next = $"{path}.{Path.GetRandomFileName()}";
        try
        {
            if (File.Exists(path))
            {
                // Windows rejects exclusive opens and moves while another program reads the file, as virus scanners do with every new one.
                for (var tries = 50; ; tries--)
                    try { using var _ = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite); break; }
                    catch (IOException) when (OperatingSystem.IsWindows() && tries > 1) { Thread.Sleep(10); }
                // The copy brings the permissions along.
                for (var tries = 50; ; tries--)
                    try { File.Copy(path, next, overwrite: true); break; }
                    catch (IOException) when (OperatingSystem.IsWindows() && tries > 1) { Thread.Sleep(10); }
            }
            File.WriteAllBytes(next, content);
            for (var tries = 50; ; tries--)
                try { File.Move(next, path, overwrite: true); return; }
                catch (Exception e) when (OperatingSystem.IsWindows() && tries > 1 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(10); }
        }
        finally { File.Delete(next); }
    }

    public static void EnsureExists(string path)
    {
        if (!File.Exists(path)) Replace(path, Empty);
    }
}
