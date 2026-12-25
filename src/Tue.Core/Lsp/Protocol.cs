using System.Text.Json;
using Tue.Text;

namespace Tue.Lsp;

public enum Severity { Error = 1, Warning, Information, Hint }

/// <param name="IsPulled">Whether the editor asked for it. A server can also report on its own, and one kind of report does not replace the other.</param>
public sealed record Diagnostic(TextSpan Span, Severity Severity, string Message, string Source, bool IsPulled = false)
{
    public bool IsSerious => Severity <= Severity.Warning;
    /// <summary>As the server sent it. It finds its own notes in there again when the editor asks how to fix the problem.</summary>
    internal JsonElement Raw { get; init; }
}

public sealed record Location(string Path, TextSpan Span);

public sealed record TextEdit(TextSpan Span, string Text);

public sealed record FileEdit(string Path, IReadOnlyList<TextEdit> Edits);

/// <param name="Span">What the item replaces, or null for the word before the caret.</param>
/// <param name="Additional">Edits at other places, such as an import. Null when only <see cref="LanguageServer.ResolveAsync"/> knows them.</param>
public sealed record CompletionItem(string Label, CompletionKind Kind, string Detail, string FilterText, string SortText, string Text, TextSpan? Span, IReadOnlyList<TextEdit>? Additional)
{
    internal JsonElement Raw { get; init; }
}

/// <summary>With the numbers of the protocol.</summary>
public enum CompletionKind
{
    None, Text, Method, Function, Constructor, Field, Variable, Class, Interface, Module, Property, Unit, Value, Enum,
    Keyword, Snippet, Color, File, Reference, Folder, EnumMember, Constant, Struct, Event, Operator, TypeParameter,
}

public sealed record CompletionList(IReadOnlyList<CompletionItem> Items, bool IsIncomplete);

public sealed record Hover(string Text, bool IsMarkdown);

/// <param name="Container">The name of what it is in, or empty.</param>
/// <param name="Span">Of its name.</param>
public sealed record Symbol(string Name, string Container, CompletionKind Kind, TextSpan Span);

/// <summary>How to call a function.</summary>
/// <param name="Parameter">The part of the label about the parameter that the caret is at. Empty when there is none.</param>
public sealed record Signature(string Label, (int Start, int End) Parameter);

public sealed record ServerCommand(string Name, JsonElement Arguments);

/// <summary>Something that a server offers to do. <see cref="LanguageServer.OpenAsync"/> tells what it changes.</summary>
public sealed record CodeAction(string Title)
{
    internal JsonElement Raw { get; init; }
}

public enum SyncKind { None, Full, Incremental }

/// <param name="Features">Names from the protocol such as "hover" and "definition".</param>
/// <param name="Triggers">The characters after which to ask for completions.</param>
public sealed record ServerCapabilities(IReadOnlySet<string> Features, SyncKind Sync, bool WantsSaves, bool WantsTextOfSaves, string Triggers, bool ResolvesItems, string? DiagnosticsName)
{
    /// <summary>The characters after which to ask for the signature.</summary>
    public string SignatureTriggers { get; init; } = "";
    /// <summary>More of them for the time while it is shown.</summary>
    public string SignatureRetriggers { get; init; } = "";
    public bool ResolvesActions { get; init; }

    public static ServerCapabilities None { get; } = new(new HashSet<string>(), SyncKind.None, false, false, "", false, null);
}

/// <summary>Turns what a server sends into our types, with every form that the protocol allows. Throws what <see cref="JsonElement"/> throws when a value is of the wrong kind.</summary>
static class Protocol
{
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
            Characters("completionProvider", "triggerCharacters"),
            given.Get("completionProvider")?.IsOn("resolveProvider") == true,
            given.Get("diagnosticProvider")?.Text("identifier"))
        {
            SignatureTriggers = Characters("signatureHelpProvider", "triggerCharacters") is { Length: > 0 } triggers ? triggers : "(,",
            SignatureRetriggers = Characters("signatureHelpProvider", "retriggerCharacters"),
            ResolvesActions = given.Get("codeActionProvider")?.IsOn("resolveProvider") == true,
        };

        string Characters(string feature, string name) => string.Concat(given.Get(feature)?.Get(name).Items().Select(c => c.GetString()) ?? []);
    }

    public static IReadOnlyList<Diagnostic> ReadDiagnostics(JsonElement? diagnostics, bool isPulled) =>
    [
        .. from diagnostic in diagnostics.Items()
           let severity = diagnostic.Get("severity")?.GetInt32() ?? 1
           select new Diagnostic(ReadSpan(diagnostic.GetProperty("range")), (Severity)Math.Clamp(severity, 1, 4), diagnostic.Get("message") is { } message ? ReadMarkup(message).Text : "", diagnostic.Text("source") ?? "", isPulled) { Raw = diagnostic },
    ];

    public static (string? Path, int? Version, IReadOnlyList<Diagnostic> Diagnostics) ReadPublished(JsonElement parameters)
        => (DocumentUri.ToPath(parameters.GetProperty("uri").GetString()!), parameters.Get("version")?.GetInt32(), ReadDiagnostics(parameters.Get("diagnostics"), isPulled: false));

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
        var kind = (CompletionKind)(item.Get("kind")?.GetInt32() ?? 0);
        return new(label, kind is > CompletionKind.None and <= CompletionKind.TypeParameter ? kind : CompletionKind.None, string.Join(' ', new[] { item.Text("detail"), item.Get("labelDetails")?.Text("description") }.Where(text => text?.Length > 0).Distinct()),
            item.Text("filterText") ?? label, item.Text("sortText") ?? label, edit?.Text("newText") ?? item.Text("insertText") ?? label,
            (edit?.Get("range") ?? edit?.Get("insert")) is { } range ? ReadSpan(range) : null,
            item.Get("additionalTextEdits") is { } additional ? ReadEdits(additional) : null) { Raw = item };
    }

    /// <summary>The symbols from the top to the bottom of the file. A server sends them inside each other or in one list.</summary>
    public static IReadOnlyList<Symbol> ReadSymbols(JsonElement result)
    {
        var symbols = new List<Symbol>();
        Add(result, "");
        return [.. symbols.OrderBy(symbol => symbol.Span.Start)];

        void Add(JsonElement? level, string container)
        {
            foreach (var symbol in level.Items())
            {
                var name = symbol.GetProperty("name").GetString()!;
                symbols.Add(new(name, symbol.Text("containerName") ?? container, KindOf(symbol.Get("kind")?.GetInt32() ?? 0), ReadSpan((symbol.Get("selectionRange") ?? symbol.Get("location")?.Get("range"))!.Value)));
                Add(symbol.Get("children"), name);
            }
        }

        // The protocol numbers the kinds of symbols in another way.
        static CompletionKind KindOf(int symbolKind) => symbolKind switch
        {
            1 => CompletionKind.File, 2 or 3 or 4 => CompletionKind.Module, 5 => CompletionKind.Class, 6 => CompletionKind.Method, 7 or 20 => CompletionKind.Property,
            8 => CompletionKind.Field, 9 => CompletionKind.Constructor, 10 => CompletionKind.Enum, 11 => CompletionKind.Interface, 12 => CompletionKind.Function,
            13 => CompletionKind.Variable, 14 => CompletionKind.Constant, >= 15 and <= 21 => CompletionKind.Value, 22 => CompletionKind.EnumMember, 23 => CompletionKind.Struct,
            24 => CompletionKind.Event, 25 => CompletionKind.Operator, 26 => CompletionKind.TypeParameter, _ => CompletionKind.None,
        };
    }

    /// <summary>The signature that the server finds the most fitting one, or null when the caret is not in a call.</summary>
    public static Signature? ReadSignature(JsonElement result)
    {
        var all = result.Get("signatures").Items().ToArray();
        if (all.Length == 0) return null;
        var best = all[result.Get("activeSignature")?.GetInt32() is { } at && at >= 0 && at < all.Length ? at : 0];
        var label = string.Concat(best.GetProperty("label").GetString()!.Select(c => char.IsControl(c) ? ' ' : c));
        var parameters = best.Get("parameters").Items().ToArray();
        var active = (best.Get("activeParameter") ?? result.Get("activeParameter"))?.GetInt32() ?? 0;
        if (active < 0 || active >= parameters.Length) return new(label, default);
        // A server that names a parameter by its text means the first one after those before it. The name of the function can hold that text too.
        var (start, end) = (0, label.IndexOf('(') + 1);
        foreach (var parameter in parameters.Take(active + 1).Select(parameter => parameter.GetProperty("label")))
        {
            if (parameter.ValueKind == JsonValueKind.Array) (start, end) = (parameter[0].GetInt32(), parameter[1].GetInt32());
            else if (label.IndexOf(parameter.GetString()!, end, StringComparison.Ordinal) is >= 0 and var found) (start, end) = (found, found + parameter.GetString()!.Length);
            else return new(label, default);
        }
        return start >= 0 && start <= end && end <= label.Length ? new(label, (start, end)) : new(label, default);
    }

    /// <summary>What can be done. An action without an edit and a command stays only when the server <paramref name="resolves"/> it.</summary>
    public static IReadOnlyList<CodeAction> ReadActions(JsonElement result, bool resolves) =>
    [
        .. from action in ((JsonElement?)result).Items()
           where action.Get("disabled") is null && (resolves || action.Get("edit") is not null || action.Get("command") is not null)
           select new CodeAction(action.GetProperty("title").GetString()!) { Raw = action },
    ];

    public static (IReadOnlyList<FileEdit> Edits, ServerCommand? Command) ReadAction(JsonElement action)
    {
        // A command alone has its name where an action has a command inside.
        var command = action.Get("command") is { ValueKind: JsonValueKind.String } ? action : action.Get("command");
        return (action.Get("edit") is { } edit ? ReadWorkspaceEdit(edit) : [], command is { } given ? new(given.GetProperty("command").GetString()!, given.Get("arguments") ?? default) : null);
    }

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
