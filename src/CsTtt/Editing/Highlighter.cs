using CsTtt.Text;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars;
using TextMateSharp.Registry;
using TextMateSharp.Themes;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;
using Theme = TextMateSharp.Themes.Theme;

namespace CsTtt.Editing;

/// <summary>A colored run inside one line, in UTF-16 columns.</summary>
readonly record struct StyledSpan(int Start, int End, Style Style);

/// <summary>The bundled grammars and theme. Building them is slow, so it happens once, off the UI thread.</summary>
sealed class Languages
{
    static readonly Lazy<Languages> Shared = new(() => new Languages());
    readonly RegistryOptions _options = new(ThemeName.DarkPlus);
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
            // Longest suffix first, so "x.d.ts" can win over ".ts". A bare name such as "Dockerfile" counts too.
            for (var at = 0; at >= 0; at = name.IndexOf('.', at + 1))
            {
                var suffix = name[at..];
                if (_options.GetLanguageByExtension(at == 0 && suffix[0] != '.' ? "." + suffix.ToLowerInvariant() : suffix) is not { } language) continue;
                if (_registry.LoadGrammar(_options.GetScopeByLanguageId(language.Id)) is { } grammar)
                    return (grammar, language.Aliases is [var alias, ..] ? alias : language.Id, this);
            }
        }
        return null;
    }

    /// <summary>Decodes TextMate's packed token attributes into a style without a background.</summary>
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

/// <summary>Colors the lines of one buffer. Runs on the UI thread in small slices.</summary>
/// <remarks>
/// A grammar needs the state left by every earlier line. States are kept per line, colors only for lines on screen.
/// After an edit, tokenizing stops as soon as a line ends in the same state as before.
/// </remarks>
sealed class Highlighter
{
    const int MaxLineLength = 5000;
    const int GuessLines = 200;

    readonly TextBuffer _buffer;
    readonly List<IStateStack?> _states = [];
    readonly Dictionary<int, StyledSpan[]> _spans = [];
    IGrammar? _grammar;
    Languages? _languages;
    int _valid;

    /// <summary>Lines from here on kept states that are right again once a recomputed line matches its old state.</summary>
    int _reusable = int.MaxValue;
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
        (_valid, _oldValid, _reusable) = (0, 0, int.MaxValue);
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
        _reusable = _reusable == int.MaxValue ? change.NewEnd.Line : Math.Max(_reusable > last ? _reusable + change.LineDelta : 0, change.NewEnd.Line);
        _valid = Math.Min(_valid, first);
        // Colors below an edit usually survive it, but they may sit on other lines now.
        if (change.LineDelta != 0) _spans.Clear();
        else for (var i = first; i <= change.NewEnd.Line; i++) _spans.Remove(i);
    }

    /// <summary>Continues tokenizing for a few milliseconds. Returns true when there is more to do.</summary>
    public bool Advance(TimeSpan budget)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!IsComplete)
        {
            Step(_valid);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start) > budget) break;
        }
        // The regex engine holds native memory until its small managed objects are collected. The collector does not
        // see that memory, so a large file would otherwise grow the process by 100 MB.
        GC.Collect(0);
        return !IsComplete;
    }

    public ReadOnlySpan<StyledSpan> SpansOf(int line)
    {
        if (_grammar is null || line >= _buffer.LineCount) return [];
        if (_valid < line && line - _valid <= GuessLines) while (_valid < line) Step(_valid);
        if (_spans.TryGetValue(line, out var spans)) return spans;
        if (_spans.Count > 1000) _spans.Clear();

        IStateStack? state = null;
        if (line <= _valid) state = line == 0 ? null : _states[line - 1];
        else
        {
            // Far below the known part: guess from nearby lines until the background work arrives.
            for (var i = Math.Max(0, line - 50); i < line; i++) state = Tokenize(i, state).RuleStack;
        }
        var result = Tokenize(line, state);
        spans = ToSpans(result, _buffer[line].Length);
        // A guess is not kept: it must be redone once the real state is known.
        if (line <= _valid) _spans[line] = spans;
        return spans;
    }

    void Step(int line)
    {
        var end = Tokenize(line, line == 0 ? null : _states[line - 1]).RuleStack;
        while (_states.Count <= line) _states.Add(null);
        var same = line >= _reusable && _states[line] is { } old && old.Equals(end);
        if (!same) _spans.Remove(line + 1);
        _states[line] = end;
        _valid = line + 1;
        if (!same) return;
        _valid = Math.Max(_valid, Math.Min(_oldValid, _states.Count));
        (_oldValid, _reusable) = (0, int.MaxValue);
    }

    ITokenizeLineResult2 Tokenize(int line, IStateStack? state)
    {
        var text = _buffer[line];
        return _grammar!.TokenizeLine2(text.Length > MaxLineLength ? text[..MaxLineLength] : text, state, TimeSpan.FromMilliseconds(200));
    }

    StyledSpan[] ToSpans(ITokenizeLineResult2 result, int length)
    {
        var tokens = result.Tokens;
        var spans = new List<StyledSpan>(tokens.Length / 2);
        for (var i = 0; i < tokens.Length; i += 2)
        {
            var end = i + 2 < tokens.Length ? tokens[i + 2] : length;
            var style = _languages!.StyleOf(tokens[i + 1]);
            if (end > tokens[i] && style != Style.None) spans.Add(new StyledSpan(tokens[i], Math.Min(end, length), style));
        }
        return [.. spans];
    }
}
