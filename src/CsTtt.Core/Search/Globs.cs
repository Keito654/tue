namespace CsTtt.Search;

static class Globs
{
    /// <summary>Splits "*.cs, src/**" at the commas. Commas in {a,b} and [a,b] belong to the glob.</summary>
    public static List<string> Split(string text)
    {
        var globs = new List<string>();
        var (depth, start) = (0, 0);
        for (var i = 0; i <= text.Length; i++)
        {
            switch (i == text.Length ? '\0' : text[i])
            {
                case '\\' when Path.DirectorySeparatorChar != '\\': i++; break;
                // A "]" right after the opening bracket, or after its "!" or "^", is a member of the class.
                case '[' when text.IndexOf(']', Math.Min(text.Length, i + (i + 1 < text.Length && text[i + 1] is '!' or '^' ? 3 : 2))) is > 0 and var close: i = close; break;
                case '{': depth++; break;
                case '}': depth = Math.Max(0, depth - 1); break;
                case ',' when depth == 0: Add(i); break;
            }
        }
        Add(text.Length);
        return globs;

        void Add(int end)
        {
            if (text[start..end].Trim() is { Length: > 0 } glob) globs.Add(glob);
            start = Math.Min(text.Length, end + 1);
        }
    }
}
