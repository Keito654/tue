using CsTtt.Diff;

namespace CsTtt.Merge;

public readonly record struct LineRange(int Start, int End)
{
    public int Count => End - Start;
}

public enum MergeKind
{
    /// <summary>Both sides have the same lines.</summary>
    Same,
    /// <summary>Only the current side changed these lines.</summary>
    Current,
    /// <summary>Only the incoming side changed these lines.</summary>
    Incoming,
    /// <summary>The sides differ, but git or the user has already merged these lines.</summary>
    Merged,
    Conflict,
}

/// <summary>A run of lines of a merge. The runs of one merge cover each side completely and in order.</summary>
public readonly record struct MergeSegment(MergeKind Kind, LineRange Current, LineRange Incoming);

/// <summary>Combines two versions of a text that share an ancestor.</summary>
public static class ThreeWayMerge
{
    /// <summary>Conflicts with no more equal lines than this between them are shown as one, as git does.</summary>
    const int MaxLinesInside = 3;

    public static List<MergeSegment> Compute(IReadOnlyList<string> @base, IReadOnlyList<string> current, IReadOnlyList<string> incoming)
    {
        var (ours, theirs) = (LineDiff.Compute(@base, current), LineDiff.Compute(@base, incoming));
        var segments = new List<MergeSegment>();
        var (i, j, inCurrent, inIncoming, inBase) = (0, 0, 0, 0, 0);
        while (i < ours.Count || j < theirs.Count)
        {
            // Changes that overlap or touch in the base belong together.
            var (i0, j0) = (i, j);
            var start = Math.Min(i < ours.Count ? ours[i].OldStart : int.MaxValue, j < theirs.Count ? theirs[j].OldStart : int.MaxValue);
            var end = start;
            while (true)
            {
                if (i < ours.Count && ours[i].OldStart <= end) end = Math.Max(end, ours[i++].OldEnd);
                else if (j < theirs.Count && theirs[j].OldStart <= end) end = Math.Max(end, theirs[j++].OldEnd);
                else break;
            }
            var a = new LineRange(inCurrent + start - inBase, inCurrent + end - inBase + Growth(ours, i0, i));
            var b = new LineRange(inIncoming + start - inBase, inIncoming + end - inBase + Growth(theirs, j0, j));
            Add(segments, new(MergeKind.Same, new(inCurrent, a.Start), new(inIncoming, b.Start)));
            if (j == j0) segments.Add(new(MergeKind.Current, a, b));
            else if (i == i0) segments.Add(new(MergeKind.Incoming, a, b));
            else Compare(current, incoming, a, b, segments);
            (inCurrent, inIncoming, inBase) = (a.End, b.End, end);
        }
        Add(segments, new(MergeKind.Same, new(inCurrent, current.Count), new(inIncoming, incoming.Count)));
        return JoinNearby(segments);
    }

    /// <summary>Merges one property of a file, such as its line breaks. The current side wins when both changed it. Null stands for a version that does not tell.</summary>
    public static T? Pick<T>(T? @base, T? current, T? incoming)
        => incoming is null ? current is null ? @base : current : current is null || EqualityComparer<T>.Default.Equals(current, @base) ? incoming : current;

    static int Growth(List<Hunk> hunks, int from, int to)
    {
        var growth = 0;
        for (; from < to; from++) growth += hunks[from].NewCount - hunks[from].OldCount;
        return growth;
    }

    /// <summary>Both sides changed the same place. Only the lines where they disagree are a conflict.</summary>
    static void Compare(IReadOnlyList<string> current, IReadOnlyList<string> incoming, LineRange a, LineRange b, List<MergeSegment> segments)
    {
        var (atA, atB) = (a.Start, b.Start);
        foreach (var hunk in LineDiff.Compute([.. current.Skip(a.Start).Take(a.Count)], [.. incoming.Skip(b.Start).Take(b.Count)]))
        {
            var (inA, inB) = (new LineRange(a.Start + hunk.OldStart, a.Start + hunk.OldEnd), new LineRange(b.Start + hunk.NewStart, b.Start + hunk.NewEnd));
            Add(segments, new(MergeKind.Same, new(atA, inA.Start), new(atB, inB.Start)));
            segments.Add(new(MergeKind.Conflict, inA, inB));
            (atA, atB) = (inA.End, inB.End);
        }
        Add(segments, new(MergeKind.Same, new(atA, a.End), new(atB, b.End)));
    }

    static void Add(List<MergeSegment> segments, MergeSegment same)
    {
        if (same.Current.Count == 0) return;
        if (segments.Count > 0 && segments[^1] is { Kind: MergeKind.Same } last) segments[^1] = Join(MergeKind.Same, last, same);
        else segments.Add(same);
    }

    static MergeSegment Join(MergeKind kind, MergeSegment first, MergeSegment last)
        => new(kind, new(first.Current.Start, last.Current.End), new(first.Incoming.Start, last.Incoming.End));

    static List<MergeSegment> JoinNearby(List<MergeSegment> segments)
    {
        var result = new List<MergeSegment>();
        foreach (var segment in segments)
        {
            if (segment.Kind == MergeKind.Conflict && result is [.., { Kind: MergeKind.Conflict } before, { Kind: MergeKind.Same, Current.Count: <= MaxLinesInside }])
            {
                result.RemoveAt(result.Count - 1);
                result[^1] = Join(MergeKind.Conflict, before, segment);
            }
            else result.Add(segment);
        }
        return result;
    }
}
