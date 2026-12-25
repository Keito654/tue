namespace Tue.Text;

/// <summary>A zero-based line and a UTF-16 offset inside that line.</summary>
public readonly record struct Position(int Line, int Column) : IComparable<Position>
{
    public int CompareTo(Position other) => Line != other.Line ? Line.CompareTo(other.Line) : Column.CompareTo(other.Column);
    public static bool operator <(Position a, Position b) => a.CompareTo(b) < 0;
    public static bool operator >(Position a, Position b) => a.CompareTo(b) > 0;
    public static bool operator <=(Position a, Position b) => a.CompareTo(b) <= 0;
    public static bool operator >=(Position a, Position b) => a.CompareTo(b) >= 0;
}

/// <summary>A half-open span of text. <see cref="Start"/> never follows <see cref="End"/>.</summary>
public readonly record struct TextSpan(Position Start, Position End)
{
    public bool IsEmpty => Start == End;
    public static TextSpan Between(Position a, Position b) => a <= b ? new(a, b) : new(b, a);
    public static TextSpan At(Position p) => new(p, p);
}

/// <summary>One replacement: <see cref="Old"/> was replaced and the new text now ends at <see cref="NewEnd"/>.</summary>
public readonly record struct TextChange(TextSpan Old, Position NewEnd)
{
    public int LineDelta => NewEnd.Line - Old.End.Line;

    public Position Map(Position p)
    {
        if (p <= Old.Start) return p;
        if (p < Old.End) return NewEnd;
        return p.Line == Old.End.Line
            ? new Position(NewEnd.Line, NewEnd.Column + p.Column - Old.End.Column)
            : p with { Line = p.Line + LineDelta };
    }
}

/// <summary>Editable text stored one string per line, with undo. Line breaks are not part of the line strings.</summary>
public sealed class TextBuffer
{
    sealed class Group
    {
        public readonly List<(Position Start, string Removed, string Inserted)> Edits = [];
        public Selections Before;
        public Selections After;
        public bool Typing;
        public object? StateBefore;
        public object? StateAfter;
    }

    const int MaxUndo = 5000;

    readonly List<string> _lines;
    readonly List<Group> _undo = [];
    readonly List<Group> _redo = [];
    Group? _open;
    Group? _saved;
    bool _savedReachable = true;

    public TextBuffer(string text = "") : this(SplitLines(text)) { }
    public TextBuffer(List<string> lines) => _lines = lines.Count == 0 ? [""] : lines;

    public event Action<TextChange>? Changed;

    /// <summary>A value that undo and redo restore together with the text, such as which conflicts are resolved. Must be immutable.</summary>
    public object? State { get; set; }

    public int Version { get; private set; }
    public int LineCount => _lines.Count;
    public string this[int line] => _lines[line];
    public IReadOnlyList<string> Lines => _lines;
    public Position End => new(_lines.Count - 1, _lines[^1].Length);
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public bool IsDirty => !_savedReachable || !ReferenceEquals(_undo.Count > 0 ? _undo[^1] : null, _saved);

    public void MarkSaved()
    {
        SealTyping();
        _saved = _undo.Count > 0 ? _undo[^1] : null;
        _savedReachable = true;
    }

    public Position Clamp(Position p)
    {
        var line = Math.Clamp(p.Line, 0, _lines.Count - 1);
        return new Position(line, Math.Clamp(p.Column, 0, _lines[line].Length));
    }

    public string GetText(TextSpan span)
    {
        var (start, end) = (span.Start, span.End);
        if (start.Line == end.Line) return _lines[start.Line][start.Column..end.Column];
        var text = new System.Text.StringBuilder(_lines[start.Line], start.Column, _lines[start.Line].Length - start.Column, 256);
        for (var i = start.Line + 1; i < end.Line; i++) text.Append('\n').Append(_lines[i]);
        return text.Append('\n').Append(_lines[end.Line], 0, end.Column).ToString();
    }

    public string GetText() => GetText(new TextSpan(default, End));

    /// <summary>Groups every edit made by <paramref name="edits"/> into one undo step.</summary>
    /// <param name="before">What undo selects again.</param>
    /// <param name="edits">Returns what is selected now, which redo selects again. In another group, its edits belong to that one.</param>
    /// <param name="typing">Joins this step to the previous one when both are typing at the same places.</param>
    public Selections Edit(Selections before, Func<Selections> edits, bool typing = false)
    {
        if (_open is not null) return edits();
        var group = _open = new Group { Before = before, After = before, Typing = typing, StateBefore = State };
        try { return group.After = edits(); }
        finally
        {
            _open = null;
            group.StateAfter = State;
            if (group.Edits.Count > 0 || !ReferenceEquals(group.StateBefore, State))
            {
                if (CanJoin(group))
                {
                    _undo[^1].Edits.AddRange(group.Edits);
                    (_undo[^1].After, _undo[^1].StateAfter) = (group.After, State);
                }
                else Push(group);
                _redo.Clear();
            }
        }
    }

    public void Edit(Position caretBefore, Action edits) => Edit(Selection.At(caretBefore), () =>
    {
        edits();
        return Selection.At(_open!.Edits is [.., var (start, _, inserted)] ? Advance(start, inserted) : caretBefore);
    });

    /// <summary>Makes an edit at every selection, from the first to the last, as one undo step. Each edit gets its selection where the edits before it have moved it.</summary>
    public Selections EditEach(Selections selections, Func<Selection, Selection> edit, bool typing = false) => EditEach(selections, (selection, _) => edit(selection), typing);

    /// <param name="edit">Also gets the index of its selection.</param>
    public Selections EditEach(Selections selections, Func<Selection, int, Selection> edit, bool typing = false) => Edit(selections, () =>
    {
        if (selections.Count == 1) return edit(selections.Main, 0);
        var walk = new SelectionWalk(selections);
        Changed += walk.Follow;
        try { return walk.EditEach(edit); }
        finally { Changed -= walk.Follow; }
    }, typing);

    /// <summary>Makes edits as one undo step and moves the selections along with the text.</summary>
    public Selections EditAround(Selections selections, Action edits) => Edit(selections, () =>
    {
        var moved = selections;
        Changed += Follow;
        try { edits(); }
        finally { Changed -= Follow; }
        return moved;

        void Follow(TextChange change) => moved = moved.Map(s => s.After(change));
    });

    /// <summary>Replaces a span and returns the end of the inserted text.</summary>
    public Position Replace(TextSpan span, string text)
    {
        text = WithLineFeeds(text);
        if (span.IsEmpty && text.Length == 0) return span.Start;
        if (_open is null) return Edit(Selection.At(span.End), () => Selection.At(Replace(span, text))).Main.Caret;
        var removed = GetText(span);
        if (removed == text) return span.End;
        _open.Edits.Add((span.Start, removed, text));
        return Apply(span, text);
    }

    /// <summary>Ends the current run of typing, so the next typed character starts a new undo step.</summary>
    public void SealTyping()
    {
        if (_undo.Count > 0) _undo[^1].Typing = false;
    }

    /// <summary>Frees the undo history of a text that the user cannot edit.</summary>
    public void ForgetEdits()
    {
        _undo.Clear();
        _redo.Clear();
    }

    /// <returns>The selections from before the step, or null when there is nothing to undo.</returns>
    public Selections? Undo()
    {
        if (_undo.Count == 0) return null;
        var group = Pop(_undo);
        for (var i = group.Edits.Count - 1; i >= 0; i--)
        {
            var (start, removed, inserted) = group.Edits[i];
            Apply(new TextSpan(start, Advance(start, inserted)), removed);
        }
        State = group.StateBefore;
        group.Typing = false;
        SealTyping();
        _redo.Add(group);
        return group.Before;
    }

    /// <returns>The selections from after the step, or null when there is nothing to redo.</returns>
    public Selections? Redo()
    {
        if (_redo.Count == 0) return null;
        var group = Pop(_redo);
        foreach (var (start, removed, inserted) in group.Edits) Apply(new TextSpan(start, Advance(start, removed)), inserted);
        State = group.StateAfter;
        _undo.Add(group);
        return group.After;
    }

    /// <summary>Replaces only the lines that differ, so carets and folds outside them survive a reload.</summary>
    public void SetLines(IReadOnlyList<string> lines) => Edit(End, () =>
    {
        var hunks = Diff.LineDiff.Compute(_lines, lines);
        for (var i = hunks.Count - 1; i >= 0; i--) ReplaceLines(hunks[i].OldStart, hunks[i].OldEnd, [.. lines.Skip(hunks[i].NewStart).Take(hunks[i].NewCount)]);
    });

    /// <summary>Replaces whole lines. The text keeps one empty line when all of them are removed.</summary>
    public void ReplaceLines(int start, int end, IReadOnlyList<string> lines)
    {
        var inserted = string.Join('\n', lines);
        if (start == end)
        {
            if (lines.Count == 0) return;
            if (start < _lines.Count) Replace(TextSpan.At(new(start, 0)), inserted + "\n");
            else Replace(TextSpan.At(End), "\n" + inserted);
        }
        else if (lines.Count > 0 || start == 0 && end == _lines.Count) Replace(new(new(start, 0), new(end - 1, _lines[end - 1].Length)), inserted);
        else if (end < _lines.Count) Replace(new(new(start, 0), new(end, 0)), "");
        else Replace(new(new(start - 1, _lines[start - 1].Length), End), "");
    }

    /// <summary>The position reached after inserting <paramref name="text"/> at <paramref name="start"/>.</summary>
    public static Position Advance(Position start, string text)
    {
        var breaks = text.AsSpan().Count('\n');
        return breaks == 0 ? start with { Column = start.Column + text.Length } : new Position(start.Line + breaks, text.Length - text.LastIndexOf('\n') - 1);
    }

    public static List<string> SplitLines(string text) => [.. WithLineFeeds(text).Split('\n')];

    /// <summary>Unlike <see cref="string.ReplaceLineEndings()"/>, this keeps form feeds and the line separators of Unicode, which do not end a line in a file.</summary>
    public static string WithLineFeeds(string text) => text.Contains('\r') ? text.Replace("\r\n", "\n").Replace('\r', '\n') : text;

    bool CanJoin(Group next)
    {
        if (!next.Typing || next.Edits.Count == 0 || _undo.Count == 0 || !_undo[^1].Typing || ReferenceEquals(_undo[^1], _saved) || _undo[^1].After != next.Before) return false;
        // The same text is typed at every caret, so one of the edits tells about all of them.
        var (last, text) = (_undo[^1].Edits[^1].Inserted, next.Edits[^1].Inserted);
        if (text.Length == 0 || last.Length == 0) return text.Length == last.Length;
        var isWordStart = text[0] is not (' ' or '\t') && last[^1] is ' ' or '\t';
        return next.Edits.TrueForAll(edit => edit.Removed.Length == 0) && !text.Contains('\n') && !isWordStart;
    }

    void Push(Group group)
    {
        _undo.Add(group);
        if (_undo.Count <= MaxUndo) return;
        if (_saved is null) _savedReachable = false;
        else if (ReferenceEquals(_undo[0], _saved)) _saved = null;
        _undo.RemoveAt(0);
    }

    static Group Pop(List<Group> stack)
    {
        var group = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        return group;
    }

    Position Apply(TextSpan span, string text)
    {
        var (start, end) = (span.Start, span.End);
        var head = _lines[start.Line].AsSpan(0, start.Column);
        var tail = _lines[end.Line].AsSpan(end.Column);
        Position newEnd;
        if (!text.Contains('\n'))
        {
            newEnd = start with { Column = start.Column + text.Length };
            _lines[start.Line] = string.Concat(head, text, tail);
            if (end.Line > start.Line) _lines.RemoveRange(start.Line + 1, end.Line - start.Line);
        }
        else
        {
            var parts = text.Split('\n');
            newEnd = new Position(start.Line + parts.Length - 1, parts[^1].Length);
            parts[0] = string.Concat(head, parts[0]);
            parts[^1] = string.Concat(parts[^1], tail);
            _lines.RemoveRange(start.Line, end.Line - start.Line + 1);
            _lines.InsertRange(start.Line, parts);
        }
        Version++;
        Changed?.Invoke(new TextChange(span, newEnd));
        return newEnd;
    }
}
