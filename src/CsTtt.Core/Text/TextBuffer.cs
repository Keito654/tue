namespace CsTtt.Text;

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
    /// <summary>Number of lines the document grew by, negative when it shrank.</summary>
    public int LineDelta => NewEnd.Line - Old.End.Line;

    /// <summary>Maps a position from before the change to after it.</summary>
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
        public Position CaretBefore;
        public bool Typing;
        public object? StateBefore;
        public object? StateAfter;
    }

    const int MaxUndo = 5000;

    readonly List<string> _lines;
    readonly List<Group> _undo = [];
    readonly List<Group> _redo = [];
    Group? _open;
    int _openDepth;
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

    /// <summary>True when the text differs from the last <see cref="MarkSaved"/>.</summary>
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
    public void Edit(Position caretBefore, Action edits)
    {
        if (_openDepth++ == 0) _open = new Group { CaretBefore = caretBefore, StateBefore = State };
        try { edits(); }
        finally
        {
            if (--_openDepth == 0)
            {
                _open!.StateAfter = State;
                if (_open.Edits.Count > 0 || !ReferenceEquals(_open.StateBefore, State)) { Push(_open); _redo.Clear(); }
                _open = null;
            }
        }
    }

    /// <summary>Replaces a span and returns the end of the inserted text.</summary>
    /// <param name="typing">Joins this edit to the previous one when both are typing at the same place.</param>
    public Position Replace(TextSpan span, string text, bool typing = false)
    {
        text = text.Contains('\r') ? text.ReplaceLineEndings("\n") : text;
        if (span.IsEmpty && text.Length == 0) return span.Start;
        var removed = GetText(span);
        if (removed == text) return span.End;
        var edit = (span.Start, removed, text);
        if (_open is not null) _open.Edits.Add(edit);
        else if (typing && CanJoin(span, text)) _undo[^1].Edits.Add(edit);
        else Push(new Group { CaretBefore = span.End, Edits = { edit }, Typing = typing, StateBefore = State });
        _redo.Clear();
        var end = Apply(span, text);
        if (_open is null) _undo[^1].StateAfter = State;
        return end;
    }

    /// <summary>Ends the current run of typing, so the next typed character starts a new undo step.</summary>
    public void SealTyping()
    {
        if (_undo.Count > 0) _undo[^1].Typing = false;
    }

    public Position? Undo()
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
        _redo.Add(group);
        return Clamp(group.CaretBefore);
    }

    public Position? Redo()
    {
        if (_redo.Count == 0) return null;
        var group = Pop(_redo);
        var caret = default(Position);
        foreach (var (start, removed, inserted) in group.Edits)
            caret = Apply(new TextSpan(start, Advance(start, removed)), inserted);
        State = group.StateAfter;
        _undo.Add(group);
        return caret;
    }

    /// <summary>Replaces only the lines that differ, so carets and folds outside them survive a reload.</summary>
    public void SetLines(IReadOnlyList<string> lines)
    {
        var head = 0;
        var shared = Math.Min(lines.Count, _lines.Count);
        while (head < shared && lines[head] == _lines[head]) head++;
        var tail = 0;
        while (tail < shared - head && lines[^(tail + 1)] == _lines[^(tail + 1)]) tail++;
        if (head == lines.Count && head == _lines.Count) return;

        var inserted = string.Join('\n', lines.Skip(head).Take(lines.Count - head - tail));
        var oldCount = _lines.Count - head - tail;
        var newCount = lines.Count - head - tail;
        if (oldCount > 0 && newCount > 0)
            Replace(new TextSpan(new(head, 0), new(head + oldCount - 1, _lines[head + oldCount - 1].Length)), inserted);
        else if (newCount == 0)
            Replace(head > 0
                ? new TextSpan(new(head - 1, _lines[head - 1].Length), new(head + oldCount - 1, _lines[head + oldCount - 1].Length))
                : new TextSpan(default, new(oldCount, 0)), "");
        else if (head > 0) Replace(TextSpan.At(new(head - 1, _lines[head - 1].Length)), "\n" + inserted);
        else Replace(TextSpan.At(default), inserted + "\n");
    }

    /// <summary>The position reached after inserting <paramref name="text"/> at <paramref name="start"/>.</summary>
    public static Position Advance(Position start, string text)
    {
        var breaks = text.AsSpan().Count('\n');
        return breaks == 0 ? start with { Column = start.Column + text.Length } : new Position(start.Line + breaks, text.Length - text.LastIndexOf('\n') - 1);
    }

    public static List<string> SplitLines(string text) => [.. text.ReplaceLineEndings("\n").Split('\n')];

    bool CanJoin(TextSpan span, string text)
    {
        if (_undo.Count == 0 || !_undo[^1].Typing || ReferenceEquals(_undo[^1], _saved)) return false;
        var (start, removed, inserted) = _undo[^1].Edits[^1];
        if (text.Length > 0)
        {
            // A new word starts a new undo step.
            var wordStart = text[0] is not (' ' or '\t') && inserted.Length > 0 && inserted[^1] is ' ' or '\t';
            return removed.Length == 0 && span.IsEmpty && !text.Contains('\n') && !wordStart && Advance(start, inserted) == span.Start;
        }
        return inserted.Length == 0 && (span.End == start || span.Start == start);
    }

    void Push(Group group)
    {
        _undo.Add(group);
        if (_undo.Count <= MaxUndo) return;
        // An empty undo stack now means "after the dropped step" instead of "as loaded".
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
