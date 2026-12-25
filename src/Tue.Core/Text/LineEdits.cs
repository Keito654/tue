using LineBlock = (int First, int Last);

namespace Tue.Text;

public enum CommentChange { Toggle, Add, Remove }

/// <summary>Edits at every selection, most of them on whole lines. Each is one undo step and returns the new selections.</summary>
public static class LineEdits
{
    public static Selections NewLine(TextBuffer buffer, Selections selections, Indentation indent, bool autoIndent)
        => buffer.EditEach(selections, selection => NewLine(buffer, selection.Span, indent, autoIndent));

    static Selection NewLine(TextBuffer buffer, TextSpan span, Indentation indent, bool autoIndent)
    {
        var before = buffer[span.Start.Line][..span.Start.Column];
        var after = buffer[span.End.Line][span.End.Column..];
        var lead = autoIndent ? Text.Indentation.Leading(before) : "";
        var opens = autoIndent && before.TrimEnd() is [.., '{' or '(' or '[' or ':'];
        var caret = buffer.Replace(span, "\n" + lead + (opens ? indent.Unit : ""));
        if (opens && after.TrimStart() is ['}' or ')' or ']', ..]) buffer.Replace(TextSpan.At(caret), "\n" + lead);
        return Selection.At(caret);
    }

    /// <summary>Adds an empty line below the line of each caret and puts the caret there.</summary>
    public static Selections InsertBelow(TextBuffer buffer, Selections selections, Indentation indent, bool autoIndent) => buffer.EditEach(selections, selection =>
    {
        var line = selection.Caret.Line;
        return NewLine(buffer, TextSpan.At(new(line, buffer[line].Length)), indent, autoIndent);
    });

    /// <summary>Adds an empty line above the line of each caret, with the indentation of the line before it, and puts the caret there.</summary>
    public static Selections InsertAbove(TextBuffer buffer, Selections selections, Indentation indent, bool autoIndent) => buffer.EditEach(selections, selection =>
    {
        var above = selection.Caret.Line - 1;
        if (above >= 0) return NewLine(buffer, TextSpan.At(new(above, buffer[above].Length)), indent, autoIndent);
        buffer.Replace(TextSpan.At(default), "\n");
        return Selection.At(default);
    });

    /// <summary>Inserts typed text. A closing bracket typed on a blank line moves out one level.</summary>
    /// <param name="isStep">Keeps this apart from what was typed before when undoing.</param>
    /// <param name="special">Makes another edit at a selection instead, which has this index, when it does not return null.</param>
    public static Selections Type(TextBuffer buffer, Selections selections, string text, Indentation indent, bool autoDedent, bool isStep = false, Func<Selection, int, Selection?>? special = null) => buffer.EditEach(selections, (selection, i) =>
    {
        if (special?.Invoke(selection, i) is { } done) return done;
        var span = selection.Span;
        var (line, column) = span.Start;
        if (autoDedent && span.IsEmpty && text is "}" or ")" or "]" && column > 0 && string.IsNullOrWhiteSpace(buffer[line][..column]))
            span = span with { Start = new(line, column - (buffer[line][column - 1] == '\t' ? 1 : Math.Min(indent.Size, column))) };
        return Selection.At(buffer.Replace(span, text));
    }, typing: !isStep && !text.Contains('\n'));

    /// <summary>Deletes what is selected, and at a caret the text up to the place that <paramref name="target"/> gives.</summary>
    public static Selections Delete(TextBuffer buffer, Selections selections, Func<Position, Position> target) => Delete(buffer, selections, p => TextSpan.Between(target(p), p));

    /// <summary>Deletes what is selected, and at a caret the span that <paramref name="doomedAt"/> gives.</summary>
    public static Selections Delete(TextBuffer buffer, Selections selections, Func<Position, TextSpan> doomedAt)
    {
        // Two carets can reach for the same text, so what goes away is known before the first edit.
        var doomed = selections.Map(s => s.IsEmpty ? doomedAt(s.Caret) is var (start, end) ? new(start, end) : s : s);
        return buffer.Edit(selections, () => buffer.EditEach(doomed, s => Selection.At(buffer.Replace(s.Span, ""))), typing: selections.All(s => s.IsEmpty));
    }

    /// <summary>Deletes from the start of the line to the end of each selection. A caret at the start of a line takes the line break before it.</summary>
    public static Selections DeleteToLineStart(TextBuffer buffer, Selections selections)
    {
        var doomed = selections.Map(s => new(s is { IsEmpty: true, Caret: { Column: 0, Line: > 0 and var line } } ? new(line - 1, buffer[line - 1].Length) : s.Span.Start with { Column = 0 }, s.Span.End));
        return buffer.Edit(selections, () => buffer.EditEach(doomed, s => Selection.At(buffer.Replace(s.Span, ""))));
    }

    public static Selections Indent(TextBuffer buffer, Selections selections, Indentation indent)
        => EditLines(buffer, selections,
            from block in Blocks(selections)
            from line in LinesOf(block)
            where buffer[line].Length > 0 || block.First == block.Last
            select (new Position(line, 0), 0, indent.Unit));

    public static Selections Outdent(TextBuffer buffer, Selections selections, Indentation indent)
        => EditLines(buffer, selections,
            from block in Blocks(selections)
            from line in LinesOf(block)
            select (new Position(line, 0), buffer[line] is ['\t', ..] ? 1 : Math.Min(indent.Size, buffer[line].TakeWhile(c => c == ' ').Count()), ""));

    /// <summary>Comments or uncomments the touched lines that are not blank. A toggle uncomments the lines of a selection when all of them are commented.</summary>
    public static Selections Comment(TextBuffer buffer, Selections selections, string token, CommentChange change)
    {
        return EditLines(buffer, selections, Blocks(selections).SelectMany(Edits));

        int TextOf(int line) => Text.Indentation.Leading(buffer[line]).Length;
        bool IsCommented(int line) => buffer[line].AsSpan(TextOf(line)).StartsWith(token, StringComparison.Ordinal);

        IEnumerable<(Position, int, string)> Edits(LineBlock block)
        {
            var lines = LinesOf(block).Where(i => !string.IsNullOrWhiteSpace(buffer[i])).ToArray();
            if (change == CommentChange.Remove || change == CommentChange.Toggle && lines.All(IsCommented))
                return from i in lines
                       where IsCommented(i)
                       let end = TextOf(i) + token.Length
                       select (new Position(i, TextOf(i)), token.Length + (buffer[i].AsSpan(end).StartsWith(" ") ? 1 : 0), "");
            var column = lines.Length == 0 ? 0 : lines.Min(TextOf);
            return lines.Select(i => (new Position(i, column), 0, token + " "));
        }
    }

    /// <summary>Moves the touched lines one line up (-1) or down (+1).</summary>
    /// <param name="lastLine">The last one that counts as a line. An empty one after it, which nobody sees, stays at the end.</param>
    public static Selections Move(TextBuffer buffer, Selections selections, int direction, int? lastLine = null)
    {
        var blocks = Blocks(selections, joinsNeighbors: true);
        blocks.RemoveAll(block => direction < 0 ? block.First == 0 : block.Last >= (lastLine ?? buffer.LineCount - 1));
        return buffer.Edit(selections, () =>
        {
            foreach (var (first, last) in blocks)
            {
                var from = direction < 0 ? first - 1 : first;
                var to = direction < 0 ? last : last + 1;
                var lines = Enumerable.Range(from, to - from + 1).Select(i => buffer[i]).ToList();
                var moved = direction < 0 ? [.. lines.Skip(1), lines[0]] : (List<string>)[lines[^1], .. lines.SkipLast(1)];
                buffer.Replace(new TextSpan(new(from, 0), new(to, buffer[to].Length)), string.Join('\n', moved));
            }
            return selections.Map(s => IndexOf(blocks, s.Lines.First) is var at && at >= 0 && s.Lines.First <= blocks[at].Last ? new(By(s.Anchor), By(s.Caret)) : s);
        });
        Position By(Position p) => buffer.Clamp(p with { Line = p.Line + direction });
    }

    /// <summary>Copies the touched lines. The selections go to the upper copy (-1) or to the lower one (+1).</summary>
    public static Selections Copy(TextBuffer buffer, Selections selections, int direction)
    {
        var blocks = Blocks(selections);
        return buffer.Edit(selections, () =>
        {
            for (var i = blocks.Count - 1; i >= 0; i--)
            {
                var (first, last) = blocks[i];
                var (start, end) = (new Position(first, 0), new Position(last, buffer[last].Length));
                var lines = buffer.GetText(new(start, end));
                // The text that the selections stay on is not the new one, so that its folds and marks stay as well.
                if (direction < 0) buffer.Replace(TextSpan.At(end), "\n" + lines);
                else buffer.Replace(TextSpan.At(start), lines + "\n");
            }
            var above = LinesAbove(blocks, block => block.Last - block.First + 1);
            return selections.Map(s =>
            {
                var at = IndexOf(blocks, s.Lines.First);
                var down = above[at] + (direction < 0 ? 0 : blocks[at].Last - blocks[at].First + 1);
                return new(s.Anchor with { Line = s.Anchor.Line + down }, s.Caret with { Line = s.Caret.Line + down });
            });
        });
    }

    public static Selections Delete(TextBuffer buffer, Selections selections)
    {
        var blocks = Blocks(selections, joinsNeighbors: true);
        return buffer.Edit(selections, () =>
        {
            for (var i = blocks.Count - 1; i >= 0; i--)
            {
                var (first, last) = blocks[i];
                buffer.Replace(last + 1 < buffer.LineCount ? new(new(first, 0), new(last + 1, 0))
                    : first > 0 ? new(new(first - 1, buffer[first - 1].Length), new(last, buffer[last].Length))
                    : new(default, buffer.End), "");
            }
            var above = LinesAbove(blocks, block => block.Last - block.First + 1);
            return selections.Map(s =>
            {
                var at = IndexOf(blocks, s.Lines.First);
                var column = selections[selections.IndexFrom(new(blocks[at].First, 0))].Caret.Column;
                return Selection.At(buffer.Clamp(new(blocks[at].First - above[at], column)));
            });
        });
    }

    /// <summary>Deletes what is selected, and at a caret the whole line.</summary>
    public static Selections Cut(TextBuffer buffer, Selections selections)
    {
        var doomed = selections.Map(s => !s.IsEmpty ? s : s.Caret.Line is var line && line + 1 < buffer.LineCount ? new(new(line, 0), new(line + 1, 0))
            : line > 0 ? new(new(line - 1, buffer[line - 1].Length), buffer.End)
            : new(default, buffer.End));
        return buffer.Edit(selections, () => buffer.EditEach(doomed, s => Selection.At(buffer.Replace(s.Span, ""))));
    }

    public static Selections Join(TextBuffer buffer, Selections selections) => Join(buffer, selections, buffer.LineCount - 1);

    /// <param name="lastLine">The last one that counts as a line. An empty one after it, which nobody sees, is not joined.</param>
    public static Selections Join(TextBuffer buffer, Selections selections, int lastLine)
    {
        var blocks = new List<LineBlock>();
        foreach (var (first, last) in Blocks(selections))
        {
            if (blocks.Count > 0 && first <= blocks[^1].Last) blocks[^1] = blocks[^1] with { Last = Math.Max(last, blocks[^1].Last) };
            else if (first < last || last < lastLine) blocks.Add((first, first == last ? last + 1 : last));
        }
        var places = new JoinedLine[blocks.Count][];
        return buffer.Edit(selections, () =>
        {
            for (var i = blocks.Count - 1; i >= 0; i--) places[i] = Join(buffer, blocks[i]);
            var above = LinesAbove(blocks, block => block.Last - block.First);
            return selections.Map(s => s.IsEmpty ? Selection.At(Joint(s.Caret) ?? Moved(s.Caret)) : new(Moved(s.Anchor), Moved(s.Caret)));

            Position? Joint(Position p) => IndexOf(blocks, p.Line) is >= 0 and var at && p.Line <= blocks[at].Last ? new(blocks[at].First - above[at], places[at][^1].Joint) : null;

            Position Moved(Position p)
            {
                if (IndexOf(blocks, p.Line) is not (>= 0 and var at)) return p;
                var (first, last) = blocks[at];
                if (p.Line > last) return p with { Line = p.Line - above[at] - (last - first) };
                var place = p.Line == first ? default : places[at][p.Line - first - 1];
                return buffer.Clamp(new(first - above[at], place.Column + Math.Max(0, p.Column - place.Cut)));
            }
        });
    }

    /// <param name="Joint">Where the text above it ends.</param>
    /// <param name="Column">Where its own text starts.</param>
    /// <param name="Cut">The length of the indentation that it lost.</param>
    readonly record struct JoinedLine(int Joint, int Column, int Cut);

    static JoinedLine[] Join(TextBuffer buffer, LineBlock block)
    {
        var line = block.First;
        var places = new JoinedLine[block.Last - line];
        for (var i = 0; i < places.Length; i++)
        {
            var head = buffer[line].TrimEnd();
            var next = buffer[line + 1].TrimStart();
            var cut = buffer[line + 1].Length - next.Length;
            var gap = head.Length > 0 && next.Length > 0 && HasSpacesBetweenWords(head[^1]) && HasSpacesBetweenWords(next[0]) ? " " : "";
            buffer.Replace(new TextSpan(new(line, head.Length), new(line + 1, cut)), gap);
            places[i] = new(head.Length, head.Length + gap.Length, cut);
        }
        return places;
    }

    /// <summary>Sorts the lines of each selection, or the whole text when there is only a caret.</summary>
    public static Selections Sort(TextBuffer buffer, Selections selections)
    {
        // The empty line after the last line break is not a line of the file.
        var lines = buffer.LineCount > 1 && buffer[buffer.LineCount - 1].Length == 0 ? buffer.LineCount - 1 : buffer.LineCount;
        var isWhole = selections is { Count: 1, Main.IsEmpty: true };
        return buffer.Edit(selections, () =>
        {
            foreach (var (first, last) in isWhole ? [(0, lines - 1)] : Blocks(selections))
            {
                var sorted = Enumerable.Range(first, last - first + 1).Select(i => buffer[i]).Order(StringComparer.Ordinal);
                buffer.Replace(new TextSpan(new(first, 0), new(last, buffer[last].Length)), string.Join('\n', sorted));
            }
            return selections.Map(s => s.IsEmpty ? Selection.At(buffer.Clamp(s.Caret)) : new(new(s.Lines.First, 0), new(s.Lines.Last, buffer[s.Lines.Last].Length)));
        });
    }

    public static Selections TrimTrailingWhitespace(TextBuffer buffer, Selections selections)
        => EditLines(buffer, selections,
            from line in Enumerable.Range(0, buffer.LineCount)
            let kept = buffer[line].AsSpan().TrimEnd(" \t").Length
            where kept < buffer[line].Length
            select (new Position(line, kept), buffer[line].Length - kept, ""));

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

    /// <summary>The lines that the selections touch, from top to bottom. Selections that share a line are in one block.</summary>
    static List<LineBlock> Blocks(Selections selections, bool joinsNeighbors = false)
    {
        var blocks = new List<LineBlock>(selections.Count);
        foreach (var selection in selections)
        {
            var (first, last) = selection.Lines;
            if (blocks.Count > 0 && first <= blocks[^1].Last + (joinsNeighbors ? 1 : 0)) blocks[^1] = blocks[^1] with { Last = Math.Max(last, blocks[^1].Last) };
            else blocks.Add((first, last));
        }
        return blocks;
    }

    static IEnumerable<int> LinesOf(LineBlock block) => Enumerable.Range(block.First, block.Last - block.First + 1);

    /// <summary>The last block that starts at or above a line, or -1.</summary>
    static int IndexOf(List<LineBlock> blocks, int line)
    {
        var (low, high) = (0, blocks.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (blocks[middle].First <= line) low = middle + 1; else high = middle;
        }
        return low - 1;
    }

    /// <summary>For each block, how many lines the blocks above it have added or removed.</summary>
    static int[] LinesAbove(List<LineBlock> blocks, Func<LineBlock, int> count)
    {
        var above = new int[blocks.Count];
        for (var i = 1; i < above.Length; i++) above[i] = above[i - 1] + count(blocks[i - 1]);
        return above;
    }

    /// <summary>Makes at most one replacement in each line and keeps the selections on their text.</summary>
    static Selections EditLines(TextBuffer buffer, Selections selections, IEnumerable<(Position At, int Length, string Text)> edits) => buffer.Edit(selections, () =>
    {
        var changes = new Dictionary<int, TextChange>();
        foreach (var (at, length, text) in edits)
        {
            var span = new TextSpan(at, at with { Column = at.Column + length });
            changes[at.Line] = new(span, buffer.Replace(span, text));
        }
        return selections.Map(s =>
        {
            return new(Moved(s.Anchor), Moved(s.Caret));

            Position Moved(Position p)
            {
                if (!changes.TryGetValue(p.Line, out var change)) return p;
                // Inserted text pushes a caret. A selection that starts at the start of a line goes on doing so.
                var isPushed = p == change.Old.Start && change.Old.IsEmpty && (s.IsEmpty || p == s.Span.Start && p.Column > 0);
                return isPushed ? change.NewEnd : change.Map(p);
            }
        });
    });

    static bool HasSpacesBetweenWords(char c)
    {
        const char firstEastAsian = '\u2E80';
        return c < firstEastAsian;
    }
}
