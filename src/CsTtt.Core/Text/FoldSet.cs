namespace CsTtt.Text;

/// <summary>Collapsed regions of one view. A region hides the lines after <c>Start</c> up to and including <c>End</c>.</summary>
/// <remarks>Regions follow indentation, as in ttt: a line owns the deeper-indented lines below it.</remarks>
public sealed class FoldSet
{
    readonly SortedDictionary<int, int> _collapsed = [];

    public bool IsEmpty => _collapsed.Count == 0;
    public bool IsCollapsed(int line) => _collapsed.ContainsKey(line);
    /// <summary>The last hidden line of the collapsed region starting at <paramref name="line"/>.</summary>
    public int? EndOf(int line) => _collapsed.TryGetValue(line, out var end) ? end : null;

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

    /// <summary>Whether a region starts here. Looks only at the next non-blank line, so it is cheap enough to call while drawing.</summary>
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
        if (_collapsed.Remove(line)) return line;
        var start = line;
        if (!CanFold(lines, line))
        {
            var level = Indentation.Level(lines[line]);
            for (start = line - 1; start >= 0; start--)
                if (Indentation.Level(lines[start]) is >= 0 and var above && (level < 0 || above < level) && RegionEnd(lines, start) >= line) break;
        }
        if (start < 0 || RegionEnd(lines, start) is not { } end) return null;
        _collapsed[start] = end;
        return start;
    }

    public void CollapseAll(IReadOnlyList<string> lines)
    {
        _collapsed.Clear();
        // One pass: each open line closes at the first line indented no deeper than it.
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

        void Close(int level)
        {
            while (open.TryPeek(out var top) && top.Level >= level && open.TryPop(out _))
                if (last > top.Line) _collapsed[top.Line] = last;
        }
    }

    public void ExpandAll() => _collapsed.Clear();

    /// <summary>Opens every region hiding <paramref name="line"/>. Returns true when something changed.</summary>
    public bool Reveal(int line)
    {
        var hiding = _collapsed.Where(r => r.Key < line && line <= r.Value).Select(r => r.Key).ToList();
        foreach (var start in hiding) _collapsed.Remove(start);
        return hiding.Count > 0;
    }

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

    /// <summary>Moves regions along with an edit and opens the ones the edit touched.</summary>
    public void Apply(TextChange change)
    {
        if (_collapsed.Count == 0) return;
        var moved = new List<(int, int)>();
        foreach (var (start, end) in _collapsed)
        {
            if (end < change.Old.Start.Line || start == change.Old.Start.Line && start == change.Old.End.Line && change.LineDelta == 0) moved.Add((start, end));
            else if (start >= change.Old.End.Line && change.Old.Start.Line != start) moved.Add((start + change.LineDelta, end + change.LineDelta));
        }
        _collapsed.Clear();
        foreach (var (start, end) in moved) _collapsed[start] = end;
    }
}
