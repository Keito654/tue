using System.Text.Json;

namespace Tue.Settings;

/// <summary>One selector of a VS Code tokenColors rule. A null style keeps that of the enclosing scope, and an empty one resets it.</summary>
public sealed record TokenColor(string Scope, string? Foreground, string? FontStyle);

/// <summary>A theme of ttt. Values go by their path in the file, such as "editor.selection.bg". Colors that the file leaves out are filled in the way ttt does.</summary>
public sealed class ThemeFile
{
    public static readonly string[] AnsiNames =
    [
        "black", "red", "green", "yellow", "blue", "magenta", "cyan", "white",
        "brightBlack", "brightRed", "brightGreen", "brightYellow", "brightBlue", "brightMagenta", "brightCyan", "brightWhite",
    ];

    const string Resources = "themes/";
    static readonly JsonDocumentOptions Reading = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    readonly Dictionary<string, string> _values = new()
    {
        ["default.fg"] = "#fafafa", ["default.bg"] = "#1f1f1f", ["muted.fg"] = "#888888", ["border.fg"] = "#555555",
        ["menu.active.fg"] = "#ffffff", ["menu.active.bg"] = "#505050", ["menu.active.bold"] = "true",
        ["tabs.active.fg"] = "#ffffff", ["tabs.active.bold"] = "true", ["tabs.inactive.fg"] = "#999999",
        ["sidebar.header.fg"] = "#ffffff", ["sidebar.header.bold"] = "true",
        ["sidebar.selected.fg"] = "#ffffff", ["sidebar.selected.bg"] = "#37373d",
        ["dialog.selected.fg"] = "#ffffff", ["dialog.selected.bg"] = "#37373d",
        ["editor.activeLine.bg"] = "#282828", ["editor.selection.bg"] = "#434343", ["editor.lineNumber.fg"] = "#999999",
        ["editor.searchMatch.bg"] = "#623800", ["editor.searchActive.bg"] = "#9e6a03", ["editor.bracketMatch.bg"] = "#3a3a3a",
        ["scrollbar.fg"] = "#999999", ["scrollbar.bg"] = "#555555", ["diff.collapsedEmphasis.bold"] = "true",
        ["syntax.comment.fg"] = "#6a9955", ["syntax.string.fg"] = "#ce9178", ["syntax.keyword.fg"] = "#569cd6",
        ["syntax.number.fg"] = "#b5cea8", ["syntax.operator.fg"] = "#d4d4d4", ["syntax.function.fg"] = "#dcdcaa",
        ["syntax.type.fg"] = "#4ec9b0", ["syntax.builtin.fg"] = "#4ec9b0", ["syntax.variable.fg"] = "#9cdcfe",
        ["syntax.punctuation.fg"] = "#d4d4d4", ["syntax.tag.fg"] = "#569cd6", ["syntax.attribute.fg"] = "#9cdcfe",
        ["terminal.black"] = "#1e1e1e", ["terminal.red"] = "#f44747", ["terminal.green"] = "#6a9955", ["terminal.yellow"] = "#d7ba7d",
        ["terminal.blue"] = "#569cd6", ["terminal.magenta"] = "#c586c0", ["terminal.cyan"] = "#4ec9b0", ["terminal.white"] = "#d4d4d4",
        ["terminal.brightBlack"] = "#808080", ["terminal.brightRed"] = "#f14c4c", ["terminal.brightGreen"] = "#73c991", ["terminal.brightYellow"] = "#e2c08d",
        ["terminal.brightBlue"] = "#6cb6ff", ["terminal.brightMagenta"] = "#d670d6", ["terminal.brightCyan"] = "#58d1c9", ["terminal.brightWhite"] = "#e5e5e5",
        ["borders.horizontal"] = "─", ["borders.vertical"] = "│",
        ["borders.topLeft"] = "╭", ["borders.topRight"] = "╮", ["borders.bottomLeft"] = "╰", ["borders.bottomRight"] = "╯",
        ["borders.topTee"] = "┬", ["borders.bottomTee"] = "┴", ["borders.leftTee"] = "├", ["borders.rightTee"] = "┤",
    };

    ThemeFile(JsonElement json)
    {
        IReadOnlyList<string> brackets = ["yellow", "magenta", "blue"];
        Read(json, "");
        if (Member(Member(json, "editor"), "bracketColors") is { ValueKind: JsonValueKind.Array } colors) brackets = [.. ItemsOf(colors).Select(c => TextOf(c) ?? "")];
        TokenColors = [.. ItemsOf(Member(json, "tokenColors")).SelectMany(TokensOf)];
        Resolve();
        BracketColors = [.. brackets.Select(c => Color(c) ?? (this[$"syntax.{c}.fg"] is { Length: > 0 } syntax ? syntax : this[$"terminal.{c}"])).Where(c => c != "").Take(6)];
    }

    /// <summary>A color as "#rrggbb", a line character, or "true". Empty if the theme does not say.</summary>
    public string this[string path] => _values.GetValueOrDefault(path, "");
    public IReadOnlyList<string> BracketColors { get; }
    public IReadOnlyList<TokenColor> TokenColors { get; }

    public const string DefaultName = "default-dark";
    public static ThemeFile Default { get; } = Parse(BuiltIn(DefaultName)!);

    /// <param name="folder">Holds the themes of the user. They win over built-in ones with the same name.</param>
    public static (ThemeFile? Theme, string? Error) Load(string folder, string name)
    {
        try
        {
            var path = Path.Combine(folder, name + ".json");
            if (Path.GetFileName(name) == name && File.Exists(path)) return (Parse(File.OpenRead(path)), null);
            if (name == DefaultName) return (Default, null);
            return BuiltIn(name) is { } file ? (Parse(file), null) : (null, $"テーマ「{name}」がありません");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return (null, $"テーマ「{name}」を読めません: {e.Message}");
        }
    }

    static Stream? BuiltIn(string name) => typeof(ThemeFile).Assembly.GetManifestResourceStream($"{Resources}{name}.json");

    static ThemeFile Parse(Stream file)
    {
        using (file)
        using (var json = JsonDocument.Parse(file, Reading)) return new ThemeFile(json.RootElement);
    }

    public static IReadOnlyList<string> Names(string folder)
    {
        var own = Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.json") : [];
        var builtIn = typeof(ThemeFile).Assembly.GetManifestResourceNames().Where(name => name.StartsWith(Resources));
        return [.. own.Concat(builtIn).Select(file => Path.GetFileNameWithoutExtension(file)).Distinct().Order(StringComparer.Ordinal)];
    }

    void Read(JsonElement json, string prefix)
    {
        foreach (var item in json.EnumerateObject())
        {
            var path = prefix + item.Name;
            if (item.Value.ValueKind == JsonValueKind.Object) Read(item.Value, path + ".");
            else if (item.Name is "bold" or "italic") { if (item.Value.ValueKind is JsonValueKind.True or JsonValueKind.False) _values[path] = item.Value.GetBoolean() ? "true" : ""; }
            else if ((prefix == "borders." ? TextOf(item.Value) : Color(TextOf(item.Value))) is { Length: > 0 } value) _values[path] = value;
        }
    }

    // Users write themes by hand. A value of the wrong kind counts as missing, like a color that is none.
    static JsonElement? Member(JsonElement? json, string name) => json is { ValueKind: JsonValueKind.Object } parent && parent.TryGetProperty(name, out var value) ? value : null;
    static IEnumerable<JsonElement> ItemsOf(JsonElement? json) => json is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];
    static string? TextOf(JsonElement? json) => json is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;

    static IEnumerable<TokenColor> TokensOf(JsonElement rule)
    {
        if (Member(rule, "settings") is not { } settings) return [];
        var (foreground, font) = (Color(TextOf(Member(settings, "foreground"))), TextOf(Member(settings, "fontStyle")));
        var scope = Member(rule, "scope");
        var scopes = TextOf(scope)?.Split(',') ?? ItemsOf(scope).Select(item => TextOf(item) ?? "");
        return scopes.Select(s => new TokenColor(string.Join(' ', s.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries)), foreground, font)).Where(t => t.Scope != "");
    }

    static string? Color(string? text)
    {
        if (text is not ['#', .. var hex] || !hex.All(char.IsAsciiHexDigit)) return null;
        if (hex.Length is 3 or 4) hex = string.Concat(hex[..3].Select(c => new string(c, 2)));
        return hex.Length is 6 or 8 ? "#" + hex[..6].ToLowerInvariant() : null;
    }

    void Fill(string path, params ReadOnlySpan<string> candidates)
    {
        foreach (var value in candidates)
            if (this[path] == "") _values[path] = value;
    }

    /// <summary>Takes over a whole style, unless the theme says anything about it.</summary>
    void Inherit(string style, string from)
    {
        string[] parts = ["fg", "bg", "bold", "italic"];
        if (parts.Any(part => this[$"{style}.{part}"] != "")) return;
        foreach (var part in parts) _values[$"{style}.{part}"] = this[$"{from}.{part}"];
    }

    void Resolve()
    {
        var (text, back) = (this["default.fg"], this["default.bg"]);
        Fill("commitHeader.fg", text);
        Fill("commitHeader.bg", back);
        Fill("dialog.muted.fg", this["muted.fg"]);
        Fill("input.item.bg", back);
        Fill("input.item.fg", text);
        Fill("input.placeholder.fg", this["muted.fg"]);
        Fill("input.action.fg", this["muted.fg"]);
        Fill("button.item.bg", back);
        Fill("button.item.fg", text);
        Fill("button.focused.bg", this["sidebar.selected.bg"]);
        Fill("button.focused.fg", this["sidebar.selected.fg"]);
        Fill("button.filled.bg", this["editor.activeLine.bg"], Mix(back, text, 0.12));
        Fill("button.filled.fg", text);
        Fill("button.inverse.bg", text);
        Fill("button.inverse.fg", back);
        Fill("borderActive.fg", text);
        Fill("borderHover.fg", this["borderActive.fg"]);
        Inherit("tabs.selected", "sidebar.selected");

        Fill("diff.added.bg", "#1e2e1e");
        Fill("diff.deleted.bg", "#2e1e1e");
        Fill("diff.modified.bg", "#2e2e1e");
        ResolveMergeSide("diff.current", this["terminal.green"]);
        ResolveMergeSide("diff.incoming", this["terminal.blue"]);
        Fill("diff.collapsedEmphasis.fg", text);
        _values["diff.collapsedEmphasis.fg"] = Readable(this["diff.collapsedEmphasis.fg"], this["diff.collapsedEmphasis.bg"] is { Length: > 0 } emphasis ? emphasis : back);
        Inherit("diff.collapsedHover", "diff.collapsed");
        Fill("diff.collapsedHover.bg", this["editor.activeLine.bg"]);
        Fill("diff.gutterAdded.fg", "#73c991");
        Fill("diff.gutterDeleted.fg", "#f14c4c");
        Fill("diff.gutterModified.fg", "#e2c08d");
        _values["diff.gutterAdded.fg"] = Readable(this["diff.gutterAdded.fg"], this["diff.added.bg"]);
        _values["diff.gutterDeleted.fg"] = Readable(this["diff.gutterDeleted.fg"], this["diff.deleted.bg"]);

        Fill("editor.indentGuide.fg", this["editor.lineNumber.fg"]);
        Fill("editor.indentGuideActive.fg", Mix(this["editor.indentGuide.fg"], text, 0.45));
        foreach (var (name, color) in (ReadOnlySpan<(string, string)>)[("success", "#73c991"), ("danger", "#f14c4c"), ("warning", "#e2c08d"), ("conflict", "#c586c0")])
        {
            Fill($"{name}.fg", color);
            _values[$"{name}Staged.fg"] = Mix(this[$"{name}.fg"], back, 0.45);
        }
        Fill("editor.diagnostics.error.fg", this["danger.fg"]);
        Fill("editor.diagnostics.warning.fg", this["warning.fg"]);
        Fill("editor.diagnostics.info.fg", text);
        Fill("editor.diagnostics.hint.fg", text);
        (_values["hover.bold.bold"], _values["hover.italic.italic"]) = ("true", "true");
        Fill("hover.bold.fg", text);
        Fill("hover.italic.fg", text);
        Fill("hover.code.fg", this["syntax.string.fg"]);
        foreach (var name in AnsiNames[1..7]) Fill($"fileIcons.{name}.fg", this[$"terminal.{name}"]);
        Fill("terminal.foreground", text);
        Fill("terminal.background", back);
        Fill("terminal.selection", this["editor.selection.bg"]);
        ResolveSyntax(text);

        // ttt has no counterpart for these. They follow from the colors above so that they fit every theme.
        _values["accent.fg"] = Readable(this["terminal.blue"], back);
        _values["diff.addedText.bg"] = Mix(this["diff.added.bg"], this["diff.gutterAdded.fg"], 0.3);
        _values["diff.deletedText.bg"] = Mix(this["diff.deleted.bg"], this["diff.gutterDeleted.fg"], 0.3);
        _values["diff.filler.bg"] = Mix(back, text, 0.04);
    }

    void ResolveMergeSide(string side, string accent)
    {
        var back = this["default.bg"];
        Fill($"{side}.fg", accent);
        Fill($"{side}.bg", Mix(back, this[$"{side}.fg"], 0.15));
        _values[$"{side}Marker.bg"] = Mix(back, this[$"{side}.fg"], 0.30);
        _values[$"{side}Marker.fg"] = Readable(this[$"{side}.fg"], this[$"{side}Marker.bg"]);
    }

    void ResolveSyntax(string text)
    {
        if (this["syntax.heading.fg"] + this["syntax.heading.bg"] + this["syntax.heading.bold"] + this["syntax.heading.italic"] == "")
        {
            Inherit("syntax.heading", "syntax.keyword");
            _values["syntax.heading.bold"] = "true";
        }
        (_values["plainBold.fg"], _values["plainBold.bold"]) = (text, "true");
        (_values["plainItalic.fg"], _values["plainItalic.italic"]) = (text, "true");
        ReadOnlySpan<(string Slot, string From)> finer =
        [
            ("regexp", "syntax.string"), ("bold", "plainBold"), ("italic", "plainItalic"), ("quote", "syntax.comment"),
            ("inserted", "diff.added"), ("deleted", "diff.deleted"), ("invalid", "danger"),
            ("control", "syntax.keyword"), ("storage", "syntax.keyword"), ("constant", "syntax.keyword"), ("escape", "syntax.string"),
            ("parameter", "syntax.variable"), ("property", "syntax.variable"), ("self", "syntax.keyword"), ("namespace", "syntax.type"),
            ("decorator", "syntax.function"), ("link", "syntax.string"), ("code", "syntax.string"), ("interpolation", "syntax.punctuation"),
            ("selector", "syntax.tag"), ("readonlyVariable", "syntax.variable"),
        ];
        foreach (var (slot, from) in finer) Inherit($"syntax.{slot}", from);
    }

    static int[] Channels(string color) => [Convert.ToInt32(color[1..3], 16), Convert.ToInt32(color[3..5], 16), Convert.ToInt32(color[5..7], 16)];

    static string Mix(string from, string to, double amount)
        => "#" + string.Concat(Channels(from).Zip(Channels(to), (a, b) => ((int)Math.Round(a + (b - a) * amount, MidpointRounding.AwayFromZero)).ToString("x2")));

    static double Contrast(string a, string b)
    {
        static double Luminance(string color)
        {
            var c = Array.ConvertAll(Channels(color), v => v / 255.0 is var s && s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4));
            return 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
        }
        var (one, other) = (Luminance(a), Luminance(b));
        return (Math.Max(one, other) + 0.05) / (Math.Min(one, other) + 0.05);
    }

    /// <summary>Moves a color toward black or white until text in it stands out from the background.</summary>
    static string Readable(string color, string back)
    {
        const double enough = 4.5;
        var goal = Contrast("#ffffff", back) > Contrast("#000000", back) ? "#ffffff" : "#000000";
        for (var step = 0; step <= 255; step++)
            if (Mix(color, goal, step / 255.0) is var mixed && Contrast(mixed, back) >= enough) return mixed;
        return goal;
    }
}
