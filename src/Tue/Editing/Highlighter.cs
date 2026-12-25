using System.Buffers;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;
using Tue.App;
using Tue.Settings;
using Tue.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;
using Theme = TextMateSharp.Themes.Theme;

namespace Tue.Editing;

readonly record struct StyledSpan(int Start, int End, Style Style);

/// <summary>The colors of tokens: the "tokenColors" of a theme alone or, for a theme without them, its "syntax" colors.</summary>
sealed class TokenRules : IRawTheme
{
    /// <remarks>TextMateSharp ignores a rule without a foreground for longer scopes than its own. So the color stands in the background, which may be left out.</remarks>
    sealed record Rule(string? Scope, string? Color, string? FontStyle) : IRawThemeSetting, IThemeSetting
    {
        string? IRawThemeSetting.GetName() => null;
        object? IRawThemeSetting.GetScope() => Scope;
        IThemeSetting IRawThemeSetting.GetSetting() => this;
        object? IThemeSetting.GetFontStyle() => FontStyle;
        string? IThemeSetting.GetBackground() => Color;
        string? IThemeSetting.GetForeground() => NoColor;
    }

    /// <summary>Longer than a color of a theme, so it cannot be mistaken for one.</summary>
    public const string NoColor = "#00000000";

    static readonly (string Slot, string[] Scopes)[] Slots =
    [
        ("comment", ["comment", "punctuation.definition.comment"]),
        ("string", ["string", "punctuation.definition.string"]),
        ("regexp", ["string.regexp"]),
        ("number", ["constant.numeric"]),
        ("constant", ["constant.language"]),
        ("escape", ["constant.character.escape"]),
        ("keyword", ["keyword"]),
        ("control", ["keyword.control"]),
        ("operator", ["keyword.operator"]),
        ("storage", ["storage"]),
        ("function", ["entity.name.function", "support.function"]),
        ("decorator", ["storage.type.annotation", "entity.name.function.decorator", "punctuation.decorator"]),
        ("type", ["entity.name.type", "entity.name.class", "entity.other.inherited-class", "support.type", "support.class"]),
        ("namespace", ["entity.name.namespace", "entity.name.module"]),
        ("builtin", ["support"]),
        ("variable", ["variable"]),
        ("parameter", ["variable.parameter"]),
        ("property", ["variable.other.property", "variable.other.object.property"]),
        ("readonlyVariable", ["variable.other.constant", "variable.other.enummember"]),
        ("self", ["variable.language"]),
        ("punctuation", ["punctuation"]),
        ("interpolation", ["punctuation.definition.template-expression"]),
        ("tag", ["entity.name.tag"]),
        ("attribute", ["entity.other.attribute-name"]),
        ("selector",
        [
            "entity.name.tag.css", "entity.name.tag.less", "source.css punctuation.definition.entity",
            "source.css entity.other.attribute-name.class", "source.css entity.other.attribute-name.id", "source.css entity.other.attribute-name.scss",
            "source.css entity.other.attribute-name.pseudo-class", "source.css entity.other.attribute-name.pseudo-element",
            "source.css entity.other.attribute-name.parent-selector", "source.css entity.other.attribute-name.parent",
        ]),
        ("heading", ["markup.heading", "entity.name.section"]),
        ("bold", ["markup.bold"]),
        ("italic", ["markup.italic"]),
        ("quote", ["markup.quote"]),
        ("link", ["markup.underline.link", "string.other.link"]),
        ("code", ["markup.inline.raw"]),
        ("inserted", ["markup.inserted", "punctuation.definition.inserted"]),
        ("deleted", ["markup.deleted", "punctuation.definition.deleted"]),
        ("invalid", ["invalid"]),
    ];

    readonly Rule[] _rules;

    public TokenRules(ThemeFile theme)
    {
        IEnumerable<TokenColor> colors = theme.TokenColors is { Count: > 0 } own ? own
            : from slot in Slots
              let style = $"syntax.{slot.Slot}"
              from scope in slot.Scopes
              select new TokenColor(scope, theme[$"{style}.fg"] is { Length: > 0 } color ? color : NoColor,
                  $"{(theme[$"{style}.bold"] != "" ? "bold" : "")} {(theme[$"{style}.italic"] != "" ? "italic" : "")}");
        _rules = [new(null, NoColor, null), .. colors.Select(c => new Rule(c.Scope, c.Foreground, c.FontStyle))];
    }

    /// <summary>TextMateSharp wants the scope of a selector with parents to stand among its parents as well, and so such a selector never matches.</summary>
    public void Repair(Theme theme)
    {
        foreach (var rule in _rules)
        {
            if (rule.Scope?.LastIndexOf(' ') is not (>= 0 and var at)) continue;
            var scope = rule.Scope[(at + 1)..];
            foreach (var match in theme.Match([scope]))
                if (match.parentScopes is [var first, _, ..] && first == scope) match.parentScopes.RemoveAt(0);
        }
    }

    public string? GetInclude() => null;
    public string? GetName() => null;
    public ICollection<IRawThemeSetting> GetSettings() => [];
    public ICollection<IRawThemeSetting> GetTokenColors() => _rules;
    public ICollection<KeyValuePair<string, object>> GetGuiColors() => [];
}

sealed class LanguageOptions() : RegistryOptions(ThemeName.DarkPlus), IRegistryOptions
{
    static ReadOnlySpan<byte> SolutionGrammar => """
        {
          "scopeName": "source.sln",
          "patterns": [
            { "match": "^\\s*#.*", "name": "comment.line.number-sign.sln" },
            {
              "match": "^\\s*((?:Project|Global)Section)\\((\\w+)\\)",
              "captures": { "1": { "name": "keyword.control.sln" }, "2": { "name": "entity.name.type.section.sln" } }
            },
            { "match": "^\\s*(?:Project(?=\\(\")|(?:Global|End(?:Project|Global)(?:Section)?)\\s*$)", "name": "keyword.control.sln" },
            { "match": "^\\s*[^=]+?(?=\\s*=)", "name": "variable.other.sln" },
            { "match": "\"[^\"]*\"", "name": "string.quoted.double.sln" },
            { "match": "(?<=\\s)\\d+(?:\\.\\d+)+\\s*$", "name": "constant.numeric.sln" },
            { "match": "(?<=\\s)(?:TRUE|FALSE)\\s*$", "name": "constant.language.sln" }
          ]
        }
        """u8;

    IRawGrammar IRegistryOptions.GetGrammar(string scopeName)
        => scopeName == "source.sln" ? GrammarReader.ReadGrammarSync(new StreamReader(new MemoryStream(SolutionGrammar.ToArray()))) : GetGrammar(scopeName);

    IRawTheme IRegistryOptions.GetDefaultTheme() => new TokenRules(Palette.Source);
}

sealed class Languages
{
    static readonly Dictionary<string, (string Scope, string Name, string Id)> DotNetFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        [".config"] = ("text.xml", "XML", "xml"),
        [".runsettings"] = ("text.xml", "XML", "xml"),
        [".slnx"] = ("text.xml", "XML", "xml"),
        [".sln"] = ("source.sln", "Solution", "sln"),
    };

    static readonly Lazy<Languages> Shared = new(() => new Languages());
    readonly LanguageOptions _options = new();
    readonly Registry _registry;
    readonly Dictionary<int, Style> _styles = [];
    Theme _theme = null!;
    ThemeFile? _source;

    Languages()
    {
        _registry = new Registry(_options);
        Follow(Palette.Source);
    }

    /// <summary>Takes over a changed theme. What was tokenized before has numbers of the old one.</summary>
    public void Follow(ThemeFile source)
    {
        if (_source == source) return;
        // Grammars load in the background and are kept in the same registry.
        lock (_registry)
        {
            var rules = new TokenRules(source);
            _registry.SetTheme(rules);
            (_source, _theme) = (source, _registry.GetTheme());
            rules.Repair(_theme);
        }
        _styles.Clear();
    }

    /// <summary>A name that a file in this language could have. Markdown names languages in many ways, such as "csharp", "C#" and "cs".</summary>
    public static string FileNameOf(string language)
    {
        bool Is(string name) => name.Equals(language, StringComparison.OrdinalIgnoreCase);
        return Shared.Value._options.GetAvailableLanguages().Find(known => Is(known.Id) || known.Aliases?.Exists(Is) == true)?.Extensions?.FirstOrDefault() ?? "." + language;
    }

    public static Task<(IGrammar Grammar, string Name, string Id, Languages Languages)?> LoadAsync(string path) => Task.Run(() => Shared.Value.Load(path));

    (IGrammar, string, string, Languages)? Load(string path)
    {
        var name = Path.GetFileName(path);
        lock (_registry)
        {
            for (var at = 0; at >= 0; at = name.IndexOf('.', at + 1))
            {
                var suffix = name[at..];
                if (at > 0 && DotNetFiles.TryGetValue(suffix, out var file) && _registry.LoadGrammar(file.Scope) is { } dotNet) return (dotNet, file.Name, file.Id, this);
                if (_options.GetLanguageByExtension(at == 0 && suffix[0] != '.' ? "." + suffix.ToLowerInvariant() : suffix) is not { } language) continue;
                if (_registry.LoadGrammar(_options.GetScopeByLanguageId(language.Id)) is { } grammar)
                    return (grammar, language.Aliases is [var alias, ..] ? alias : language.Id, language.Id, this);
            }
        }
        return null;
    }

    public Style StyleOf(int metadata)
    {
        if (_styles.TryGetValue(metadata, out var style)) return style;
        style = Style.None;
        if (_theme.GetColor(EncodedTokenAttributes.GetBackground(metadata)) is var color and not TokenRules.NoColor) style = style.WithForeground(Palette.Parse(color));
        var font = EncodedTokenAttributes.GetFontStyle(metadata);
        if (font > 0 && font.HasFlag(FontStyle.Bold)) style |= TextStyle.Bold;
        if (font > 0 && font.HasFlag(FontStyle.Italic)) style |= TextStyle.Italic;
        if (font > 0 && font.HasFlag(FontStyle.Underline)) style |= TextStyle.Underline;
        if (font > 0 && font.HasFlag(FontStyle.Strikethrough)) style |= TextStyle.Strikethrough;
        return _styles[metadata] = style;
    }
}

sealed class Highlighter
{
    const int MaxLineLength = 5000;
    const int GuessLines = 200;
    const int CollectEveryLines = 200;
    const int MaxCachedSpans = 4096;
    /// <summary>StandardTokenType.String, which TextMateSharp keeps to itself.</summary>
    const int StringToken = 2;

    readonly TextBuffer _buffer;
    readonly List<IStateStack?> _states = [];
    Dictionary<int, StyledSpan[]> _spans = [];
    Dictionary<int, StyledSpan[]>? _prevSpans;
    IGrammar? _grammar;
    Languages? _languages;
    ThemeFile? _theme;
    int _valid;
    int _tokenizedSinceCollect;

    bool _wasComplete;
    int _reusableFrom = int.MaxValue;
    int _oldValid;

    public Highlighter(TextBuffer buffer)
    {
        _buffer = buffer;
        buffer.Changed += OnChanged;
    }

    public string LanguageName { get; private set; } = "Plain Text";
    public string? LanguageId { get; private set; }
    /// <summary>The theme has changed, so the text has to be read again from the start with <see cref="Advance"/>.</summary>
    public event Action? Restarted;
    public bool HasLanguage => _grammar is not null;
    public bool IsComplete => _grammar is null || _valid >= _buffer.LineCount;

    public async Task LoadAsync(string? path, Action<Action> post, Action loaded)
    {
        if (path is null || await Languages.LoadAsync(path).ConfigureAwait(false) is not { } found) return;
        post(() =>
        {
            (_grammar, LanguageName, LanguageId, _languages) = found;
            _theme = null;
            FollowTheme();
            loaded();
        });
    }

    bool FollowTheme()
    {
        if (_theme == Palette.Source) return false;
        _theme = Palette.Source;
        _languages!.Follow(_theme);
        _states.Clear();
        _spans.Clear();
        _prevSpans = null;
        (_valid, _oldValid, _reusableFrom) = (0, 0, int.MaxValue);
        return true;
    }

    void OnChanged(TextChange change)
    {
        var (first, last) = (change.Old.Start.Line, change.Old.End.Line);
        if (first < _states.Count)
        {
            var removed = Math.Min(last, _states.Count - 1) - first + 1;
            _states.RemoveRange(first, removed);
            _states.InsertRange(first, new IStateStack?[change.NewEnd.Line - first + 1]);
        }
        var known = Math.Max(_valid, _oldValid);
        _oldValid = known > last ? known + change.LineDelta : 0;
        _reusableFrom = _reusableFrom == int.MaxValue ? change.NewEnd.Line : Math.Max(_reusableFrom > last ? _reusableFrom + change.LineDelta : 0, change.NewEnd.Line);
        _valid = Math.Min(_valid, first);
        if (change.LineDelta != 0) { _spans.Clear(); _prevSpans = null; }
        else for (var i = first; i <= change.NewEnd.Line; i++) { _spans.Remove(i); _prevSpans?.Remove(i); }
    }

    public bool Advance(TimeSpan budget)
    {
        if (_grammar is not null) FollowTheme();
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!IsComplete)
        {
            Step(_valid);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start) > budget) break;
        }
        // The regex engine holds native memory until its small managed objects are collected. The collector does not
        // see that memory, so a large file would otherwise grow the process by 100 MB. Objects that were in use during
        // one collection are in generation 1 by the next. After the first pass, what is left of loading the file goes too.
        var isLoaded = IsComplete && !_wasComplete;
        _wasComplete |= isLoaded;
        if (isLoaded)
        {
            _tokenizedSinceCollect = 0;
            GC.Collect(2);
        }
        else if (_tokenizedSinceCollect >= CollectEveryLines)
        {
            _tokenizedSinceCollect = 0;
            GC.Collect(1);
        }
        return !IsComplete;
    }

    public ReadOnlySpan<StyledSpan> SpansOf(int line)
    {
        if (_grammar is null || line >= _buffer.LineCount) return [];
        if (FollowTheme()) Restarted?.Invoke();
        if (_valid < line && line - _valid <= GuessLines) while (_valid < line) Step(_valid);
        if (TryGetSpans(line, out var spans)) return spans;

        IStateStack? state = null;
        if (line <= _valid) state = line == 0 ? null : _states[line - 1];
        else
        {
            for (var i = Math.Max(0, line - 50); i < line; i++) state = Tokenize(i, state).RuleStack;
        }
        var result = Tokenize(line, state);
        spans = ToSpans(result, _buffer[line].Length);
        if (line <= _valid) CacheSpans(line, spans);
        return spans;
    }

    /// <summary>Whether text that is typed at a place becomes part of a string, or null while the lines before it are not read yet.</summary>
    public bool? IsInString(int line, int column)
    {
        if (_grammar is null) return false;
        if (_valid < line && line - _valid <= GuessLines) while (_valid < line) Step(_valid);
        if (_valid < line || column >= MaxLineLength) return null;
        var tokens = Tokenize(_buffer[line][..column] + "x", line == 0 ? null : _states[line - 1]).Tokens;
        return tokens.Length > 0 && EncodedTokenAttributes.GetTokenType(tokens[^1]) == StringToken;
    }

    bool TryGetSpans(int line, out StyledSpan[] spans)
    {
        if (_spans.TryGetValue(line, out spans!)) return true;
        if (_prevSpans is not null && _prevSpans.Remove(line, out spans!))
        {
            CacheSpans(line, spans);
            return true;
        }
        return false;
    }

    void CacheSpans(int line, StyledSpan[] spans)
    {
        if (_spans.Count >= MaxCachedSpans)
        {
            _prevSpans = _spans;
            _spans = new Dictionary<int, StyledSpan[]>(256);
        }
        _spans[line] = spans;
    }

    void Step(int line)
    {
        var result = Tokenize(line, line == 0 ? null : _states[line - 1]);
        var end = result.RuleStack;
        if (_states.Count == 0) _states.EnsureCapacity(_buffer.LineCount);
        while (_states.Count <= line) _states.Add(null);
        var same = line >= _reusableFrom && _states[line] is { } old && old.Equals(end);
        if (!same) { _spans.Remove(line + 1); _prevSpans?.Remove(line + 1); }
        _states[line] = end;
        if (_spans.Count < MaxCachedSpans) { _spans[line] = ToSpans(result, _buffer[line].Length); _prevSpans?.Remove(line); }
        else { _spans.Remove(line); _prevSpans?.Remove(line); }
        _valid = line + 1;
        if (!same) return;
        _valid = Math.Max(_valid, Math.Min(_oldValid, _states.Count));
        (_oldValid, _reusableFrom) = (0, int.MaxValue);
    }

    ITokenizeLineResult2 Tokenize(int line, IStateStack? state) => Tokenize(_buffer[line], state);

    ITokenizeLineResult2 Tokenize(string text, IStateStack? state)
    {
        _tokenizedSinceCollect++;
        // Without a time limit. The first lines of a language wait for its regular expressions to compile, and on a busy
        // machine a limit stops in the middle of such a line. All lines below then start in the wrong state.
        return _grammar!.TokenizeLine2(text.Length > MaxLineLength ? text[..MaxLineLength] : text, state, TimeSpan.MaxValue);
    }

    StyledSpan[] ToSpans(ITokenizeLineResult2 result, int length)
    {
        var tokens = result.Tokens;
        var maxSpans = tokens.Length >> 1;
        if (maxSpans == 0) return [];
        StyledSpan[]? rented = null;
        Span<StyledSpan> scratch = maxSpans <= 128 ? stackalloc StyledSpan[128] : (rented = ArrayPool<StyledSpan>.Shared.Rent(maxSpans));
        try
        {
            var count = 0;
            for (var i = 0; i < tokens.Length; i += 2)
            {
                var end = i + 2 < tokens.Length ? tokens[i + 2] : length;
                var style = _languages!.StyleOf(tokens[i + 1]);
                if (end > tokens[i] && style != Style.None) scratch[count++] = new StyledSpan(tokens[i], Math.Min(end, length), style);
            }
            return count == 0 ? [] : scratch[..count].ToArray();
        }
        finally
        {
            if (rented is not null) ArrayPool<StyledSpan>.Shared.Return(rented);
        }
    }
}
