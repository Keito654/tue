using System.Text.RegularExpressions;
using CsTtt.Text;

namespace CsTtt.Search;

/// <summary>What to look for. Shared by find in file and workspace search.</summary>
public sealed record TextQuery(string Pattern, bool MatchCase = false, bool IsRegex = false)
{
    /// <summary>Builds the matcher, or returns the reason why the pattern is not valid.</summary>
    public (Regex? Regex, string? Error) Compile()
    {
        if (Pattern.Length == 0) return (null, null);
        var options = RegexOptions.CultureInvariant | (MatchCase ? 0 : RegexOptions.IgnoreCase);
        try { return (new Regex(IsRegex ? Pattern : Regex.Escape(Pattern), options, TimeSpan.FromSeconds(1)), null); }
        catch (ArgumentException e) { return (null, e.Message); }
    }

    /// <summary>The text that replaces one match. "$1" and friends work only for regular expressions.</summary>
    public string Replacement(Match match, string template) => IsRegex ? match.Result(template) : template;

    /// <summary>Finds matches line by line, up to <paramref name="limit"/>.</summary>
    public static List<TextSpan> FindAll(Regex regex, IReadOnlyList<string> lines, int limit = 100_000)
    {
        var found = new List<TextSpan>();
        for (var i = 0; i < lines.Count && found.Count < limit; i++)
            foreach (var match in regex.EnumerateMatches(lines[i]))
                if (match.Length > 0) found.Add(new(new(i, match.Index), new(i, match.Index + match.Length)));
        return found;
    }

    /// <summary>Replaces every match as one undo step and returns how many there were.</summary>
    public int ReplaceAll(Regex regex, TextBuffer buffer, string template)
    {
        var count = 0;
        buffer.Edit(buffer.End, () =>
        {
            for (var i = buffer.LineCount - 1; i >= 0; i--)
            {
                var line = buffer[i];
                var replaced = regex.Replace(line, m => { if (m.Length == 0) return ""; count++; return Replacement(m, template); });
                if (replaced != line) buffer.Replace(new TextSpan(new(i, 0), new(i, line.Length)), replaced);
            }
        });
        return count;
    }
}
