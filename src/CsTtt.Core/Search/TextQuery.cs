using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using CsTtt.Text;

namespace CsTtt.Search;

public sealed partial record TextQuery(string Pattern, bool MatchCase = false, bool IsRegex = false)
{
    /// <summary>The query for text in an encoding. Shift_JIS has one code for 〜 and ～, so in such a file either finds the other.</summary>
    public TextQuery For(TextEncoding encoding) => encoding == TextEncoding.ShiftJis ? this with { Pattern = ShiftJis.AsStored(Pattern) } : this;

    public (TextMatcher? Matcher, string? Error) Compile(TextEncoding encoding = TextEncoding.Utf8)
    {
        if (Pattern.Length == 0) return (null, null);
        try { return (new TextMatcher(For(encoding), encoding), null); }
        catch (ArgumentException e) { return (null, e.Message); }
    }

    /// <summary>A replacement in the way that ripgrep reads it. It would drop $HOME, as there is no group of that name, and take "$1a" for a group named "1a".</summary>
    internal string ForRipgrep(string template)
    {
        Regex? regex = null;
        try { regex = new Regex(Pattern.Replace("(?P<", "(?<")); }
        catch (ArgumentException) { /* Only ripgrep knows this syntax. Every reference may be right then. */ }
        return Dollar().Replace(template, m => m.Value == "$$" ? "$$" : m.Groups["group"] is { Success: true, Value: var group } && (regex is null || GroupOf(regex, group) is not null) ? $"${{{group}}}" : "$" + m.Value);
    }

    /// <summary>The number of a group by its number or name, or null when the pattern has none.</summary>
    internal static int? GroupOf(Regex regex, string reference)
    {
        var number = int.TryParse(reference, out var given) ? given : regex.GroupNumberFromName(reference);
        return regex.GetGroupNumbers().Contains(number) ? number : null;
    }

    [GeneratedRegex(@"\$(\$|(?<group>\d+)|\{(?<group>\w+)\}|)")]
    private static partial Regex Dollar();
}

/// <summary>Finds a query in single lines of text.</summary>
/// <remarks>
/// .NET matches UTF-16 units, so "." would take half of 𠮟 or of an emoji. For regular expressions one unit stands in for each such
/// character, in the pattern and in the text. The stand-ins are lone surrogates, which no text contains, and keep the order of the
/// characters in the pattern, so that ranges such as [𠀀-𪛖] work as well.
/// </remarks>
public sealed partial class TextMatcher
{
    const int StandIns = 0xE000 - 0xD800;
    const int MaxOwnStandIns = 500;
    static readonly TimeSpan LongestSearch = TimeSpan.FromSeconds(1);

    readonly TextEncoding _encoding;
    readonly bool _isRegex;
    readonly string _pattern;
    readonly StringComparison _comparison;
    readonly int[] _inPattern;
    readonly Regex? _regex;

    /// <exception cref="ArgumentException">The pattern is not a regular expression.</exception>
    internal TextMatcher(TextQuery query, TextEncoding encoding)
    {
        _encoding = encoding;
        _isRegex = query.IsRegex;
        _pattern = query.Pattern;
        _comparison = query.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        _inPattern = _isRegex ? [.. query.Pattern.EnumerateRunes().Where(r => !r.IsBmp).Select(r => r.Value).Distinct().Order()] : [];
        if (_inPattern.Length > MaxOwnStandIns) throw new ArgumentException("The pattern is too long.");
        _regex = _isRegex ? new Regex(OneUnitEach(query.Pattern), RegexOptions.CultureInvariant | (query.MatchCase ? 0 : RegexOptions.IgnoreCase), LongestSearch) : null;
    }

    string Searched(string line) => OneUnitEach(_encoding == TextEncoding.ShiftJis ? ShiftJis.AsStored(line) : line);

    string OneUnitEach(string text)
    {
        if (!_isRegex || !text.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF')) return text;
        var result = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes()) result.Append(rune.IsBmp ? (char)rune.Value : StandInFor(rune.Value));
        return result.ToString();
    }

    char StandInFor(int character)
    {
        var shared = StandIns / (_inPattern.Length + 1) - 1;
        var at = Array.BinarySearch(_inPattern, character);
        return (char)(0xD800 + (at >= 0 ? at * (shared + 1) + shared : ~at * (shared + 1) + character % shared));
    }

    /// <summary>Where an index into the searched text lies in the original, in which each stand-in takes two units.</summary>
    static int ColumnOf(string searched, int index)
    {
        var column = index;
        foreach (var c in searched.AsSpan(0, index)) if (char.IsSurrogate(c)) column++;
        return column;
    }

    /// <summary>Finds matches line by line, up to <paramref name="limit"/>. Null when the search takes too long.</summary>
    public List<TextSpan>? FindAll(IReadOnlyList<string> lines, int limit = 100_000)
    {
        var (found, started) = (new List<TextSpan>(), Stopwatch.GetTimestamp());
        if (!_isRegex)
        {
            var pattern = _pattern.AsSpan();
            var comparison = _comparison;
            var isShiftJis = _encoding == TextEncoding.ShiftJis;
            for (var i = 0; i < lines.Count && found.Count < limit; i++)
            {
                if ((i & 255) == 0 && Stopwatch.GetElapsedTime(started) > LongestSearch) return null;
                var line = isShiftJis ? ShiftJis.AsStored(lines[i]) : lines[i];
                var span = line.AsSpan();
                var at = 0;
                while (at <= span.Length - pattern.Length)
                {
                    var offset = span[at..].IndexOf(pattern, comparison);
                    if (offset < 0) break;
                    var start = at + offset;
                    var end = start + pattern.Length;
                    found.Add(new(new(i, start), new(i, end)));
                    at = end;
                }
            }
            return found;
        }
        try
        {
            var regex = _regex!;
            for (var i = 0; i < lines.Count && found.Count < limit; i++)
            {
                if ((i & 255) == 0 && Stopwatch.GetElapsedTime(started) > LongestSearch) return null;
                var searched = Searched(lines[i]);
                var isSame = ReferenceEquals(searched, lines[i]);
                foreach (var match in regex.EnumerateMatches(searched))
                {
                    if (match.Length == 0) continue;
                    var (start, end) = (match.Index, match.Index + match.Length);
                    found.Add(new(new(i, isSame ? start : ColumnOf(searched, start)), new(i, isSame ? end : ColumnOf(searched, end))));
                }
            }
            return found;
        }
        catch (RegexMatchTimeoutException) { return null; }
    }

    /// <summary>Every match in a line with the text that replaces it. "$1" and friends work only for regular expressions.</summary>
    /// <exception cref="RegexMatchTimeoutException">The search takes too long.</exception>
    public IEnumerable<(int Start, int End, string Text)> Replacements(string line, string template)
    {
        if (!_isRegex)
        {
            var searchedLine = _encoding == TextEncoding.ShiftJis ? ShiftJis.AsStored(line) : line;
            var at = 0;
            while (at <= searchedLine.Length - _pattern.Length)
            {
                var offset = searchedLine.AsSpan(at).IndexOf(_pattern.AsSpan(), _comparison);
                if (offset < 0) yield break;
                var start = at + offset;
                var end = start + _pattern.Length;
                yield return (start, end, template);
                at = end;
            }
            yield break;
        }
        var searched = Searched(line);
        var isSame = ReferenceEquals(searched, line);
        foreach (var match in _regex!.Matches(searched).Where(m => m.Length > 0))
            yield return (Column(match.Index), Column(match.Index + match.Length), GroupReference().Replace(template, m => Expand(match, m.Value)));

        int Column(int index) => isSame ? index : ColumnOf(searched, index);

        string Expand(Match match, string reference)
        {
            if (reference == "$$") return "$";
            if (TextQuery.GroupOf(_regex!, reference.Trim('$', '{', '}')) is not { } number) return reference;
            var group = match.Groups[number];
            return group.Success ? line[Column(group.Index)..Column(group.Index + group.Length)] : "";
        }
    }

    [GeneratedRegex(@"\$\$|\$\d+|\$\{\w+\}")]
    private static partial Regex GroupReference();

    /// <summary>Replaces every match as one undo step.</summary>
    /// <returns>How many there were, or null when the search takes too long. Then nothing changed.</returns>
    public int? ReplaceAll(TextBuffer buffer, string template)
    {
        var (count, changed, started) = (0, new List<(int Line, string Text)>(), Stopwatch.GetTimestamp());
        StringBuilder? text = null;
        if (!_isRegex)
        {
            var pattern = _pattern.AsSpan();
            var comparison = _comparison;
            var isShiftJis = _encoding == TextEncoding.ShiftJis;
            for (var i = buffer.LineCount - 1; i >= 0; i--)
            {
                if (((buffer.LineCount - 1 - i) & 255) == 0 && Stopwatch.GetElapsedTime(started) > LongestSearch) return null;
                var original = buffer[i];
                var searched = isShiftJis ? ShiftJis.AsStored(original) : original;
                var span = searched.AsSpan();
                var at = 0;
                var offset = span.IndexOf(pattern, comparison);
                if (offset < 0) continue;
                (text ??= new StringBuilder(original.Length)).Clear();
                while (offset >= 0)
                {
                    var start = at + offset;
                    text.Append(original, at, start - at).Append(template);
                    at = start + pattern.Length;
                    count++;
                    offset = at <= span.Length - pattern.Length ? span[at..].IndexOf(pattern, comparison) : -1;
                }
                changed.Add((i, text.Append(original, at, original.Length - at).ToString()));
            }
        }
        else
        {
            try
            {
                for (var i = buffer.LineCount - 1; i >= 0; i--)
                {
                    if (((buffer.LineCount - 1 - i) & 255) == 0 && Stopwatch.GetElapsedTime(started) > LongestSearch) return null;
                    var original = buffer[i];
                    var at = 0;
                    foreach (var (start, end, replacement) in Replacements(original, template))
                    {
                        if (at == 0) (text ??= new StringBuilder(original.Length)).Clear();
                        text!.Append(original, at, start - at).Append(replacement);
                        at = end;
                        count++;
                    }
                    if (at > 0) changed.Add((i, text!.Append(original, at, original.Length - at).ToString()));
                }
            }
            catch (RegexMatchTimeoutException) { return null; }
        }
        buffer.Edit(buffer.End, () =>
        {
            foreach (var (line, lineText) in changed) buffer.Replace(new TextSpan(new(line, 0), new(line, buffer[line].Length)), lineText);
        });
        return count;
    }
}
