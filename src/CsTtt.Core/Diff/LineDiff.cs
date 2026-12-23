namespace CsTtt.Diff;

/// <summary>A run of old lines that was replaced by a run of new lines. Either count can be 0.</summary>
public readonly record struct Hunk(int OldStart, int OldCount, int NewStart, int NewCount)
{
    public int OldEnd => OldStart + OldCount;
    public int NewEnd => NewStart + NewCount;
}

public static class LineDiff
{
    /// <summary>Beyond this many edits between two anchors, the part is reported as one hunk instead of being refined.</summary>
    const int MaxEdits = 800;

    /// <summary>Finds what changed, as hunks in ascending order with at least one common line between them.</summary>
    public static List<Hunk> Compute(IReadOnlyList<string> old, IReadOnlyList<string> @new)
    {
        // Equal lines get equal numbers, so the rest compares integers.
        var ids = new Dictionary<string, int>(old.Count + 16, StringComparer.Ordinal);
        int[] Number(IReadOnlyList<string> lines)
        {
            var numbers = new int[lines.Count];
            for (var i = 0; i < numbers.Length; i++)
            {
                if (!ids.TryGetValue(lines[i], out var id)) ids.Add(lines[i], id = ids.Count);
                numbers[i] = id;
            }
            return numbers;
        }
        var (a, b) = (Number(old), Number(@new));
        var hunks = Compute(a, b);
        Slide(hunks, a, b);
        return hunks;
    }

    /// <summary>
    /// Which of several equal neighbors was added or removed is a guess. Always taking the last one shows the same edit at the
    /// same place in every comparison. Otherwise, a merge would remove two lines when both sides removed one of "x x x".
    /// </summary>
    static void Slide(List<Hunk> hunks, int[] old, int[] @new)
    {
        for (var i = hunks.Count - 1; i >= 0; i--)
        {
            var hunk = hunks[i];
            if (hunk.OldCount > 0 && hunk.NewCount > 0) continue;
            var (lines, start, end) = hunk.OldCount > 0 ? (old, hunk.OldStart, hunk.OldEnd) : (@new, hunk.NewStart, hunk.NewEnd);
            Hunk? next = i + 1 < hunks.Count ? hunks[i + 1] : null;
            var (by, room) = (0, (next?.OldStart ?? old.Length) - hunk.OldEnd);
            while (by < room && lines[start + by] == lines[end + by]) by++;
            hunks[i] = hunk with { OldStart = hunk.OldStart + by, NewStart = hunk.NewStart + by };
            if (by < room || next is null) continue;
            hunks[i] = hunks[i] with { OldCount = hunk.OldCount + next.Value.OldCount, NewCount = hunk.NewCount + next.Value.NewCount };
            hunks.RemoveAt(i + 1);
            i++;
        }
    }

    /// <summary>The same for any sequence whose equal items have equal numbers, such as the words of a line.</summary>
    public static List<Hunk> Compute(int[] old, int[] @new)
    {
        var hunks = new List<Hunk>();
        Split(old, @new, 0, old.Length, 0, @new.Length, hunks);
        return hunks;
    }

    static void Split(int[] a, int[] b, int aStart, int aEnd, int bStart, int bEnd, List<Hunk> hunks)
    {
        while (aStart < aEnd && bStart < bEnd && a[aStart] == b[bStart]) { aStart++; bStart++; }
        while (aStart < aEnd && bStart < bEnd && a[aEnd - 1] == b[bEnd - 1]) { aEnd--; bEnd--; }
        if (aStart == aEnd && bStart == bEnd) return;
        if (aStart == aEnd || bStart == bEnd) { Add(hunks, new(aStart, aEnd - aStart, bStart, bEnd - bStart)); return; }

        // Lines that occur once on both sides are reliable anchors. They keep the work small on large files.
        var anchors = Anchors(a, b, aStart, aEnd, bStart, bEnd);
        if (anchors.Count == 0) { Myers(a, b, aStart, aEnd, bStart, bEnd, hunks); return; }
        foreach (var (x, y) in anchors)
        {
            Split(a, b, aStart, x, bStart, y, hunks);
            (aStart, bStart) = (x + 1, y + 1);
        }
        Split(a, b, aStart, aEnd, bStart, bEnd, hunks);
    }

    static List<(int X, int Y)> Anchors(int[] a, int[] b, int aStart, int aEnd, int bStart, int bEnd)
    {
        var seen = new Dictionary<int, (int CountA, int X, int CountB, int Y)>();
        for (var i = aStart; i < aEnd; i++) seen[a[i]] = seen.TryGetValue(a[i], out var s) ? s with { CountA = s.CountA + 1 } : (1, i, 0, 0);
        for (var j = bStart; j < bEnd; j++) if (seen.TryGetValue(b[j], out var s)) seen[b[j]] = s with { CountB = s.CountB + 1, Y = j };
        var unique = seen.Values.Where(s => s is { CountA: 1, CountB: 1 }).OrderBy(s => s.X).ToArray();
        if (unique.Length == 0) return [];

        // Longest run of anchors in the same order on both sides.
        var tails = new List<int>();
        var previous = new int[unique.Length];
        for (var i = 0; i < unique.Length; i++)
        {
            var (low, high) = (0, tails.Count);
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (unique[tails[middle]].Y < unique[i].Y) low = middle + 1; else high = middle;
            }
            previous[i] = low > 0 ? tails[low - 1] : -1;
            if (low == tails.Count) tails.Add(i); else tails[low] = i;
        }
        var result = new List<(int, int)>();
        for (var at = tails[^1]; at >= 0; at = previous[at]) result.Add((unique[at].X, unique[at].Y));
        result.Reverse();
        return result;
    }

    static void Myers(int[] a, int[] b, int aStart, int aEnd, int bStart, int bEnd, List<Hunk> hunks)
    {
        var (n, m) = (aEnd - aStart, bEnd - bStart);
        var max = Math.Min(n + m, MaxEdits);
        var reach = new int[2 * max + 3];
        var history = new List<int[]>();
        for (var d = 0; d <= max; d++)
        {
            for (var k = -d; k <= d; k += 2)
            {
                var x = k == -d || k != d && reach[max + k] < reach[max + k + 2] ? reach[max + k + 2] : reach[max + k] + 1;
                while (x < n && x - k < m && a[aStart + x] == b[bStart + x - k]) x++;
                reach[max + 1 + k] = x;
                if (x < n || x - k < m) continue;
                history.Add(reach[(max + 1 - d)..(max + 2 + d)]);
                Backtrack(history, n, m, aStart, bStart, hunks);
                return;
            }
            history.Add(reach[(max + 1 - d)..(max + 2 + d)]);
        }
        Add(hunks, new(aStart, n, bStart, m));
    }

    static void Backtrack(List<int[]> history, int n, int m, int aStart, int bStart, List<Hunk> hunks)
    {
        var found = new List<Hunk>();
        var (x, y) = (n, m);
        for (var d = history.Count - 1; d > 0; d--)
        {
            var row = history[d - 1];
            int Reach(int k) => Math.Abs(k) > d - 1 ? -1 : row[k + d - 1];
            var k = x - y;
            var down = k == -d || k != d && Reach(k - 1) < Reach(k + 1);
            var fromX = down ? Reach(k + 1) : Reach(k - 1);
            var fromY = fromX - (down ? k + 1 : k - 1);
            found.Add(down ? new(aStart + fromX, 0, bStart + fromY, 1) : new(aStart + fromX, 1, bStart + fromY, 0));
            (x, y) = (fromX, fromY);
        }
        for (var i = found.Count - 1; i >= 0; i--) Add(hunks, found[i]);
    }

    static void Add(List<Hunk> hunks, Hunk hunk)
    {
        if (hunks.Count > 0 && hunks[^1] is var last && last.OldEnd == hunk.OldStart && last.NewEnd == hunk.NewStart)
            hunks[^1] = new(last.OldStart, last.OldCount + hunk.OldCount, last.NewStart, last.NewCount + hunk.NewCount);
        else hunks.Add(hunk);
    }
}
