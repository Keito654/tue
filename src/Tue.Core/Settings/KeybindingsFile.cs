using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tue.Settings;

/// <summary>keybindings.json, in the format of ttt: {"file.save": "ctrl+s", "editor.redo": ["ctrl+y", "ctrl+shift+z"], "tab.close": ""}.</summary>
public static class KeybindingsFile
{
    const string Template = """
        {
          // "コマンドの ID": "キー" の形で書きます。ID はコマンドパレットで名前の横に出ます。
          // 書いたコマンドでは、既定のキーがすべて置き換わります。
          //
          // "file.save": "ctrl+s",
          // "tab.close": ["ctrl+w", "ctrl+k q"],
          // "command.palette": ""
        }

        """;

    static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>The file goes with the settings in use, so "--config" moves both.</summary>
    public static string PathBeside(string settingsPath) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "keybindings.json");

    /// <summary>Reads the keys of every command that the file names. No keys means that the user took them away.</summary>
    public static (Dictionary<string, string[]> Keys, string? Error) Load(string path)
    {
        try { return (Parse(Read(path)).Keys, null); }
        catch (Exception e) when (SettingsFile.IsExpected(e)) { return ([], $"keybindings.json を読めません: {e.Message}"); }
    }

    /// <summary>A missing file and one with nothing in it are both one without keys.</summary>
    static string Read(string path) => File.Exists(path) && File.ReadAllText(path) is var text && !string.IsNullOrWhiteSpace(text) ? text : "{\n}\n";

    static (Dictionary<string, string[]> Keys, bool IsList) Parse(string json)
    {
        using var document = JsonDocument.Parse(json, Lenient);
        var root = document.RootElement;
        // ttt wrote a list of {"key": ..., "command": ...} before, and still reads it.
        if (root.ValueKind == JsonValueKind.Array)
            return (root.EnumerateArray().GroupBy(entry => TextOf(entry, "command"), entry => TextOf(entry, "key")).ToDictionary(group => group.Key, group => WithoutBlanks(group)), true);
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("{ で始まっていません");
        var keys = new Dictionary<string, string[]>();
        foreach (var entry in root.EnumerateObject()) keys[entry.Name] = WithoutBlanks(KeysOf(entry.Value, entry.Name));
        return (keys, false);
    }

    static string[] WithoutBlanks(IEnumerable<string> keys) => [.. keys.Where(key => key.Trim().Length > 0)];

    static string[] KeysOf(JsonElement value, string command) => value.ValueKind switch
    {
        JsonValueKind.String => [value.GetString()!],
        JsonValueKind.Array when value.EnumerateArray().All(key => key.ValueKind == JsonValueKind.String) => [.. value.EnumerateArray().Select(key => key.GetString()!)],
        _ => throw new JsonException($"{command} のキーは文字列か、文字列の配列で書いてください"),
    };

    static string TextOf(JsonElement entry, string name)
        => entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new JsonException($"{name} がありません");

    public static void EnsureExists(string path)
    {
        if (!File.Exists(path)) SettingsFile.Replace(path, Encoding.UTF8.GetBytes(Template));
    }

    /// <summary>Changes the keys of one command, or takes the command out when there is nothing to write. The rest of the file stays as it is. When it cannot, the file stays unchanged and the result is an error to show.</summary>
    public static string? Write(string path, string command, string[]? keys)
    {
        try
        {
            var text = Read(path);
            var (own, isList) = Parse(text);
            var json = isList ? own.Aggregate("{\n}\n"u8.ToArray(), (json, entry) => JsonEdit.Set(json, [entry.Key], NodeOf(entry.Value), null)) : Encoding.UTF8.GetBytes(text);
            var edited = keys is null ? JsonEdit.Remove(json, command) : JsonEdit.Set(json, [command], NodeOf(keys), null);
            var written = Parse(Encoding.UTF8.GetString(edited)).Keys.GetValueOrDefault(command);
            if (keys is null ? written is not null : written?.SequenceEqual(keys) != true) throw new JsonException($"{command} を書き換えられません");
            if (edited != json) SettingsFile.Replace(path, edited);
            return null;
        }
        catch (Exception e) when (SettingsFile.IsExpected(e)) { return $"keybindings.json に書けません: {e.Message}"; }
    }

    static JsonNode NodeOf(string[] keys) => keys switch { [] => "", [var only] => only, _ => new JsonArray([.. keys.Select(key => (JsonNode)key)]) };
}
