namespace Tue.Text;

/// <summary>Collapsed regions of one view. A region hides the lines after <c>Start</c> up to and including <c>End</c>.</summary>
/// <remarks>Regions follow indentation, as in ttt: a line owns the deeper-indented lines below it.</remarks>
public sealed class FoldSet
{
    /// <summary>Ordered by the first line. A plain list, because a replacement in the whole file looks at every region for each edit.</summary>
    readonly List<(int Start, int End)> _collapsed = [];

    int IndexOf(int line)
    {
        var (low, high) = (0, _collapsed.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_collapsed[middle].Start < line) low = middle + 1; else high = middle;
        }
        return low;
    }

    public bool IsEmpty => _collapsed.Count == 0;
    public bool IsCollapsed(int line) => EndOf(line) is not null;
    public int? EndOf(int line) => IndexOf(line) is var at && at < _collapsed.Count && _collapsed[at].Start == line ? _collapsed[at].End : null;

    /// <summary>The last line of the region starting at <paramref name="start"/>, or null when nothing folds there.</summary>
    public static int? RegionEnd(IReadOnlyList<string> lines, int start)
    {
        var level = Indentation.Level(lines[start]);
        if (level < 0) return null;
        int? end = null;
        for (var i = start + 1; i < lines.Count; i++)
        {
            var next = Indentation.Level(lines[i]);
            if (next < 0) continue;
            if (next <= level) break;
            end = i;
        }
        return end;
    }

    public static bool CanFold(IReadOnlyList<string> lines, int start)
    {
        var level = Indentation.Level(lines[start]);
        if (level < 0) return false;
        for (var i = start + 1; i < lines.Count; i++)
            if (Indentation.Level(lines[i]) is >= 0 and var next) return next > level;
        return false;
    }

    /// <summary>The regions that <paramref name="line"/> starts or is in, from the innermost one outwards.</summary>
    static IEnumerable<(int Start, int End)> Around(IReadOnlyList<string> lines, int line)
    {
        if (RegionEnd(lines, line) is { } own) yield return (line, own);
        var level = Indentation.Level(lines[line]);
        for (var start = line - 1; start >= 0; start--)
        {
            if (Indentation.Level(lines[start]) is not (>= 0 and var above) || level >= 0 && above >= level) continue;
            level = above;
            if (RegionEnd(lines, start) is { } end && end >= line) yield return (start, end);
        }
    }

    /// <summary>Every region that starts between two lines, and how many are around each of them, counting itself.</summary>
    static List<(int Start, int End, int Depth)> Regions(IReadOnlyList<string> lines, int first, int last)
    {
        var regions = new List<(int Start, int End, int Depth)>();
        var open = new Stack<(int Line, int Level)>();
        var filled = -1;
        for (var i = first; i <= last; i++)
        {
            var level = Indentation.Level(lines[i]);
            if (level < 0) continue;
            Close(level);
            open.Push((i, level));
            filled = i;
        }
        Close(-1);
        regions.Sort();
        return regions;

        void Close(int level)
        {
            while (open.TryPeek(out var top) && top.Level >= level && open.TryPop(out _))
                if (filled > top.Line) regions.Add((top.Line, filled, open.Count + 1));
        }
    }

    void Set((int Start, int End) region, bool isCollapsed)
    {
        var at = IndexOf(region.Start);
        var was = at < _collapsed.Count && _collapsed[at].Start == region.Start;
        if (isCollapsed && !was) _collapsed.Insert(at, region);
        else if (!isCollapsed && was) _collapsed.RemoveAt(at);
    }

    void SetWithin(IReadOnlyList<string> lines, (int Start, int End) region, bool isCollapsed)
    {
        _collapsed.RemoveAll(r => r.Start >= region.Start && r.Start <= region.End);
        if (isCollapsed) _collapsed.InsertRange(IndexOf(region.Start), Regions(lines, region.Start, region.End).Select(r => (r.Start, r.End)));
    }

    /// <summary>Folds or unfolds the region at <paramref name="line"/>, or the innermost one around it.</summary>
    /// <param name="withInner">Whether the regions in it change with it.</param>
    /// <returns>The first line of the region, or null when there is none.</returns>
    public int? Toggle(IReadOnlyList<string> lines, int line, bool withInner = false)
    {
        foreach (var region in Around(lines, line))
        {
            if (withInner) SetWithin(lines, region, !IsCollapsed(region.Start)); else Set(region, !IsCollapsed(region.Start));
            return region.Start;
        }
        return null;
    }

    /// <summary>Folds the innermost region at <paramref name="line"/> that is not folded yet.</summary>
    public void Collapse(IReadOnlyList<string> lines, int line)
    {
        foreach (var region in Around(lines, line).Where(r => !IsCollapsed(r.Start)).Take(1)) Set(region, true);
    }

    public void Expand(IReadOnlyList<string> lines, int line)
    {
        foreach (var region in Around(lines, line).Take(1)) Set(region, false);
    }

    /// <summary>Folds or unfolds the innermost region at <paramref name="line"/> and all regions in it.</summary>
    public void SetWithInner(IReadOnlyList<string> lines, int line, bool isCollapsed)
    {
        foreach (var region in Around(lines, line).Take(1)) SetWithin(lines, region, isCollapsed);
    }

    /// <summary>Folds the regions that are at one depth, counted from 1, but none that has one of the lines in <paramref name="open"/>.</summary>
    public void CollapseDepth(IReadOnlyList<string> lines, int depth, IReadOnlyList<int> open)
    {
        foreach (var (start, end, own) in Regions(lines, 0, lines.Count - 1))
            if (own == depth && !open.Any(line => line >= start && line <= end)) Set((start, end), true);
    }

    public void CollapseAll(IReadOnlyList<string> lines)
    {
        _collapsed.Clear();
        _collapsed.AddRange(Regions(lines, 0, lines.Count - 1).Select(r => (r.Start, r.End)));
    }

    public void ExpandAll() => _collapsed.Clear();

    /// <summary>Opens every region hiding <paramref name="line"/>. Returns true when something changed.</summary>
    public bool Reveal(int line) => _collapsed.RemoveAll(r => r.Start < line && line <= r.End) > 0;

    /// <summary>The collapsed region hiding <paramref name="line"/>, outermost first.</summary>
    public (int Start, int End)? Hiding(int line)
    {
        foreach (var (start, end) in _collapsed)
        {
            if (start >= line) break;
            if (line <= end) return (start, end);
        }
        return null;
    }

    /// <summary>Moves regions along with an edit and opens the ones the edit touched. Returns true when anything changed.</summary>
    public bool Apply(TextChange change)
    {
        if (_collapsed.Count == 0) return false;
        var changed = false;
        var (first, last) = (change.Old.Start.Line, change.Old.End.Line);
        var isLastLineWhole = last > first && change.Old.End.Column == 0;
        var below = IndexOf(isLastLineWhole ? last : last + 1);
        if (change.LineDelta != 0 && below < _collapsed.Count)
        {
            for (var i = below; i < _collapsed.Count; i++) _collapsed[i] = (_collapsed[i].Start + change.LineDelta, _collapsed[i].End + change.LineDelta);
            changed = true;
        }
        var isWithinLine = first == last && change.LineDelta == 0;
        for (var i = below - 1; i >= 0; i--)
            if (_collapsed[i].End >= first && !(isWithinLine && _collapsed[i].Start == first))
            {
                _collapsed.RemoveAt(i);
                changed = true;
            }
        return changed;
    }
}
