namespace CsTtt.Text;

public readonly record struct Selection(Position Anchor, Position Caret)
{
    public static Selection At(Position p) => new(p, p);
    public TextSpan Span => TextSpan.Between(Anchor, Caret);
    public bool IsEmpty => Anchor == Caret;

    /// <summary>Lines the selection touches. A selection ending at column 0 does not touch that last line.</summary>
    public (int First, int Last) Lines
    {
        get
        {
            var span = Span;
            return (span.Start.Line, span.End is { Column: 0 } && span.End.Line > span.Start.Line ? span.End.Line - 1 : span.End.Line);
        }
    }
}

public enum CommentChange { Toggle, Add, Remove }

/// <summary>Edits that work on whole lines. Each is one undo step and returns the new selection.</summary>
public static class LineEdits
{
    public static Selection NewLine(TextBuffer buffer, Selection selection, Indentation indent, bool autoIndent)
    {
        var start = selection.Span.Start;
        var before = buffer[start.Line][..start.Column];
        var after = buffer[selection.Span.End.Line][selection.Span.End.Column..];
        var lead = autoIndent ? Text.Indentation.Leading(before) : "";
        var opens = autoIndent && before.TrimEnd() is [.., '{' or '(' or '[' or ':'];
        var caret = start;
        buffer.Edit(selection.Caret, () =>
        {
            caret = buffer.Replace(selection.Span, "\n" + lead + (opens ? indent.Unit : ""));
            if (opens && after.TrimStart() is ['}' or ')' or ']', ..]) buffer.Replace(TextSpan.At(caret), "\n" + lead);
        });
        return Selection.At(caret);
    }

    /// <summary>Inserts typed text. A closing bracket typed on a blank line moves out one level.</summary>
    public static Selection Type(TextBuffer buffer, Selection selection, string text, Indentation indent, bool autoDedent)
    {
        var (line, column) = selection.Caret;
        if (autoDedent && selection.IsEmpty && text is "}" or ")" or "]" && column > 0 && string.IsNullOrWhiteSpace(buffer[line][..column]))
        {
            var caret = selection.Caret;
            var cut = buffer[line][column - 1] == '\t' ? 1 : Math.Min(indent.Size, column);
            buffer.Edit(caret, () => caret = buffer.Replace(new TextSpan(new(line, column - cut), caret), text));
            return Selection.At(caret);
        }
        return Selection.At(buffer.Replace(selection.Span, text, typing: !text.Contains('\n')));
    }

    public static Selection Indent(TextBuffer buffer, Selection selection, Indentation indent)
    {
        var (first, last) = selection.Lines;
        buffer.Edit(selection.Caret, () =>
        {
            for (var i = first; i <= last; i++) if (buffer[i].Length > 0) buffer.Replace(TextSpan.At(new(i, 0)), indent.Unit);
        });
        return Shift(buffer, selection, first, last, _ => indent.Unit.Length);
    }

    public static Selection Outdent(TextBuffer buffer, Selection selection, Indentation indent)
    {
        var (first, last) = selection.Lines;
        var cuts = Enumerable.Range(first, last - first + 1).Select(i => buffer[i] is ['\t', ..] ? 1 : Math.Min(indent.Size, buffer[i].TakeWhile(c => c == ' ').Count())).ToArray();
        buffer.Edit(selection.Caret, () =>
        {
            for (var i = first; i <= last; i++) buffer.Replace(new TextSpan(new(i, 0), new(i, cuts[i - first])), "");
        });
        return Shift(buffer, selection, first, last, i => -cuts[i - first]);
    }

    /// <summary>Comments or uncomments the touched lines that are not blank. A toggle uncomments them when all are commented.</summary>
    public static Selection Comment(TextBuffer buffer, Selection selection, string token, CommentChange change)
    {
        var (first, last) = selection.Lines;
        bool IsCommented(int i) => buffer[i].AsSpan(Text.Indentation.Leading(buffer[i]).Length).StartsWith(token, StringComparison.Ordinal);
        var lines = Enumerable.Range(first, last - first + 1).Where(i => !string.IsNullOrWhiteSpace(buffer[i])).ToArray();
        var remove = change == CommentChange.Remove || change == CommentChange.Toggle && lines.All(IsCommented);
        if (remove) lines = [.. lines.Where(IsCommented)];
        if (lines.Length == 0) return selection;
        var deltas = new int[last - first + 1];
        var column = lines.Min(i => Text.Indentation.Leading(buffer[i]).Length);
        buffer.Edit(selection.Caret, () =>
        {
            foreach (var i in lines)
            {
                var at = remove ? Text.Indentation.Leading(buffer[i]).Length : column;
                var length = remove ? token.Length + (buffer[i].AsSpan(at + token.Length).StartsWith(" ") ? 1 : 0) : 0;
                buffer.Replace(new TextSpan(new(i, at), new(i, at + length)), remove ? "" : token + " ");
                deltas[i - first] = remove ? -length : token.Length + 1;
            }
        });
        return Shift(buffer, selection, first, last, i => deltas[i - first]);
    }

    /// <summary>Moves the touched lines one line up (-1) or down (+1).</summary>
    public static Selection Move(TextBuffer buffer, Selection selection, int direction)
    {
        var (first, last) = selection.Lines;
        if (direction < 0 ? first == 0 : last == buffer.LineCount - 1) return selection;
        buffer.Edit(selection.Caret, () =>
        {
            var from = direction < 0 ? first - 1 : first;
            var to = direction < 0 ? last : last + 1;
            var lines = Enumerable.Range(from, to - from + 1).Select(i => buffer[i]).ToList();
            var moved = direction < 0 ? [.. lines.Skip(1), lines[0]] : (List<string>)[lines[^1], .. lines.SkipLast(1)];
            buffer.Replace(new TextSpan(new(from, 0), new(to, buffer[to].Length)), string.Join('\n', moved));
        });
        Position By(Position p) => buffer.Clamp(p with { Line = p.Line + direction });
        return new(By(selection.Anchor), By(selection.Caret));
    }

    public static Selection Delete(TextBuffer buffer, Selection selection)
    {
        var (first, last) = selection.Lines;
        var column = selection.Caret.Column;
        var span = last + 1 < buffer.LineCount ? new TextSpan(new(first, 0), new(last + 1, 0))
            : first > 0 ? new TextSpan(new(first - 1, buffer[first - 1].Length), new(last, buffer[last].Length))
            : new TextSpan(default, buffer.End);
        buffer.Edit(selection.Caret, () => buffer.Replace(span, ""));
        return Selection.At(buffer.Clamp(new(first, column)));
    }

    public static Selection InsertBelow(TextBuffer buffer, Selection selection)
    {
        var line = selection.Caret.Line;
        var end = new Position(line, buffer[line].Length);
        return Selection.At(buffer.Replace(TextSpan.At(end), "\n" + Text.Indentation.Leading(buffer[line])));
    }

    public static Selection Join(TextBuffer buffer, Selection selection)
    {
        var (first, last) = selection.Lines;
        if (first == last) last++;
        if (last >= buffer.LineCount) return selection;
        var caret = selection.Caret;
        buffer.Edit(selection.Caret, () =>
        {
            for (var i = first; i < last; i++)
            {
                var head = buffer[first].TrimEnd();
                var next = buffer[first + 1].TrimStart();
                caret = new Position(first, head.Length);
                var gap = head.Length > 0 && next.Length > 0 && HasSpacesBetweenWords(head[^1]) && HasSpacesBetweenWords(next[0]) ? " " : "";
                buffer.Replace(new TextSpan(caret, new(first + 1, buffer[first + 1].Length - next.Length)), gap);
            }
        });
        return Selection.At(caret);
    }

    public static Selection Sort(TextBuffer buffer, Selection selection)
    {
        // The empty line after the last line break is not a line of the file.
        var lines = buffer.LineCount > 1 && buffer[buffer.LineCount - 1].Length == 0 ? buffer.LineCount - 1 : buffer.LineCount;
        var (first, last) = selection.IsEmpty ? (0, lines - 1) : selection.Lines;
        var end = new Position(last, buffer[last].Length);
        var sorted = Enumerable.Range(first, last - first + 1).Select(i => buffer[i]).Order(StringComparer.Ordinal);
        var caret = selection.Caret;
        buffer.Edit(caret, () => caret = buffer.Replace(new TextSpan(new(first, 0), end), string.Join('\n', sorted)));
        return selection.IsEmpty ? Selection.At(buffer.Clamp(selection.Caret)) : new(new(first, 0), caret);
    }

    /// <summary>The bracket paired with the one at or just before <paramref name="caret"/>.</summary>
    public static (Position Here, Position Other)? MatchBracket(TextBuffer buffer, Position caret, int maxLines = 2000)
    {
        const string open = "([{", close = ")]}";
        foreach (var column in (ReadOnlySpan<int>)[caret.Column, caret.Column - 1])
        {
            var line = buffer[caret.Line];
            if (column < 0 || column >= line.Length) continue;
            var c = line[column];
            var forward = open.IndexOf(c);
            var kind = forward >= 0 ? forward : close.IndexOf(c);
            if (kind < 0) continue;
            var (step, same, other) = forward >= 0 ? (1, open[kind], close[kind]) : (-1, close[kind], open[kind]);
            var depth = 0;
            var (y, x) = (caret.Line, column);
            for (var budget = maxLines; budget > 0; budget--)
            {
                var text = buffer[y];
                for (; x >= 0 && x < text.Length; x += step)
                {
                    if (text[x] == same) depth++;
                    else if (text[x] == other && --depth == 0) return (new(caret.Line, column), new(y, x));
                }
                y += step;
                if (y < 0 || y >= buffer.LineCount) break;
                x = step > 0 ? 0 : buffer[y].Length - 1;
            }
            return null;
        }
        return null;
    }

    static Selection Shift(TextBuffer buffer, Selection selection, int first, int last, Func<int, int> delta)
    {
        Position By(Position p) => p.Line < first || p.Line > last || p.Column == 0 ? buffer.Clamp(p) : buffer.Clamp(p with { Column = Math.Max(0, p.Column + delta(p.Line)) });
        return new(By(selection.Anchor), By(selection.Caret));
    }

    static bool HasSpacesBetweenWords(char c)
    {
        const char firstEastAsian = '\u2E80';
        return c < firstEastAsian;
    }
}
