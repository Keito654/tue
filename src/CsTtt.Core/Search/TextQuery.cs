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
    readonly int[] _inPattern;
    readonly Regex _regex;

    /// <exception cref="ArgumentException">The pattern is not a regular expression.</exception>
    internal TextMatcher(TextQuery query, TextEncoding encoding)
    {
        _encoding = encoding;
        _isRegex = query.IsRegex;
        _inPattern = _isRegex ? [.. query.Pattern.EnumerateRunes().Where(r => !r.IsBmp).Select(r => r.Value).Distinct().Order()] : [];
        if (_inPattern.Length > MaxOwnStandIns) throw new ArgumentException("The pattern is too long.");
        _regex = new Regex(_isRegex ? OneUnitEach(query.Pattern) : Regex.Escape(query.Pattern), RegexOptions.CultureInvariant | (query.MatchCase ? 0 : RegexOptions.IgnoreCase), LongestSearch);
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
        var (found, clock) = (new List<TextSpan>(), Stopwatch.StartNew());
        try
        {
            for (var i = 0; i < lines.Count && found.Count < limit; i++)
            {
                if (clock.Elapsed > LongestSearch) return null;
                var searched = Searched(lines[i]);
                var isSame = ReferenceEquals(searched, lines[i]);
                foreach (var match in _regex.EnumerateMatches(searched))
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
        var searched = Searched(line);
        var isSame = ReferenceEquals(searched, line);
        foreach (var match in _regex.Matches(searched).Where(m => m.Length > 0))
            yield return (Column(match.Index), Column(match.Index + match.Length), _isRegex ? GroupReference().Replace(template, m => Expand(match, m.Value)) : template);

        int Column(int index) => isSame ? index : ColumnOf(searched, index);

        string Expand(Match match, string reference)
        {
            if (reference == "$$") return "$";
            if (TextQuery.GroupOf(_regex, reference.Trim('$', '{', '}')) is not { } number) return reference;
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
        var (count, changed, clock) = (0, new List<(int Line, string Text)>(), Stopwatch.StartNew());
        try
        {
            for (var i = buffer.LineCount - 1; i >= 0; i--)
            {
                if (clock.Elapsed > LongestSearch) return null;
                var (text, at) = (new StringBuilder(), 0);
                foreach (var (start, end, replacement) in Replacements(buffer[i], template))
                {
                    text.Append(buffer[i], at, start - at).Append(replacement);
                    at = end;
                    count++;
                }
                if (at > 0) changed.Add((i, text.Append(buffer[i], at, buffer[i].Length - at).ToString()));
            }
        }
        catch (RegexMatchTimeoutException) { return null; }
        buffer.Edit(buffer.End, () =>
        {
            foreach (var (line, text) in changed) buffer.Replace(new TextSpan(new(line, 0), new(line, buffer[line].Length)), text);
        });
        return count;
    }
}
