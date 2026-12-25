using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tue.Settings;

/// <summary>Changes one value in JSON that a person wrote, and leaves every other byte as it is.</summary>
static class JsonEdit
{
    static readonly JsonReaderOptions Reading = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <param name="initial">What a missing value stands for. Nothing is added to say the same.</param>
    /// <exception cref="JsonException">The text is not an object, or broken.</exception>
    public static byte[] Set(byte[] json, ReadOnlySpan<string> path, JsonNode? value, JsonNode? initial)
    {
        var reader = new Utf8JsonReader(json, Reading);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new JsonException("{ で始まっていません");
        var open = (int)reader.TokenStartIndex;
        while (true)
        {
            var (found, isObject, last, close) = Find(json, open, path[0]);
            if (found is not { } old) return JsonNode.DeepEquals(value, initial) ? json : Add(json, open, last, close, path, value);
            path = path[1..];
            if (path.IsEmpty) return Splice(json, old, Raw(value));
            if (!isObject) return Splice(json, old, Nested(path, value, Layout.Inline));
            open = old.Start.Value;
        }
    }

    /// <summary>Takes a member out of the outermost object, with the line that it had to itself.</summary>
    public static byte[] Remove(byte[] json, string name)
    {
        var reader = new Utf8JsonReader(json, Reading);
        reader.Read();
        (int Start, int End)? member = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName && member is null)
        {
            var (start, isMatch) = ((int)reader.TokenStartIndex, reader.ValueTextEquals(name));
            reader.Read();
            reader.Skip();
            if (isMatch) member = (start, (int)reader.BytesConsumed);
        }
        if (member is not var (from, to)) return json;
        if (AfterLast(json, to, (int)reader.TokenStartIndex).Comma is >= 0 and var comma) json = Splice(json, comma..(comma + 1), "");
        var before = json.AsSpan(0, from).TrimEnd(" \t"u8);
        var lineEnd = json.AsSpan(to).IndexOf((byte)'\n');
        if (before.EndsWith("\n"u8) && lineEnd >= 0 && json.AsSpan(to, lineEnd).Trim(" \t\r"u8).IsEmpty) (from, to) = (before.Length, to + lineEnd + 1);
        // It can be there twice.
        return Remove(Splice(json, from..to, ""), name);
    }

    static (Range? Value, bool IsObject, int? LastEnd, int Close) Find(ReadOnlySpan<byte> json, int open, string name)
    {
        var reader = new Utf8JsonReader(json[open..], Reading);
        reader.Read();
        (Range? Value, bool IsObject, int? LastEnd) found = default;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var isMatch = reader.ValueTextEquals(name);
            reader.Read();
            var (start, isObject) = (open + (int)reader.TokenStartIndex, reader.TokenType == JsonTokenType.StartObject);
            reader.Skip();
            found.LastEnd = open + (int)reader.BytesConsumed;
            // The last of several equal keys is the one that counts.
            if (isMatch) (found.Value, found.IsObject) = (start..found.LastEnd.Value, isObject);
        }
        return (found.Value, found.IsObject, found.LastEnd, open + (int)reader.TokenStartIndex);
    }

    readonly record struct Layout(string NewLine, string Unit, string Outer)
    {
        public static Layout Inline => new("", "", "");
        public bool IsInline => NewLine == "";
        public string Before => IsInline ? " " : NewLine + Outer + Unit;
        public string After => IsInline ? " " : NewLine + Outer;
        public Layout Deeper => this with { Outer = Outer + Unit };
    }

    static byte[] Add(byte[] json, int open, int? last, int close, ReadOnlySpan<string> path, JsonNode? value)
    {
        var (comma, lineEnd) = AfterLast(json, last ?? open + 1, close);
        var layout = new Layout(json.AsSpan().IndexOf("\r\n"u8) >= 0 ? "\r\n" : "\n", Unit(json), IndentAt(json, open));
        if (last is null && lineEnd < 0)
        {
            var isBlank = json.AsSpan(open + 1, close - open - 1).Trim(" \t"u8).IsEmpty;
            return Splice(json, (open + 1)..(isBlank ? close : open + 1), layout.Before + Member(path, value, layout.Deeper) + layout.After);
        }
        if (lineEnd < 0) layout = Layout.Inline;
        var at = lineEnd >= 0 ? lineEnd : comma >= 0 ? comma + 1 : last!.Value;
        json = Splice(json, at..at, layout.Before + Member(path, value, layout.Deeper) + (comma >= 0 ? "," : ""));
        return last is { } end && comma < 0 ? Splice(json, end..end, ",") : json;
    }

    /// <summary>Finds the comma after the last member, and the end of the line that this member or its comma is on. -1 if there is none.</summary>
    static (int Comma, int LineEnd) AfterLast(ReadOnlySpan<byte> json, int at, int close)
    {
        var (comma, lineEnd) = (-1, -1);
        while (at < close)
        {
            if (json[at..].StartsWith("/*"u8)) at += json[at..].IndexOf("*/"u8) + 2;
            else if (json[at..].StartsWith("//"u8)) at += json[at..].IndexOfAny((byte)'\r', (byte)'\n');
            else
            {
                if (json[at] == ',') (comma, lineEnd) = (at, -1);
                else if (json[at] is (byte)'\r' or (byte)'\n' && lineEnd < 0) lineEnd = at;
                at++;
            }
        }
        return (comma, lineEnd);
    }

    static string Unit(ReadOnlySpan<byte> json)
    {
        foreach (var line in json.Split((byte)'\n'))
            if (json[line] is var text && text.Length - text.TrimStart(" \t"u8).Length is > 0 and var width && !text.Trim(" \t\r"u8).IsEmpty) return Encoding.UTF8.GetString(text[..width]);
        return "  ";
    }

    static string IndentAt(ReadOnlySpan<byte> json, int at)
    {
        var line = json[(json[..at].LastIndexOf((byte)'\n') + 1)..at];
        return Encoding.UTF8.GetString(line[..(line.Length - line.TrimStart(" \t"u8).Length)]);
    }

    static string Member(ReadOnlySpan<string> path, JsonNode? value, Layout layout)
        => $"\"{JsonEncodedText.Encode(path[0])}\": {(path.Length == 1 ? Raw(value) : Nested(path[1..], value, layout))}";

    static string Nested(ReadOnlySpan<string> path, JsonNode? value, Layout layout)
        => "{" + layout.Before + Member(path, value, layout.Deeper) + layout.After + "}";

    public static string Raw(JsonNode? value)
    {
        if (value is null) return "null";
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })) value.WriteTo(writer);
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    static byte[] Splice(byte[] json, Range old, string text) => [.. json[..old.Start], .. Encoding.UTF8.GetBytes(text), .. json[old.End..]];
}
