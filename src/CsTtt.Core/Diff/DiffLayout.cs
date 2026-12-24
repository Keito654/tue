using CsTtt.Text;

namespace CsTtt.Diff;

public readonly record struct DiffGap(int OldStart, int NewStart, int Count);

public static class DiffLayout
{
    const int Context = 3;

    /// <param name="opened">Ranges of old lines that the user asked to see.</param>
    public static List<DiffGap> Gaps(IReadOnlyList<Hunk> hunks, int oldLines, IReadOnlyList<(int Start, int End)> opened)
    {
        var gaps = new List<DiffGap>();
        (int Start, int End)[]? sortedOpened = null;
        if (opened.Count > 1)
        {
            sortedOpened = new (int Start, int End)[opened.Count];
            for (var j = 0; j < opened.Count; j++) sortedOpened[j] = opened[j];
            Array.Sort(sortedOpened, static (a, b) => a.Start.CompareTo(b.Start));
        }

        var (oldStart, newStart) = (0, 0);
        for (var i = 0; i <= hunks.Count; i++)
        {
            var end = i < hunks.Count ? hunks[i].OldStart - Context : oldLines;
            var at = oldStart + (i == 0 ? 0 : Context);
            if (opened.Count == 1)
            {
                var (start, stop) = opened[0];
                if (stop > at && start < end)
                {
                    Add(at, Math.Min(end, start));
                    at = Math.Max(at, stop);
                }
            }
            else if (sortedOpened is not null)
            {
                var initialAt = at;
                for (var j = 0; j < sortedOpened.Length; j++)
                {
                    var (start, stop) = sortedOpened[j];
                    if (start >= end) break;
                    if (stop > initialAt)
                    {
                        Add(at, Math.Min(end, start));
                        at = Math.Max(at, stop);
                    }
                }
            }
            Add(at, end);
            if (i < hunks.Count) (oldStart, newStart) = (hunks[i].OldEnd, hunks[i].NewEnd);
        }
        return gaps;

        void Add(int start, int end) { if (end - start > 1) gaps.Add(new(start, newStart + start - oldStart, end - start)); }
    }

    /// <summary>Rows for two views of equal height, so that matching lines are level.</summary>
    public static (RowMap Old, RowMap New) SideBySide(IReadOnlyList<Hunk> hunks, IReadOnlyList<DiffGap> gaps, int oldLines, int newLines)
    {
        var hidden = 0;
        for (var i = 0; i < gaps.Count; i++) hidden += gaps[i].Count - 1;
        var extraLeft = 0;
        var extraRight = 0;
        for (var i = 0; i < hunks.Count; i++)
        {
            var delta = hunks[i].NewCount - hunks[i].OldCount;
            if (delta > 0) extraLeft += delta;
            else if (delta < 0) extraRight -= delta;
        }
        var (left, right) = (new List<int>(Math.Max(16, oldLines - hidden + extraLeft)), new List<int>(Math.Max(16, newLines - hidden + extraRight)));
        Walk(hunks, gaps, oldLines,
            (old, @new) => { left.Add(old); right.Add(@new); },
            hunk =>
            {
                for (var i = 0; i < Math.Max(hunk.OldCount, hunk.NewCount); i++)
                {
                    left.Add(i < hunk.OldCount ? hunk.OldStart + i : RowMap.Filler);
                    right.Add(i < hunk.NewCount ? hunk.NewStart + i : RowMap.Filler);
                }
            });
        return (RowMap.From([.. left], oldLines), RowMap.From([.. right], newLines));
    }

    /// <summary>Rows for one view of the new text, with removed lines above the lines that replaced them.</summary>
    public static RowMap Unified(IReadOnlyList<Hunk> hunks, IReadOnlyList<DiffGap> gaps, int oldLines, int newLines)
    {
        var hidden = 0;
        for (var i = 0; i < gaps.Count; i++) hidden += gaps[i].Count - 1;
        var removed = 0;
        for (var i = 0; i < hunks.Count; i++) removed += hunks[i].OldCount;
        var rows = new List<int>(Math.Max(16, newLines - hidden + removed));
        Walk(hunks, gaps, oldLines,
            (_, @new) => rows.Add(@new),
            hunk =>
            {
                for (var i = 0; i < hunk.OldCount; i++) rows.Add(RowMap.Removed(hunk.OldStart + i));
                for (var i = 0; i < hunk.NewCount; i++) rows.Add(hunk.NewStart + i);
            });
        return RowMap.From([.. rows], newLines);
    }

    static void Walk(IReadOnlyList<Hunk> hunks, IReadOnlyList<DiffGap> gaps, int oldLines, Action<int, int> row, Action<Hunk> change)
    {
        var (old, shift, gap) = (0, 0, 0);
        for (var i = 0; i <= hunks.Count; i++)
        {
            for (var end = i < hunks.Count ? hunks[i].OldStart : oldLines; old < end; old++)
            {
                if (gap < gaps.Count && gaps[gap].OldStart == old)
                {
                    row(RowMap.Gap(gap), RowMap.Gap(gap));
                    old += gaps[gap++].Count - 1;
                }
                else row(old, old + shift);
            }
            if (i == hunks.Count) return;
            change(hunks[i]);
            (old, shift) = (hunks[i].OldEnd, hunks[i].NewEnd - hunks[i].OldEnd);
        }
    }
}
