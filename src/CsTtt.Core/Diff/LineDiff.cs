using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CsTtt.Diff;

/// <summary>A run of old lines that was replaced by a run of new lines. Either count can be 0.</summary>
public readonly record struct Hunk(int OldStart, int OldCount, int NewStart, int NewCount)
{
    public int OldEnd => OldStart + OldCount;
    public int NewEnd => NewStart + NewCount;
}

public static class LineDiff
{
    const int MaxEditsBetweenAnchors = 800;

    /// <summary>Finds what changed, as hunks in ascending order with at least one common line between them.</summary>
    public static List<Hunk> Compute(IReadOnlyList<string> old, IReadOnlyList<string> @new)
    {
        var prefix = 0;
        var minLen = Math.Min(old.Count, @new.Count);
        while (prefix < minLen && string.Equals(old[prefix], @new[prefix], StringComparison.Ordinal)) prefix++;
        var oldEnd = old.Count;
        var newEnd = @new.Count;
        while (oldEnd > prefix && newEnd > prefix && string.Equals(old[oldEnd - 1], @new[newEnd - 1], StringComparison.Ordinal))
        {
            oldEnd--;
            newEnd--;
        }
        if (prefix == oldEnd && prefix == newEnd) return [];
        if (prefix == oldEnd || prefix == newEnd) return [new Hunk(prefix, oldEnd - prefix, prefix, newEnd - prefix)];

        var oldMidLen = oldEnd - prefix;
        var newMidLen = newEnd - prefix;
        var ids = new Dictionary<string, int>(oldMidLen + 16, StringComparer.Ordinal);
        var a = ArrayPool<int>.Shared.Rent(oldMidLen);
        var b = ArrayPool<int>.Shared.Rent(newMidLen);
        try
        {
            for (var i = 0; i < oldMidLen; i++)
            {
                ref var id = ref CollectionsMarshal.GetValueRefOrAddDefault(ids, old[prefix + i], out var exists);
                if (!exists) id = ids.Count - 1;
                a[i] = id;
            }
            for (var i = 0; i < newMidLen; i++)
            {
                ref var id = ref CollectionsMarshal.GetValueRefOrAddDefault(ids, @new[prefix + i], out var exists);
                if (!exists) id = ids.Count - 1;
                b[i] = id;
            }

            var hunks = new List<Hunk>();
            Split(a, b, 0, oldMidLen, 0, newMidLen, hunks);
            if (prefix > 0)
            {
                for (var i = 0; i < hunks.Count; i++)
                    hunks[i] = hunks[i] with { OldStart = hunks[i].OldStart + prefix, NewStart = hunks[i].NewStart + prefix };
            }
            MoveToLastEqualLine(hunks, old, @new);
            return hunks;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(a);
            ArrayPool<int>.Shared.Return(b);
        }
    }

    static void MoveToLastEqualLine(List<Hunk> hunks, IReadOnlyList<string> old, IReadOnlyList<string> @new)
    {
        for (var i = hunks.Count - 1; i >= 0; i--)
        {
            var hunk = hunks[i];
            if (hunk.OldCount > 0 && hunk.NewCount > 0) continue;
            var (lines, start, end) = hunk.OldCount > 0 ? (old, hunk.OldStart, hunk.OldEnd) : (@new, hunk.NewStart, hunk.NewEnd);
            Hunk? next = i + 1 < hunks.Count ? hunks[i + 1] : null;
            var (by, room) = (0, (next?.OldStart ?? old.Count) - hunk.OldEnd);
            while (by < room && string.Equals(lines[start + by], lines[end + by], StringComparison.Ordinal)) by++;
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
        var lenA = aEnd - aStart;
        var lenB = bEnd - bStart;
        var maxUnique = Math.Min(lenA, lenB);

        var minId = a[aStart];
        var maxId = minId;
        for (var i = aStart + 1; i < aEnd; i++)
        {
            var v = a[i];
            if (v < minId) minId = v;
            else if (v > maxId) maxId = v;
        }
        for (var j = bStart; j < bEnd; j++)
        {
            var v = b[j];
            if (v < minId) minId = v;
            else if (v > maxId) maxId = v;
        }

        var uniqueX = ArrayPool<int>.Shared.Rent(maxUnique);
        var uniqueY = ArrayPool<int>.Shared.Rent(maxUnique);
        try
        {
            var uniqueCount = 0;
            var spanLong = (long)maxId - minId + 1;
            if (minId >= 0 && spanLong <= Math.Max(1024L, ((long)lenA + lenB) * 4) && spanLong <= Array.MaxLength)
            {
                var span = (int)spanLong;
                var countA = ArrayPool<int>.Shared.Rent(span);
                var countB = ArrayPool<int>.Shared.Rent(span);
                var posB = ArrayPool<int>.Shared.Rent(span);
                try
                {
                    Array.Clear(countA, 0, span);
                    Array.Clear(countB, 0, span);
                    for (var i = aStart; i < aEnd; i++) countA[a[i] - minId]++;
                    for (var j = bStart; j < bEnd; j++)
                    {
                        var idx = b[j] - minId;
                        if (countA[idx] == 1)
                        {
                            countB[idx]++;
                            posB[idx] = j;
                        }
                    }
                    for (var i = aStart; i < aEnd; i++)
                    {
                        var idx = a[i] - minId;
                        if (countA[idx] == 1 && countB[idx] == 1)
                        {
                            uniqueX[uniqueCount] = i;
                            uniqueY[uniqueCount] = posB[idx];
                            uniqueCount++;
                        }
                    }
                }
                finally
                {
                    ArrayPool<int>.Shared.Return(countA);
                    ArrayPool<int>.Shared.Return(countB);
                    ArrayPool<int>.Shared.Return(posB);
                }
            }
            else
            {
                var seen = new Dictionary<int, (int CountA, int CountB, int Y)>(lenA);
                for (var i = aStart; i < aEnd; i++)
                {
                    ref var entry = ref CollectionsMarshal.GetValueRefOrAddDefault(seen, a[i], out _);
                    entry.CountA++;
                }
                for (var j = bStart; j < bEnd; j++)
                {
                    ref var entry = ref CollectionsMarshal.GetValueRefOrNullRef(seen, b[j]);
                    if (!Unsafe.IsNullRef(ref entry) && entry.CountA == 1)
                    {
                        entry.CountB++;
                        entry.Y = j;
                    }
                }
                for (var i = aStart; i < aEnd; i++)
                {
                    if (seen.TryGetValue(a[i], out var s) && s is { CountA: 1, CountB: 1 })
                    {
                        uniqueX[uniqueCount] = i;
                        uniqueY[uniqueCount] = s.Y;
                        uniqueCount++;
                    }
                }
            }

            if (uniqueCount == 0) return [];

            var tails = ArrayPool<int>.Shared.Rent(uniqueCount);
            var previous = ArrayPool<int>.Shared.Rent(uniqueCount);
            try
            {
                var tailsCount = 0;
                for (var i = 0; i < uniqueCount; i++)
                {
                    var y = uniqueY[i];
                    var (low, high) = (0, tailsCount);
                    while (low < high)
                    {
                        var middle = low + ((high - low) >> 1);
                        if (uniqueY[tails[middle]] < y) low = middle + 1; else high = middle;
                    }
                    previous[i] = low > 0 ? tails[low - 1] : -1;
                    tails[low] = i;
                    if (low == tailsCount) tailsCount++;
                }

                var result = new List<(int X, int Y)>(tailsCount);
                for (var at = tails[tailsCount - 1]; at >= 0; at = previous[at])
                    result.Add((uniqueX[at], uniqueY[at]));
                result.Reverse();
                return result;
            }
            finally
            {
                ArrayPool<int>.Shared.Return(tails);
                ArrayPool<int>.Shared.Return(previous);
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(uniqueX);
            ArrayPool<int>.Shared.Return(uniqueY);
        }
    }

    static void Myers(int[] a, int[] b, int aStart, int aEnd, int bStart, int bEnd, List<Hunk> hunks)
    {
        var (n, m) = (aEnd - aStart, bEnd - bStart);
        var max = Math.Min(n + m, MaxEditsBetweenAnchors);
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
