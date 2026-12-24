namespace CsTtt.Text;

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

    /// <summary>Folds or unfolds the region at <paramref name="line"/>, or the innermost one around it.</summary>
    /// <returns>The first line of the region, or null when there is none.</returns>
    public int? Toggle(IReadOnlyList<string> lines, int line)
    {
        if (IsCollapsed(line)) { _collapsed.RemoveAt(IndexOf(line)); return line; }
        var start = line;
        if (!CanFold(lines, line))
        {
            var level = Indentation.Level(lines[line]);
            for (start = line - 1; start >= 0; start--)
                if (Indentation.Level(lines[start]) is >= 0 and var above && (level < 0 || above < level) && RegionEnd(lines, start) >= line) break;
        }
        if (start < 0 || RegionEnd(lines, start) is not { } end) return null;
        _collapsed.Insert(IndexOf(start), (start, end));
        return start;
    }

    public void CollapseAll(IReadOnlyList<string> lines)
    {
        _collapsed.Clear();
        var open = new Stack<(int Line, int Level)>();
        var last = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            var level = Indentation.Level(lines[i]);
            if (level < 0) continue;
            Close(level);
            open.Push((i, level));
            last = i;
        }
        Close(-1);
        _collapsed.Sort();

        void Close(int level)
        {
            while (open.TryPeek(out var top) && top.Level >= level && open.TryPop(out _))
                if (last > top.Line) _collapsed.Add((top.Line, last));
        }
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
