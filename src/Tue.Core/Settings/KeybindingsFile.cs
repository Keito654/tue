using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tue.Settings;

/// <summary>keybindings.json, in the format of ttt: {"file.save": "ctrl+s", "editor.redo": ["ctrl+y", "ctrl+shift+z"], "tab.close": ""}.</summary>
public static partial class KeybindingsFile
{
    [GeneratedRegex(@"^(\s|//[^\n]*|/\*.*?\*/)*,", RegexOptions.Singleline)]
    private static partial Regex Comma { get; }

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
        try { return (File.Exists(path) ? Parse(File.ReadAllText(path)) : [], null); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return ([], $"keybindings.json を読めません: {e.Message}"); }
    }

    static Dictionary<string, string[]> Parse(string json)
    {
        using var document = JsonDocument.Parse(json, Lenient);
        var root = document.RootElement;
        // ttt wrote a list of {"key": ..., "command": ...} before, and still reads it.
        if (root.ValueKind == JsonValueKind.Array)
            return root.EnumerateArray().GroupBy(entry => TextOf(entry, "command"), entry => TextOf(entry, "key")).ToDictionary(group => group.Key, group => WithoutBlanks(group));
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("{ で始まっていません");
        var keys = new Dictionary<string, string[]>();
        foreach (var entry in root.EnumerateObject()) keys[entry.Name] = WithoutBlanks(KeysOf(entry.Value, entry.Name));
        return keys;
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
        if (!File.Exists(path)) Write(path, Template);
    }

    /// <summary>Changes the keys of one command, or takes the command out of the file when there are none to write. Everything else stays as the user wrote it.</summary>
    /// <exception cref="JsonException">The file is broken. It stays as it is.</exception>
    public static void Set(string path, string command, string[]? keys)
    {
        var json = File.Exists(path) ? File.ReadAllText(path) : "{\n}\n";
        if (json.AsSpan().TrimStart() is ['[', ..]) json = Compose(Parse(json));
        var value = keys switch { null => null, [] => "\"\"", [var only] => Quote(only), _ => $"[{string.Join(", ", keys.Select(Quote))}]" };
        var changed = With(json, command, value);
        // A command can be there twice.
        for (var before = json; value is null && changed != before;) changed = With(before = changed, command, null);
        if (changed != json) Write(path, changed);
    }

    static void Write(string path, string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, json);
    }

    static string Compose(Dictionary<string, string[]> keys)
        => keys.OrderBy(entry => entry.Key, StringComparer.Ordinal).Reverse().Aggregate("{\n}\n", (json, entry) => With(json, entry.Key, entry.Value is [var only] ? Quote(only) : $"[{string.Join(", ", entry.Value.Select(Quote))}]"));

    static string Quote(string text) => $"\"{JsonEncodedText.Encode(text, JavaScriptEncoder.UnsafeRelaxedJsonEscaping)}\"";

    static string With(string json, string command, string? value)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new JsonException("{ で始まっていません");
        var inside = (int)reader.BytesConsumed;
        var (isEmpty, found) = (true, ((int From, int Value, int To)?)null);
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            isEmpty = false;
            var (from, isIt) = ((int)reader.TokenStartIndex, reader.ValueTextEquals(command));
            reader.Read();
            var at = (int)reader.TokenStartIndex;
            reader.Skip();
            // The last one counts when a command is there twice.
            if (isIt) found = (from, at, (int)reader.BytesConsumed);
        }
        string Text(Range range) => Encoding.UTF8.GetString(bytes[range]);
        if (found is not var (name, old, end))
            return value is null ? json : $"{Text(..inside)}\n  {Quote(command)}: {value}{(isEmpty ? "" : ",")}{(isEmpty && !Text(inside..).StartsWith('\n') && !Text(inside..).StartsWith('\r') ? "\n" : "")}{Text(inside..)}";
        if (value is not null) return Text(..old) + value + Text(end..);
        var (before, after) = (Text(..name), Text(end..));
        if (Comma.Match(after) is { Success: true } comma) after = after.Remove(comma.Length - 1, 1);
        // Take the whole line, when there is nothing else on it.
        if (after.TrimStart(' ', '\t') is ['\n' or '\r', ..] rest && before.TrimEnd(' ', '\t') is [.., '\n'] lines) (before, after) = (lines, rest.StartsWith("\r\n", StringComparison.Ordinal) ? rest[2..] : rest[1..]);
        return before + after;
    }
}
