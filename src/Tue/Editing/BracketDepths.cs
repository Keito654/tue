using System.Buffers;
using Tue.Text;

namespace Tue.Editing;

/// <summary>How deep every bracket of a text is nested. Comments and strings are told apart roughly and the same way for all languages, as in ttt.</summary>
sealed class BracketDepths(TextBuffer buffer)
{
    const int MaxLines = 10_000;
    static readonly SearchValues<char> Interesting = SearchValues.Create("()[]{}\"'`/");

    readonly List<(int Line, int Column, int Depth)> _brackets = [];
    int? _version;

    public ReadOnlySpan<(int Line, int Column, int Depth)> On(int line)
    {
        if (_version != buffer.Version) Read();
        var all = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_brackets);
        var start = FirstFrom(all, line);
        return all[start..(start + FirstFrom(all[start..], line + 1))];
    }

    static int FirstFrom(ReadOnlySpan<(int Line, int, int)> brackets, int line)
    {
        var (low, high) = (0, brackets.Length);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (brackets[middle].Line < line) low = middle + 1; else high = middle;
        }
        return low;
    }

    void Read()
    {
        _version = buffer.Version;
        _brackets.Clear();
        if (buffer.LineCount > MaxLines) return;
        var (depth, inComment, quote) = (0, false, '\0');
        for (var line = 0; line < buffer.LineCount; line++)
        {
            var text = buffer[line].AsSpan();
            for (var at = 0; at < text.Length;)
            {
                var rest = text[at..];
                if (inComment)
                {
                    if (rest.IndexOf("*/") is not (>= 0 and var end)) break;
                    (inComment, at) = (false, at + end + 2);
                }
                else if (quote != '\0')
                {
                    if (rest.IndexOfAny(quote, '\\') is not (>= 0 and var end)) break;
                    if (rest[end] == quote) quote = '\0';
                    else at++;
                    at += end + 1;
                }
                else
                {
                    if (rest.IndexOfAny(Interesting) is not (>= 0 and var next)) break;
                    at += next + 1;
                    if (rest[next] == '/')
                    {
                        if (rest[next..].StartsWith("//")) break;
                        if (rest[next..].StartsWith("/*")) (inComment, at) = (true, at + 1);
                    }
                    else if (rest[next] is '"' or '\'' or '`') quote = rest[next];
                    else if (rest[next] is '(' or '[' or '{') _brackets.Add((line, at - 1, depth++));
                    else _brackets.Add((line, at - 1, depth = Math.Max(0, depth - 1)));
                }
            }
            if (quote != '`') quote = '\0';
        }
    }
}
