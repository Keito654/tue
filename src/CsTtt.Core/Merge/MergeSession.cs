using CsTtt.Diff;
using CsTtt.Text;

namespace CsTtt.Merge;

/// <summary>What was decided about a conflict.</summary>
public enum Choice
{
    /// <summary>Not looked at yet. The result shows the current side for the time being.</summary>
    Pending,
    Incoming,
    Current,
    IncomingThenCurrent,
    CurrentThenIncoming,
    Neither,
    /// <summary>Confirmed with text that was written by hand.</summary>
    Edited,
}

/// <summary>The lines of the result that stand for one conflict.</summary>
public readonly record struct MergeBlock(LineRange Lines, Choice Choice);

/// <summary>Resolves the conflicts of one file. <see cref="Result"/> can be edited freely, and undo also restores the decisions.</summary>
public sealed class MergeSession
{
    /// <summary>Everything besides the text. Kept in <see cref="TextBuffer.State"/> and never changed in place.</summary>
    sealed record State(IReadOnlyList<MergeSegment> Segments, IReadOnlyList<MergeBlock> Blocks);

    readonly IReadOnlyList<string> _base;
    bool _choosing;

    /// <param name="file">The file in the working tree, or null to start from the three versions alone.</param>
    public MergeSession(IReadOnlyList<string> @base, IReadOnlyList<string> current, IReadOnlyList<string> incoming, IReadOnlyList<string>? file)
    {
        (_base, Current, Incoming) = (@base, current, incoming);
        var (lines, state) = Open(file);
        Result = new TextBuffer(lines) { State = state };
        Result.Changed += Follow;
    }

    public IReadOnlyList<string> Current { get; }
    public IReadOnlyList<string> Incoming { get; }
    public TextBuffer Result { get; }
    public string CurrentName { get; private set; } = "";
    public string IncomingName { get; private set; } = "";

    State Now => (State)Result.State!;
    public IReadOnlyList<MergeSegment> Segments => Now.Segments;
    public IReadOnlyList<MergeBlock> Blocks => Now.Blocks;
    public MergeSegment ConflictOf(int block) => Segments.Where(s => s.Kind == MergeKind.Conflict).ElementAt(block);
    public int Confirmed => Blocks.Count(b => b.Choice != Choice.Pending);

    // ---- Opening ----

    (List<string> Lines, State State) Open(IReadOnlyList<string>? file)
    {
        var segments = ThreeWayMerge.Compute(_base, Current, Incoming);
        // Git leaves the current version untouched when it does not merge a file itself. That says nothing about the conflicts.
        if (file is null || file.SequenceEqual(Current)) return Fresh(segments);

        var (text, open, currentName, incomingName) = ConflictMarkers.Parse(file, Current, Incoming);
        (CurrentName, IncomingName) = (currentName, incomingName);
        while (true)
        {
            var (lines, state) = Fresh(segments);
            var edits = LineDiff.Compute(lines, text);
            if (UnmatchedPart(state.Blocks, edits, open) is { } part) { segments = Widen(segments, part); continue; }
            return (text, new(segments, [.. state.Blocks.Select((block, i) =>
            {
                var place = Locate(block.Lines, edits);
                var shown = text.GetRange(place.Start, place.Count);
                return new MergeBlock(place, open.Exists(o => Touch(o, place)) || shown.Exists(ConflictMarkers.IsEdge) ? Choice.Pending : ChoiceOf(ConflictOf(segments, i), shown));
            })]));
        }
    }

    (List<string> Lines, State State) Fresh(IReadOnlyList<MergeSegment> segments)
    {
        var (lines, blocks) = (new List<string>(), new List<MergeBlock>());
        foreach (var segment in segments)
        {
            var start = lines.Count;
            lines.AddRange(segment.Kind == MergeKind.Incoming ? Text(Incoming, segment.Incoming) : Text(Current, segment.Current));
            if (segment.Kind == MergeKind.Conflict) blocks.Add(new(new(start, lines.Count), Choice.Pending));
        }
        return (lines, new(segments, blocks));
    }

    /// <summary>Lines of the plain merge that must become part of a conflict, or null when the file fits the conflicts.</summary>
    static LineRange? UnmatchedPart(IReadOnlyList<MergeBlock> blocks, List<Hunk> edits, List<LineRange> open)
    {
        // An edit across the edge of a conflict: choosing a side later would otherwise throw away the part outside.
        foreach (var edit in edits)
            foreach (var (lines, _) in blocks)
                if (edit.OldStart < lines.End && edit.OldEnd > lines.Start && (edit.OldStart < lines.Start || edit.OldEnd > lines.End)) return new(Math.Min(edit.OldStart, lines.Start), Math.Max(edit.OldEnd, lines.End));
        // A conflict that git saw and this merge did not. Git may pair repeated lines differently.
        foreach (var range in open)
        {
            if (blocks.Any(b => Touch(Locate(b.Lines, edits), range))) continue;
            var (start, end) = (Origin(range.Start, edits, last: false), Origin(range.End, edits, last: true));
            return start < end ? new(start, end) : new(Math.Max(0, start - 1), end + 1);
        }
        return null;
    }

    static bool Touch(LineRange a, LineRange b) => a.Start < b.End && b.Start < a.End || (a.Count == 0 || b.Count == 0) && a.Start <= b.End && b.Start <= a.End;

    /// <summary>Where a conflict of the plain merge is in the edited file. Lines inserted at its edges belong to it.</summary>
    static LineRange Locate(LineRange block, List<Hunk> edits)
    {
        var (start, end) = (block.Start, block.End);
        foreach (var edit in edits)
        {
            var grown = edit.NewCount - edit.OldCount;
            if (edit.OldEnd <= block.Start && edit.OldStart < block.Start) start += grown;
            if (edit.OldEnd <= block.End) end += grown;
        }
        return new(start, end);
    }

    /// <summary>The line of the plain merge that a line of the edited file came from. Inside an edit, its first or last line.</summary>
    static int Origin(int line, List<Hunk> edits, bool last)
    {
        var shift = 0;
        foreach (var edit in edits)
        {
            if (line < edit.NewStart) break;
            if (line <= edit.NewEnd) return last ? edit.OldEnd : edit.OldStart;
            shift = edit.OldEnd - edit.NewEnd;
        }
        return line + shift;
    }

    /// <summary>Makes one conflict of some lines of the plain merge and of every change they reach into.</summary>
    static List<MergeSegment> Widen(IReadOnlyList<MergeSegment> segments, LineRange part)
    {
        var result = new List<MergeSegment>();
        MergeSegment? conflict = null;
        var line = 0;
        foreach (var segment in segments)
        {
            var count = segment.Kind == MergeKind.Incoming ? segment.Incoming.Count : segment.Current.Count;
            var (start, end) = (line, line += count);
            if (count > 0 ? end <= part.Start || start >= part.End : start < part.Start || start > part.End) { result.Add(segment); continue; }
            var inside = segment;
            var (before, after) = segment.Kind == MergeKind.Same ? (Math.Max(0, part.Start - start), Math.Max(0, end - part.End)) : (0, 0);
            var (a, b) = (segment.Current, segment.Incoming);
            if (before > 0) result.Add(new(MergeKind.Same, new(a.Start, a.Start + before), new(b.Start, b.Start + before)));
            inside = new(MergeKind.Conflict, new(a.Start + before, a.End - after), new(b.Start + before, b.End - after));
            if (conflict is { } open)
            {
                result.RemoveAt(result.Count - 1);
                inside = new(MergeKind.Conflict, new(open.Current.Start, inside.Current.End), new(open.Incoming.Start, inside.Incoming.End));
            }
            result.Add((conflict = inside).Value);
            if (after > 0) result.Add(new(MergeKind.Same, new(a.End - after, a.End), new(b.End - after, b.End)));
        }
        return result;
    }

    // ---- Text of a choice ----

    static MergeSegment ConflictOf(IReadOnlyList<MergeSegment> segments, int block) => segments.Where(s => s.Kind == MergeKind.Conflict).ElementAt(block);
    static List<string> Text(IReadOnlyList<string> side, LineRange range) => [.. side.Skip(range.Start).Take(range.Count)];

    List<string> TextOf(MergeSegment conflict, Choice choice)
    {
        var (current, incoming) = (Text(Current, conflict.Current), Text(Incoming, conflict.Incoming));
        return choice switch
        {
            Choice.Incoming => incoming,
            Choice.IncomingThenCurrent => [.. incoming, .. current],
            Choice.CurrentThenIncoming => [.. current, .. incoming],
            Choice.Neither => [],
            _ => current,
        };
    }

    Choice ChoiceOf(MergeSegment conflict, IReadOnlyList<string> text)
    {
        foreach (var choice in (Choice[])[Choice.Current, Choice.Incoming, Choice.IncomingThenCurrent, Choice.CurrentThenIncoming, Choice.Neither])
            if (text.SequenceEqual(TextOf(conflict, choice))) return choice;
        return Choice.Edited;
    }

    List<string> LinesOf(MergeBlock block) => Text(Result.Lines, block.Lines);

    /// <summary>True when the text has lines such as "&lt;&lt;&lt;&lt;&lt;&lt;&lt; HEAD" that are in neither version.</summary>
    public bool HasMarkers => Result.Lines.Where(ConflictMarkers.IsEdge).Except(Current).Except(Incoming).Any();

    /// <summary>True when the conflict holds text that is in neither version, so replacing it needs a question first.</summary>
    public bool HasOwnText(int block) => ChoiceOf(ConflictOf(block), LinesOf(Blocks[block])) == Choice.Edited;

    // ---- Decisions ----

    /// <summary>Includes or leaves out one side. Both sides start with the incoming one. Neither side means undecided.</summary>
    public void Toggle(int block, bool incoming)
    {
        var (hasIncoming, hasCurrent) = Includes(block);
        (hasIncoming, hasCurrent) = incoming ? (!hasIncoming, hasCurrent) : (hasIncoming, !hasCurrent);
        Choose(block, (hasIncoming, hasCurrent) switch
        {
            (true, true) => Choice.IncomingThenCurrent,
            (true, false) => Choice.Incoming,
            (false, true) => Choice.Current,
            _ => Choice.Pending,
        });
    }

    public (bool Incoming, bool Current) Includes(int block) => Blocks[block].Choice switch
    {
        Choice.Incoming => (true, false),
        Choice.Current => (false, true),
        Choice.IncomingThenCurrent or Choice.CurrentThenIncoming => (true, true),
        _ => (false, false),
    };

    public void Choose(int block, Choice choice) => Change(block, () => Replace(block, choice));

    public void ChooseAll(Choice choice) => Change(0, () => { for (var i = 0; i < Blocks.Count; i++) Replace(i, choice); });

    /// <summary>Accepts the text that the result shows for a conflict.</summary>
    public void Confirm(int block) => Change(block, () => Set(block, Blocks[block] with { Choice = ChoiceOf(ConflictOf(block), LinesOf(Blocks[block])) }));

    /// <summary>Goes back to the plain merge of the three versions, dropping edits anywhere in the file.</summary>
    public void Reset() => Load(null);

    /// <summary>Takes over a file that another program wrote.</summary>
    public void Load(IReadOnlyList<string>? file) => Change(0, () =>
    {
        var (lines, state) = Open(file);
        Result.SetLines(lines);
        Result.State = state;
    });

    void Change(int block, Action change)
    {
        _choosing = true;
        try { Result.Edit(Result.Clamp(new(block < Blocks.Count ? Blocks[block].Lines.Start : 0, 0)), change); }
        finally { _choosing = false; }
    }

    void Set(int block, MergeBlock value, int grown = 0) => Result.State = Now with
    {
        Blocks = [.. Blocks.Select((b, i) => i < block ? b : i == block ? value : b with { Lines = new(b.Lines.Start + grown, b.Lines.End + grown) })],
    };

    void Replace(int block, Choice choice)
    {
        var (start, end) = (Blocks[block].Lines.Start, Blocks[block].Lines.End);
        var lines = TextOf(ConflictOf(block), choice);
        var before = Result.LineCount;
        if (lines.Count == 0 && start == 0 && end == before) lines = [""];
        var text = string.Join('\n', lines);
        if (lines.Count > 0 && end > start) Result.Replace(new(new(start, 0), new(end - 1, Result[end - 1].Length)), text);
        else if (lines.Count > 0) Result.Replace(TextSpan.At(start < before ? new(start, 0) : Result.End), start < before ? text + "\n" : "\n" + text);
        else if (end > start) Result.Replace(end < before ? new(new(start, 0), new(end, 0)) : new(new(start - 1, Result[start - 1].Length), Result.End), "");
        Set(block, new(new(start, start + lines.Count), choice), lines.Count - (end - start));
    }

    /// <summary>Moves the conflicts along with an edit. Text typed into a decided conflict keeps it decided.</summary>
    void Follow(TextChange change)
    {
        if (_choosing) return;
        var blocks = new List<MergeBlock>();
        foreach (var (lines, choice) in Blocks)
        {
            var (from, to) = (change.Map(new(lines.Start, 0)), change.Map(new(lines.End, 0)));
            // A conflict that was joined with a neighboring line takes that line in.
            var start = Math.Max(from.Line, blocks.Count > 0 ? blocks[^1].Lines.End : 0);
            var end = Math.Max(start, to.Column > 0 ? to.Line + 1 : to.Line);
            var touched = change.Old.Start.Line < lines.End && change.Old.End.Line >= lines.Start;
            blocks.Add(new(new(start, end), touched && choice != Choice.Pending ? Choice.Edited : choice));
        }
        Result.State = Now with { Blocks = blocks };
    }

    // ---- Saving ----

    /// <summary>The file to store. Undecided conflicts keep their markers, so that git and other editors still see them.</summary>
    public IReadOnlyList<string> ToFile()
    {
        if (Confirmed == Blocks.Count) return Result.Lines;
        var (file, line) = (new List<string>(Result.LineCount), 0);
        for (var i = 0; i < Blocks.Count; i++)
        {
            var (lines, choice) = Blocks[i];
            for (; line < lines.Start; line++) file.Add(Result[line]);
            if (choice != Choice.Pending) continue;
            file.AddRange(ConflictMarkers.Write(LinesOf(Blocks[i]), Text(Incoming, ConflictOf(i).Incoming), CurrentName.Length > 0 ? CurrentName : "Current", IncomingName.Length > 0 ? IncomingName : "Incoming"));
            line = lines.End;
        }
        for (; line < Result.LineCount; line++) file.Add(Result[line]);
        return file;
    }
}
