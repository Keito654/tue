using System.Text.Json;
using CsTtt.Text;

namespace CsTtt.Lsp;

public enum Severity { Error = 1, Warning, Information, Hint }

/// <param name="IsPulled">Whether the editor asked for it. A server can also report on its own, and one kind of report does not replace the other.</param>
public sealed record Diagnostic(TextSpan Span, Severity Severity, string Message, string Source, bool IsPulled = false)
{
    /// <summary>The other ones are hints, such as code that could be shorter.</summary>
    public bool IsSerious => Severity <= Severity.Warning;
}

public sealed record Location(string Path, TextSpan Span);

public sealed record TextEdit(TextSpan Span, string Text);

public sealed record FileEdit(string Path, IReadOnlyList<TextEdit> Edits);

/// <param name="Span">What the item replaces, or null for the word before the caret.</param>
/// <param name="Additional">Edits at other places, such as an import. Null when only <see cref="LanguageServer.ResolveAsync"/> knows them.</param>
public sealed record CompletionItem(string Label, string Kind, string Detail, string FilterText, string SortText, string Text, TextSpan? Span, IReadOnlyList<TextEdit>? Additional)
{
    internal JsonElement Raw { get; init; }
}

public sealed record CompletionList(IReadOnlyList<CompletionItem> Items, bool IsIncomplete);

public sealed record Hover(string Text, bool IsMarkdown);

public enum SyncKind { None, Full, Incremental }

/// <param name="Features">Names from the protocol such as "hover" and "definition".</param>
/// <param name="DiagnosticsName">Set when the server waits to be asked for problems. Sent along with the question.</param>
public sealed record ServerCapabilities(IReadOnlySet<string> Features, SyncKind Sync, bool WantsSaves, bool WantsTextOfSaves, string Triggers, bool ResolvesItems, string? DiagnosticsName)
{
    public static ServerCapabilities None { get; } = new(new HashSet<string>(), SyncKind.None, false, false, "", false, null);
}

/// <summary>Turns what a server sends into our types, with every form that the protocol allows. Throws what <see cref="JsonElement"/> throws when a value is of the wrong kind.</summary>
static class Protocol
{
    static readonly string[] Kinds =
    [
        "", "テキスト", "メソッド", "関数", "コンストラクター", "フィールド", "変数", "クラス", "インターフェイス", "モジュール", "プロパティ", "単位", "値", "列挙型",
        "キーワード", "スニペット", "色", "ファイル", "参照", "フォルダ", "列挙値", "定数", "構造体", "イベント", "演算子", "型引数",
    ];

    /// <summary>A property, or null when it is missing or null.</summary>
    static JsonElement? Get(this JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? value : null;

    static string? Text(this JsonElement element, string name) => element.Get(name)?.GetString();
    static bool IsOn(this JsonElement element, string name) => element.Get(name) is { ValueKind: JsonValueKind.True or JsonValueKind.Object };
    static bool IsNothing(this JsonElement element) => element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null;
    static IEnumerable<JsonElement> Items(this JsonElement? array) => array is { ValueKind: JsonValueKind.Array } items ? items.EnumerateArray() : [];

    /// <summary>Some servers send the largest number for the end of a line.</summary>
    static int Number(this JsonElement element, string name) => (int)Math.Clamp(element.GetProperty(name).GetDouble(), 0, 1 << 30);

    static Position ReadPosition(JsonElement position) => new(position.Number("line"), position.Number("character"));
    static TextSpan ReadSpan(JsonElement range) => TextSpan.Between(ReadPosition(range.GetProperty("start")), ReadPosition(range.GetProperty("end")));
    static TextEdit ReadEdit(JsonElement edit) => new(ReadSpan(edit.GetProperty("range")), edit.GetProperty("newText").GetString()!);

    public static IReadOnlyList<TextEdit> ReadEdits(JsonElement edits) => [.. ((JsonElement?)edits).Items().Select(ReadEdit)];

    public static ServerCapabilities ReadCapabilities(JsonElement result)
    {
        var given = result.GetProperty("capabilities");
        // Positions in another unit would put every edit behind the first 𠮟 at a wrong place.
        if (given.Text("positionEncoding") is { } encoding and not "utf-16") throw new FormatException(encoding);
        const string provider = "Provider";
        var sync = given.Get("textDocumentSync");
        var details = sync is { ValueKind: JsonValueKind.Object } options ? options : default;
        var kind = details.Get("change") ?? sync;
        return new(
            given.EnumerateObject().Where(p => p.Name.EndsWith(provider, StringComparison.Ordinal) && given.IsOn(p.Name)).Select(p => p.Name[..^provider.Length]).ToHashSet(),
            kind is { ValueKind: JsonValueKind.Number } number ? (SyncKind)number.GetInt32() : SyncKind.None,
            // A server that names only the kind of changes gets the saves as well.
            sync is { ValueKind: JsonValueKind.Number } || details.IsOn("save"),
            details.Get("save")?.IsOn("includeText") == true,
            string.Concat(given.Get("completionProvider")?.Get("triggerCharacters").Items().Select(c => c.GetString()) ?? []),
            given.Get("completionProvider")?.IsOn("resolveProvider") == true,
            given.Get("diagnosticProvider") is { ValueKind: JsonValueKind.Object } diagnostics ? diagnostics.Text("identifier") ?? "" : null);
    }

    public static IReadOnlyList<Diagnostic> ReadDiagnostics(JsonElement? diagnostics, bool isPulled) =>
    [
        .. from diagnostic in diagnostics.Items()
           let severity = diagnostic.Get("severity")?.GetInt32() ?? 1
           select new Diagnostic(ReadSpan(diagnostic.GetProperty("range")), (Severity)Math.Clamp(severity, 1, 4), diagnostic.Get("message") is { } message ? ReadMarkup(message).Text : "", diagnostic.Text("source") ?? "", isPulled),
    ];

    public static (string? Path, int? Version, IReadOnlyList<Diagnostic> Diagnostics) ReadPublished(JsonElement parameters)
        => (DocumentUri.ToPath(parameters.GetProperty("uri").GetString()!), parameters.Get("version")?.GetInt32(), ReadDiagnostics(parameters.Get("diagnostics"), isPulled: false));

    /// <returns>Null for the problems when they are the same as in the report with the id that was sent.</returns>
    public static (string? Id, IReadOnlyList<Diagnostic>? Diagnostics) ReadReport(JsonElement report)
        => (report.Text("resultId"), report.Text("kind") == "unchanged" ? null : ReadDiagnostics(report.Get("items"), isPulled: true));

    /// <summary>Places that are not in a file, such as decompiled code behind an own scheme, are left out.</summary>
    public static IReadOnlyList<Location> ReadLocations(JsonElement result) =>
    [
        .. from location in result.ValueKind == JsonValueKind.Array ? result.EnumerateArray() : result.IsNothing() ? [] : (IEnumerable<JsonElement>)[result]
           let path = DocumentUri.ToPath((location.Text("targetUri") ?? location.Text("uri"))!)
           where path is not null
           select new Location(path, ReadSpan((location.Get("targetSelectionRange") ?? location.Get("range"))!.Value)),
    ];

    public static Hover ReadHover(JsonElement result)
    {
        if (result.Get("contents") is not { } contents) return new("", false);
        if (contents.ValueKind != JsonValueKind.Array) return ReadMarkup(contents);
        return new(string.Join("\n\n", contents.EnumerateArray().Select(part => ReadMarkup(part).Text)), true);
    }

    static Hover ReadMarkup(JsonElement markup)
    {
        if (markup.ValueKind == JsonValueKind.String) return new(markup.GetString()!, true);
        var value = markup.Text("value") ?? "";
        return markup.Text("language") is { } language ? new($"```{language}\n{value}\n```", true) : new(value, markup.Text("kind") == "markdown");
    }

    public static CompletionList ReadCompletions(JsonElement result)
    {
        var items = result.ValueKind == JsonValueKind.Array ? result : result.Get("items");
        // A snippet has marks such as $1 in its text. The editor does not ask for them, but some servers send them anyway.
        return new([.. items.Items().Where(item => item.Get("insertTextFormat")?.GetInt32() != 2).Select(ReadCompletion).OrderBy(item => item.SortText, StringComparer.Ordinal)], result.IsOn("isIncomplete"));
    }

    public static CompletionItem ReadCompletion(JsonElement item)
    {
        var label = item.GetProperty("label").GetString()!;
        var edit = item.Get("textEdit");
        var kind = item.Get("kind")?.GetInt32() ?? 0;
        return new(label, kind > 0 && kind < Kinds.Length ? Kinds[kind] : "", string.Join(' ', new[] { item.Text("detail"), item.Get("labelDetails")?.Text("description") }.Where(text => text?.Length > 0).Distinct()),
            item.Text("filterText") ?? label, item.Text("sortText") ?? label, edit?.Text("newText") ?? item.Text("insertText") ?? label,
            (edit?.Get("range") ?? edit?.Get("insert")) is { } range ? ReadSpan(range) : null,
            item.Get("additionalTextEdits") is { } additional ? ReadEdits(additional) : null) { Raw = item };
    }

    /// <exception cref="IOException">The server wants to create, rename or delete files.</exception>
    public static IReadOnlyList<FileEdit> ReadWorkspaceEdit(JsonElement result)
    {
        var files = result.Get("documentChanges") is { } changes
            ? from change in ((JsonElement?)changes).Items()
              select change.Get("kind") is null ? (Uri: change.GetProperty("textDocument").GetProperty("uri").GetString()!, Edits: change.GetProperty("edits")) : throw new IOException("ファイルの作成、移動、削除をともなう変更には対応していません")
            : from change in result.Get("changes") is { } byFile ? byFile.EnumerateObject() : (IEnumerable<JsonProperty>)[] select (Uri: change.Name, Edits: change.Value);
        return
        [
            .. from file in files
               let path = DocumentUri.ToPath(file.Uri) ?? throw new IOException($"変更できない場所です: {file.Uri}")
               group ReadEdits(file.Edits) by path into parts
               select new FileEdit(parts.Key, [.. parts.SelectMany(edits => edits)]),
        ];
    }
}
