using System.Buffers;
using CsTtt.Text;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;
using Theme = TextMateSharp.Themes.Theme;

namespace CsTtt.Editing;

readonly record struct StyledSpan(int Start, int End, Style Style);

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
}

sealed class Languages
{
    static readonly Dictionary<string, (string Scope, string Name)> DotNetFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        [".config"] = ("text.xml", "XML"),
        [".runsettings"] = ("text.xml", "XML"),
        [".slnx"] = ("text.xml", "XML"),
        [".sln"] = ("source.sln", "Solution"),
    };

    static readonly Lazy<Languages> Shared = new(() => new Languages());
    readonly LanguageOptions _options = new();
    readonly Registry _registry;
    readonly Theme _theme;
    readonly Dictionary<int, Style> _styles = [];

    Languages()
    {
        _registry = new Registry(_options);
        _theme = _registry.GetTheme();
    }

    public static Task<(IGrammar Grammar, string Name, Languages Languages)?> LoadAsync(string path) => Task.Run(() => Shared.Value.Load(path));

    (IGrammar, string, Languages)? Load(string path)
    {
        var name = Path.GetFileName(path);
        lock (_registry)
        {
            for (var at = 0; at >= 0; at = name.IndexOf('.', at + 1))
            {
                var suffix = name[at..];
                if (at > 0 && DotNetFiles.TryGetValue(suffix, out var file) && _registry.LoadGrammar(file.Scope) is { } dotNet) return (dotNet, file.Name, this);
                if (_options.GetLanguageByExtension(at == 0 && suffix[0] != '.' ? "." + suffix.ToLowerInvariant() : suffix) is not { } language) continue;
                if (_registry.LoadGrammar(_options.GetScopeByLanguageId(language.Id)) is { } grammar)
                    return (grammar, language.Aliases is [var alias, ..] ? alias : language.Id, this);
            }
        }
        return null;
    }

    public Style StyleOf(int metadata)
    {
        if (_styles.TryGetValue(metadata, out var style)) return style;
        style = Style.None;
        // TextMate's default foreground is black, which stands for "no color of its own".
        if (EncodedTokenAttributes.GetForeground(metadata) is var id and not 0 && _theme.GetColor(id) is ['#', .. var hex] and not "#000000" && uint.TryParse(hex.AsSpan(0, 6), System.Globalization.NumberStyles.HexNumber, null, out var rgb))
            style = style.WithForeground(Color.Rgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        var font = EncodedTokenAttributes.GetFontStyle(metadata);
        if (font > 0 && font.HasFlag(FontStyle.Bold)) style |= TextStyle.Bold;
        if (font > 0 && font.HasFlag(FontStyle.Italic)) style |= TextStyle.Italic;
        if (font > 0 && font.HasFlag(FontStyle.Underline)) style |= TextStyle.Underline;
        return _styles[metadata] = style;
    }
}

sealed class Highlighter
{
    const int MaxLineLength = 5000;
    const int GuessLines = 200;
    const int CollectEveryLines = 200;
    const int MaxCachedSpans = 4096;

    readonly TextBuffer _buffer;
    readonly List<IStateStack?> _states = [];
    Dictionary<int, StyledSpan[]> _spans = [];
    Dictionary<int, StyledSpan[]>? _prevSpans;
    IGrammar? _grammar;
    Languages? _languages;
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
    public bool IsComplete => _grammar is null || _valid >= _buffer.LineCount;

    public async Task LoadAsync(string? path, Action<Action> post, Action loaded)
    {
        if (path is null || await Languages.LoadAsync(path).ConfigureAwait(false) is not { } found) return;
        post(() =>
        {
            (_grammar, LanguageName, _languages) = found;
            Reset();
            loaded();
        });
    }

    void Reset()
    {
        _states.Clear();
        _spans.Clear();
        _prevSpans = null;
        (_valid, _oldValid, _reusableFrom) = (0, 0, int.MaxValue);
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

    ITokenizeLineResult2 Tokenize(int line, IStateStack? state)
    {
        _tokenizedSinceCollect++;
        var text = _buffer[line];
        return _grammar!.TokenizeLine2(text.Length > MaxLineLength ? text[..MaxLineLength] : text, state, TimeSpan.FromMilliseconds(200));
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
