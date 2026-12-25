namespace Tue.Search;

/// <summary>Finds files by a few characters of their path.</summary>
public static class PathSearch
{
    /// <summary>
    /// The best places first. As in ttt, characters in a row count more than scattered ones, and those in the name more than
    /// those in the folders. So "core" finds core/a.cs before completion_resolve.cs.
    /// </summary>
    readonly record struct Rank(int Tier, int Score, int Recency, string Path) : IComparable<Rank>
    {
        public int CompareTo(Rank other)
        {
            if (Tier != other.Tier) return Tier - other.Tier;
            if (Score != other.Score) return other.Score - Score;
            if (Recency != other.Recency) return Recency.CompareTo(other.Recency);
            return Path.Length != other.Path.Length ? Path.Length - other.Path.Length : string.CompareOrdinal(Path, other.Path);
        }
    }

    static readonly Comparer<Rank> WorstFirst = Comparer<Rank>.Create((a, b) => b.CompareTo(a));

    /// <summary>Where the paths are that hold every word of the query, the best one first.</summary>
    /// <param name="paths">With "/".</param>
    /// <param name="recent">How many of the first paths were used lately, the last one first. They win over others that match as well.</param>
    public static int[] Find(IReadOnlyList<string> paths, string query, int count, int recent = 0)
    {
        var words = query.ToLowerInvariant().Split([' ', '\u3000'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [.. Enumerable.Range(0, Math.Min(count, paths.Count))];
        var best = new PriorityQueue<int, Rank>(count + 1, WorstFirst);
        for (var i = 0; i < paths.Count; i++)
        {
            if (RankOf(paths[i], words) is not var (tier, score)) continue;
            var rank = new Rank(tier, score, i < recent ? i : int.MaxValue, paths[i]);
            if (best.Count < count) best.Enqueue(i, rank); else best.EnqueueDequeue(i, rank);
        }
        var found = new int[best.Count];
        for (var i = found.Length - 1; i >= 0; i--) found[i] = best.Dequeue();
        return found;
    }

    static (int Tier, int Score)? RankOf(string path, string[] words)
    {
        var name = path.AsSpan(path.LastIndexOf('/') + 1);
        var (worst, sum) = (0, 0);
        foreach (var word in words)
        {
            // Whatever the name matches, the whole path matches too, and most paths do not.
            if (!Holds(path, word)) return null;
            var (tier, score) = InARow(word, name) is { } a ? (0, a) : InARow(word, path) is { } b ? (1, b)
                : (Scattered(word, name, onlyStarts: true) ?? Scattered(word, name)) is { } c ? (2, c) : (3, Scattered(word, path) ?? 0);
            (worst, sum) = (Math.Max(worst, tier), sum + score);
        }
        return (worst, sum);
    }

    /// <summary>Whether the characters are there in this order. This runs for every path and every key, so it leaves out the score.</summary>
    static bool Holds(ReadOnlySpan<char> text, string word)
    {
        foreach (var c in word)
        {
            var at = text.IndexOfAny(c, char.ToUpperInvariant(c));
            if (at < 0) return false;
            text = text[(at + 1)..];
        }
        return true;
    }

    static int? InARow(ReadOnlySpan<char> word, ReadOnlySpan<char> text)
    {
        var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        if (at == 0) return at + word.Length == text.Length || text[word.Length] == '.' ? 150 : 100;
        return IsBetweenWords(text[at - 1]) ? 50 : 0;
    }

    /// <param name="onlyStarts">Whether every character has to begin a word, as those of "wbc" do in WorkbenchCommands.</param>
    static int? Scattered(ReadOnlySpan<char> word, ReadOnlySpan<char> text, bool onlyStarts = false)
    {
        var (found, score, last, row) = (0, 0, -1, 0);
        for (var i = 0; i < text.Length && found < word.Length; i++)
        {
            if (char.ToLowerInvariant(text[i]) != word[found]) continue;
            var isStart = i == 0 || IsBetweenWords(text[i - 1]) || (char.IsAsciiLetterUpper(text[i]) && !char.IsAsciiLetterUpper(text[i - 1]));
            if (onlyStarts && !isStart) continue;
            row = last == i - 1 ? row + 1 : 0;
            score += row * 8 + (i == 0 ? 20 : isStart ? 15 : 0);
            last = i;
            found++;
        }
        return found == word.Length ? score - text.Length / 4 : null;
    }

    static bool IsBetweenWords(char c) => c is ' ' or '/' or '_' or '-' or '.';
}
