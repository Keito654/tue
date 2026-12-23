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
        // Git leaves the current version untouched when it does not merge a file itself. That says nothing about the conflicts.
        if (file is null || file.SequenceEqual(Current)) return Merge();

        // What git or the user wrote is final outside of the marked blocks, and choosing a side gives exactly the text of its block.
        var (ours, theirs, open, currentName, incomingName) = ConflictMarkers.Parse(file, Current, Incoming);
        (CurrentName, IncomingName) = (currentName, incomingName);
        var (toOurs, toTheirs) = (LineDiff.Compute(Current, ours), LineDiff.Compute(Incoming, theirs));
        var (segments, current, incoming) = (new List<MergeSegment>(), 0, 0);
        foreach (var block in open)
        {
            var (inCurrent, inIncoming) = (Find(Current, current, ours, block.Ours, toOurs), Find(Incoming, incoming, theirs, block.Theirs, toTheirs));
            AddMerged(segments, new(current, inCurrent.Start), new(incoming, inIncoming.Start));
            segments.Add(new(MergeKind.Conflict, inCurrent, inIncoming));
            (current, incoming) = (inCurrent.End, inIncoming.End);
        }
        AddMerged(segments, new(current, Current.Count), new(incoming, Incoming.Count));
        return (ours, new(segments, [.. open.Select(block => new MergeBlock(block.Ours, Choice.Pending))]));
    }

    /// <summary>Merges the three versions from scratch.</summary>
    (List<string> Lines, State State) Merge()
    {
        var segments = ThreeWayMerge.Compute(_base, Current, Incoming);
        var (lines, blocks) = (new List<string>(), new List<MergeBlock>());
        foreach (var segment in segments)
        {
            var start = lines.Count;
            lines.AddRange(segment.Kind == MergeKind.Incoming ? Text(Incoming, segment.Incoming) : Text(Current, segment.Current));
            if (segment.Kind == MergeKind.Conflict) blocks.Add(new(new(start, lines.Count), Choice.Pending));
        }
        return (lines, new(segments, blocks));
    }

    /// <summary>Finds the lines of a block in the version they came from: the same lines nearest to where a comparison puts them.</summary>
    /// <param name="edits">How <paramref name="side"/> became <paramref name="text"/>.</param>
    static LineRange Find(IReadOnlyList<string> side, int from, IReadOnlyList<string> text, LineRange block, List<Hunk> edits)
    {
        var expected = new LineRange(Math.Max(from, Origin(block.Start, edits, last: false)), Math.Max(from, Origin(block.End, edits, last: true)));
        if (block.Count == 0) return expected with { End = expected.Start };
        LineRange? found = null;
        for (var at = from; at + block.Count <= side.Count; at++)
        {
            if (found is { } known && Math.Abs(at - expected.Start) >= Math.Abs(known.Start - expected.Start)) continue;
            if (Enumerable.Range(0, block.Count).All(i => side[at + i] == text[block.Start + i])) found = new(at, at + block.Count);
        }
        // Nothing is found when somebody edited the text between the markers.
        return found ?? expected;
    }

    /// <summary>The line before some edits that a line after them came from. Inside an edit, its first or last line.</summary>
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

    /// <summary>Adds the lines between two conflicts, only to show them level.</summary>
    void AddMerged(List<MergeSegment> segments, LineRange current, LineRange incoming)
    {
        var (a, b) = (current.Start, incoming.Start);
        foreach (var hunk in LineDiff.Compute(Text(Current, current), Text(Incoming, incoming)))
        {
            var (inCurrent, inIncoming) = (new LineRange(current.Start + hunk.OldStart, current.Start + hunk.OldEnd), new LineRange(incoming.Start + hunk.NewStart, incoming.Start + hunk.NewEnd));
            segments.Add(new(MergeKind.Same, new(a, inCurrent.Start), new(b, inIncoming.Start)));
            segments.Add(new(MergeKind.Merged, inCurrent, inIncoming));
            (a, b) = (inCurrent.End, inIncoming.End);
        }
        segments.Add(new(MergeKind.Same, new(a, current.End), new(b, incoming.End)));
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
        // The empty line that a text always has belongs to the conflict when there is nothing else.
        if (lines.Count == 0 && start == 0 && end == Result.LineCount) lines = [""];
        Result.ReplaceLines(start, end, lines);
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
