using Tue.Editing;
using Tue.Text;

namespace Tue.Markdown;

public enum InlineStyle { Bold, Italic, Strikethrough, Code }

public enum ListKind { Unordered, Ordered }

public readonly record struct ListLine(
    string QuotePrefix,
    string Indent,
    ListKind Kind,
    string Marker,
    char Delimiter,
    string AfterMarker,
    char? TaskCheck,
    int ContentColumn)
{
    public int MarkerStart => QuotePrefix.Length + Indent.Length;
    public int MarkerEnd => MarkerStart + Marker.Length + AfterMarker.Length;
    public int MarkerTotalWidth => Marker.Length + MarkdownEdits.IndentWidthOf(AfterMarker, 4);
    public bool IsTask => TaskCheck is not null;
    public int? Number => Kind == ListKind.Ordered ? int.Parse(Marker.AsSpan(0, Marker.Length - 1)) : null;
    public int IndentWidth(int tabSize = 4) => MarkdownEdits.IndentWidthOf(Indent, tabSize);
    public bool IsContentEmpty(string line) => ContentColumn >= line.Length || line.AsSpan(ContentColumn).IsWhiteSpace();

    public static bool TryParse(string line, out ListLine list)
    {
        list = default;
        var quoteLen = MarkdownEdits.QuotePrefixLength(line);
        var i = quoteLen;
        while (i < line.Length && line[i] is ' ' or '\t') i++;
        var markerStart = i;
        if (markerStart >= line.Length) return false;

        ListKind kind;
        string marker;
        char delimiter;
        int afterStart;
        var c = line[markerStart];
        if (c is '-' or '*' or '+')
        {
            if (markerStart + 1 >= line.Length || line[markerStart + 1] is not (' ' or '\t')) return false;
            if (MarkdownEdits.IsThematicBreakLine(line.AsSpan(markerStart))) return false;
            kind = ListKind.Unordered;
            marker = c switch { '-' => "-", '*' => "*", _ => "+" };
            delimiter = c;
            afterStart = markerStart + 1;
        }
        else if (char.IsAsciiDigit(c))
        {
            var digitEnd = markerStart;
            while (digitEnd < line.Length && char.IsAsciiDigit(line[digitEnd])) digitEnd++;
            var digits = digitEnd - markerStart;
            if (digits is < 1 or > 9 || digitEnd + 1 >= line.Length) return false;
            delimiter = line[digitEnd];
            if (delimiter is not ('.' or ')') || line[digitEnd + 1] is not (' ' or '\t')) return false;
            kind = ListKind.Ordered;
            marker = line[markerStart..(digitEnd + 1)];
            afterStart = digitEnd + 1;
        }
        else return false;

        var afterEnd = afterStart;
        while (afterEnd < line.Length && line[afterEnd] is ' ' or '\t') afterEnd++;

        char? taskCheck = null;
        var contentColumn = afterEnd;
        if (afterEnd + 3 <= line.Length && line[afterEnd] == '[' && line[afterEnd + 1] is ' ' or 'x' or 'X' && line[afterEnd + 2] == ']')
        {
            var afterBox = afterEnd + 3;
            if (afterBox == line.Length)
            {
                taskCheck = line[afterEnd + 1];
                contentColumn = afterBox;
            }
            else if (line[afterBox] is ' ' or '\t')
            {
                taskCheck = line[afterEnd + 1];
                contentColumn = afterBox + 1;
            }
        }

        list = new(line[..quoteLen], line[quoteLen..markerStart], kind, marker, delimiter, line[afterStart..afterEnd], taskCheck, contentColumn);
        return true;
    }
}

public static class MarkdownEdits
{
    enum ListCycle { Plain, Dash, Asterisk, Plus, OrderedDot, OrderedParen }
    enum PrecedingMatch { Shallower, SameOrShallower, Exact }

    readonly record struct PrefixEdit(int Start, int OldLength, string Text, bool PushAtStart = false);
    readonly record struct OrderedItem(int Line, ListLine List, int Expected, int BlockId);

    static readonly string[] InlineDelimiters = ["**", "*", "~~", "`"];

    public static bool[] NonProseLines(IReadOnlyList<string> lines)
    {
        var result = new bool[lines.Count];
        if (lines.Count == 0) return result;

        var start = 0;
        if (lines[0].AsSpan().TrimEnd(" \t").SequenceEqual("---"))
        {
            for (var i = 1; i < lines.Count; i++)
            {
                var trimmed = lines[i].AsSpan().TrimEnd(" \t");
                if (trimmed.SequenceEqual("---") || trimmed.SequenceEqual("..."))
                {
                    Array.Fill(result, true, 0, i + 1);
                    start = i + 1;
                    break;
                }
            }
        }

        var inFence = false;
        var fenceChar = '\0';
        var fenceLen = 0;
        var fenceQuoteDepth = 0;

        for (var i = start; i < lines.Count; i++)
        {
            var span = lines[i].AsSpan();
            var quoteLen = QuotePrefixLength(span);
            var quoteDepth = CountQuotes(span[..quoteLen]);

            if (inFence)
            {
                if (quoteDepth < fenceQuoteDepth) inFence = false;
                else
                {
                    result[i] = true;
                    if (quoteDepth == fenceQuoteDepth && IsClosingFence(span[quoteLen..], fenceChar, fenceLen)) inFence = false;
                    continue;
                }
            }

            if (TryOpenFence(span[quoteLen..], out var ch, out var len))
            {
                inFence = true;
                fenceChar = ch;
                fenceLen = len;
                fenceQuoteDepth = quoteDepth;
                result[i] = true;
            }
        }
        return result;
    }

    public static bool IsNonProse(IReadOnlyList<string> lines, int line)
        => line >= 0 && line < lines.Count && NonProseLines(lines)[line];

    public static Selections ToggleInline(TextBuffer buffer, Selections selections, InlineStyle style)
    {
        var delim = InlineDelimiters[(int)style];
        return buffer.EditEach(selections, selection =>
        {
            if (selection.IsEmpty)
            {
                var caret = selection.Caret;
                var emptyOuter = OutsideMarkerLength(buffer, TextSpan.At(caret), style, isEmpty: true);
                if (emptyOuter > 0)
                {
                    var outer = new TextSpan(caret with { Column = caret.Column - emptyOuter }, caret with { Column = caret.Column + emptyOuter });
                    buffer.Replace(outer, "");
                    return Selection.At(outer.Start);
                }

                var line = buffer[caret.Line];
                if (Words.At(line, caret.Column) is var (wordStart, wordEnd))
                {
                    var offset = caret.Column - wordStart;
                    var wordSpan = new TextSpan(new(caret.Line, wordStart), new(caret.Line, wordEnd));
                    var m = OutsideMarkerLength(buffer, wordSpan, style, isEmpty: false);
                    if (m > 0)
                    {
                        var outer = new TextSpan(new(caret.Line, wordStart - m), new(caret.Line, wordEnd + m));
                        buffer.Replace(outer, line[wordStart..wordEnd]);
                        return Selection.At(new(caret.Line, wordStart - m + offset));
                    }
                    buffer.Replace(wordSpan, delim + line[wordStart..wordEnd] + delim);
                    return Selection.At(new(caret.Line, wordStart + delim.Length + offset));
                }

                buffer.Replace(TextSpan.At(caret), delim + delim);
                return Selection.At(caret with { Column = caret.Column + delim.Length });
            }

            var work = selection.Span;
            if (work.Start.Line == work.End.Line)
            {
                var line = buffer[work.Start.Line];
                var s = work.Start.Column;
                var e = work.End.Column;
                while (s < e && line[s] is ' ' or '\t') s++;
                while (e > s && line[e - 1] is ' ' or '\t') e--;
                if (s < e) work = new(new(work.Start.Line, s), new(work.End.Line, e));
            }

            var outside = OutsideMarkerLength(buffer, work, style, isEmpty: false);
            if (outside > 0)
            {
                var outer = new TextSpan(work.Start with { Column = work.Start.Column - outside }, work.End with { Column = work.End.Column + outside });
                var innerEnd = buffer.Replace(outer, buffer.GetText(work));
                return selection.Over(new(outer.Start, innerEnd));
            }

            var inside = InsideMarkerLength(buffer, work, style);
            if (inside > 0)
            {
                var inner = new TextSpan(work.Start with { Column = work.Start.Column + inside }, work.End with { Column = work.End.Column - inside });
                var innerEnd = buffer.Replace(work, buffer.GetText(inner));
                return selection.Over(new(work.Start, innerEnd));
            }

            buffer.Replace(work, delim + buffer.GetText(work) + delim);
            var newStart = work.Start with { Column = work.Start.Column + delim.Length };
            var newEnd = work.Start.Line == work.End.Line ? work.End with { Column = work.End.Column + delim.Length } : work.End;
            return selection.Over(new(newStart, newEnd));
        });
    }

    public static Selections ChangeHeading(TextBuffer buffer, Selections selections, int delta)
    {
        if (delta == 0) return selections;
        var nonProse = NonProseLines(buffer.Lines);
        var edits = new Dictionary<int, PrefixEdit>();
        foreach (var line in TouchedLines(selections))
        {
            if (nonProse[line]) continue;
            var text = buffer[line];
            var quoteLen = QuotePrefixLength(text);
            if (TryParseHeading(text, quoteLen, out var hashStart, out var level, out var textStart))
            {
                if (delta > 0)
                {
                    if (level < 6) edits[line] = new(hashStart + level, 0, "#", PushAtStart: false);
                    else edits[line] = new(hashStart, textStart - hashStart, "");
                }
                else
                {
                    if (level > 1) edits[line] = new(hashStart + level - 1, 1, "");
                    else edits[line] = new(hashStart, textStart - hashStart, "");
                }
            }
            else if (delta > 0)
            {
                var spaces = 0;
                while (quoteLen + spaces < text.Length && text[quoteLen + spaces] == ' ' && spaces < 3) spaces++;
                edits[line] = new(quoteLen + spaces, 0, "# ", PushAtStart: true);
            }
        }
        return ApplyPrefixEdits(buffer, selections, edits);
    }

    public static Selections ToggleTaskList(TextBuffer buffer, Selections selections)
    {
        var nonProse = NonProseLines(buffer.Lines);
        var singleLines = new HashSet<int>();
        foreach (var s in selections)
            if (s.Lines is var (first, last) && first == last) singleLines.Add(first);

        var targets = new List<(int Line, bool IsList, ListLine List)>();
        foreach (var line in TouchedLines(selections))
        {
            if (nonProse[line]) continue;
            var text = buffer[line];
            var quoteLen = QuotePrefixLength(text);
            if (text.AsSpan(quoteLen).IsWhiteSpace() && !singleLines.Contains(line)) continue;
            var isList = ListLine.TryParse(text, out var list);
            targets.Add((line, isList, list));
        }
        if (targets.Count == 0) return selections;

        var edits = new Dictionary<int, PrefixEdit>();
        if (targets.Any(t => !t.IsList || !t.List.IsTask))
        {
            foreach (var (line, isList, list) in targets)
            {
                if (isList && list.IsTask) continue;
                if (isList) edits[line] = new(list.MarkerEnd, 0, "[ ] ", PushAtStart: true);
                else
                {
                    var text = buffer[line];
                    var at = QuotePrefixLength(text);
                    while (at < text.Length && text[at] is ' ' or '\t') at++;
                    edits[line] = new(at, 0, "- [ ] ", PushAtStart: true);
                }
            }
        }
        else
        {
            var allChecked = targets.All(t => t.List.TaskCheck is 'x' or 'X');
            var mark = allChecked ? " " : "x";
            foreach (var (line, _, list) in targets)
            {
                if (allChecked || list.TaskCheck == ' ')
                    edits[line] = new(list.MarkerEnd + 1, 1, mark);
            }
        }

        return ApplyPrefixEdits(buffer, selections, edits);
    }

    public static Selections ToggleList(TextBuffer buffer, Selections selections)
    {
        var nonProse = NonProseLines(buffer.Lines);
        var targets = new List<(int Line, bool IsList, ListLine List)>();
        foreach (var line in TouchedLines(selections))
        {
            if (nonProse[line]) continue;
            var text = buffer[line];
            var quoteLen = QuotePrefixLength(text);
            if (text.AsSpan(quoteLen).IsWhiteSpace()) continue;
            var isList = ListLine.TryParse(text, out var list);
            targets.Add((line, isList, list));
        }
        if (targets.Count == 0) return selections;

        var first = targets[0];
        var current = !first.IsList ? ListCycle.Plain : first.List switch
        {
            { Kind: ListKind.Unordered, Delimiter: '-' } => ListCycle.Dash,
            { Kind: ListKind.Unordered, Delimiter: '*' } => ListCycle.Asterisk,
            { Kind: ListKind.Unordered, Delimiter: '+' } => ListCycle.Plus,
            { Kind: ListKind.Ordered, Delimiter: '.' } => ListCycle.OrderedDot,
            _ => ListCycle.OrderedParen,
        };
        var next = (ListCycle)(((int)current + 1) % 6);

        var edits = new Dictionary<int, PrefixEdit>();
        var counters = new List<(int Indent, int NextNumber)>();
        var lastLine = -1;
        var lastQuoteDepth = -1;

        foreach (var (line, isList, list) in targets)
        {
            var text = buffer[line];
            var quoteLen = isList ? list.QuotePrefix.Length : QuotePrefixLength(text);
            var quoteDepth = CountQuotes(text.AsSpan(0, quoteLen));
            var indentEnd = quoteLen;
            while (indentEnd < text.Length && text[indentEnd] is ' ' or '\t') indentEnd++;
            var indentWidth = IndentWidthOf(text.AsSpan(quoteLen, indentEnd - quoteLen), 4);

            if (next is ListCycle.OrderedDot or ListCycle.OrderedParen)
            {
                if (lastLine >= 0 && (quoteDepth != lastQuoteDepth || HasNonBlankBetween(buffer, lastLine, line, nonProse)))
                    counters.Clear();
                while (counters.Count > 0 && counters[^1].Indent > indentWidth) counters.RemoveAt(counters.Count - 1);
                int number;
                if (counters.Count > 0 && counters[^1].Indent == indentWidth)
                {
                    number = counters[^1].NextNumber;
                    counters[^1] = (indentWidth, number + 1);
                }
                else
                {
                    number = 1;
                    counters.Add((indentWidth, 2));
                }
                var marker = $"{number}{(next == ListCycle.OrderedDot ? '.' : ')')} ";
                edits[line] = isList
                    ? new(list.MarkerStart, list.MarkerEnd - list.MarkerStart, marker)
                    : new(indentEnd, 0, marker, PushAtStart: true);
                (lastLine, lastQuoteDepth) = (line, quoteDepth);
            }
            else if (next == ListCycle.Plain)
            {
                if (isList) edits[line] = new(list.MarkerStart, list.MarkerEnd - list.MarkerStart, "");
            }
            else
            {
                var marker = next switch { ListCycle.Dash => "- ", ListCycle.Asterisk => "* ", _ => "+ " };
                edits[line] = isList
                    ? new(list.MarkerStart, list.MarkerEnd - list.MarkerStart, marker)
                    : new(indentEnd, 0, marker, PushAtStart: true);
            }
        }

        return ApplyPrefixEdits(buffer, selections, edits);
    }

    public static Selections RenumberLists(TextBuffer buffer, Selections selections)
    {
        var items = ScanOrderedLists(buffer.Lines, preserveBeforeLine: -1);
        if (items.Count == 0) return selections;

        var touchedBlocks = new HashSet<int>();
        var itemByLine = new Dictionary<int, OrderedItem>(items.Count);
        foreach (var item in items) itemByLine[item.Line] = item;

        foreach (var line in TouchedLines(selections))
            if (itemByLine.TryGetValue(line, out var item)) touchedBlocks.Add(item.BlockId);

        var renumberAll = touchedBlocks.Count == 0 && selections.All(s => s.IsEmpty);
        if (!renumberAll && touchedBlocks.Count == 0) return selections;

        var edits = new Dictionary<int, PrefixEdit>();
        foreach (var item in items)
        {
            if (!renumberAll && !touchedBlocks.Contains(item.BlockId)) continue;
            if (item.List.Number == item.Expected) continue;
            edits[item.Line] = new(item.List.MarkerStart, item.List.Marker.Length - 1, item.Expected.ToString());
        }
        return ApplyPrefixEdits(buffer, selections, edits);
    }

    public static Selections? TryEnter(TextBuffer buffer, Selections selections, Indentation indent, bool autoIndent, bool shift)
    {
        var initialNonProse = NonProseLines(buffer.Lines);
        var hasList = false;
        foreach (var s in selections)
        {
            var line = s.Span.Start.Line;
            if (!initialNonProse[line] && ListLine.TryParse(buffer[line], out _)) { hasList = true; break; }
        }
        if (!hasList) return null;

        return buffer.Edit(selections, () =>
        {
            var renumberSeeds = new List<int>();
            var result = buffer.EditEach(selections, selection =>
            {
                var span = selection.Span;
                var lineIndex = span.Start.Line;
                var nonProse = NonProseLines(buffer.Lines);
                if (nonProse[lineIndex] || !ListLine.TryParse(buffer[lineIndex], out var list))
                    return LineEdits.NewLine(buffer, new Selection(span.Start, span.End), indent, autoIndent).Main;

                if (span.Start.Column < list.ContentColumn)
                    return LineEdits.NewLine(buffer, new Selection(span.Start, span.End), indent, autoIndent).Main;

                if (shift)
                {
                    var cont = list.QuotePrefix + list.Indent + new string(' ', list.ContentColumn - list.MarkerStart);
                    return Selection.At(buffer.Replace(span, "\n" + cont));
                }

                if (selection.IsEmpty && list.IsContentEmpty(buffer[lineIndex]))
                {
                    renumberSeeds.Add(lineIndex);
                    if (list.Indent.Length == 0)
                    {
                        var remove = new TextSpan(new(lineIndex, list.QuotePrefix.Length), new(lineIndex, buffer[lineIndex].Length));
                        buffer.Replace(remove, "");
                        return Selection.At(new(lineIndex, list.QuotePrefix.Length));
                    }

                    var targetIndent = FindOutdentTarget(buffer.Lines, nonProse, lineIndex, list, indent);
                    var targetWidth = IndentWidthOf(targetIndent, indent.Size);
                    var sibling = FindPrecedingList(buffer.Lines, nonProse, lineIndex, CountQuotes(list.QuotePrefix), targetWidth, PrecedingMatch.Exact, indent.Size);
                    var marker = sibling switch
                    {
                        { Kind: ListKind.Ordered } ord => $"{ord.Number!.Value + 1}{ord.Delimiter}{ord.AfterMarker}",
                        { Kind: ListKind.Unordered } unord => $"{unord.Marker}{unord.AfterMarker}",
                        _ => list.Kind == ListKind.Ordered ? $"1{list.Delimiter}{list.AfterMarker}" : $"{list.Marker}{list.AfterMarker}",
                    };
                    var replacement = targetIndent + marker + (list.IsTask ? "[ ] " : "");
                    var end = buffer.Replace(new(new(lineIndex, list.QuotePrefix.Length), new(lineIndex, buffer[lineIndex].Length)), replacement);
                    return Selection.At(end);
                }

                var nextMarker = list.Kind == ListKind.Ordered
                    ? $"{list.Number!.Value + 1}{list.Delimiter}{list.AfterMarker}"
                    : $"{list.Marker}{list.AfterMarker}";
                var task = list.IsTask ? "[ ] " : "";
                var caret = buffer.Replace(span, "\n" + list.QuotePrefix + list.Indent + nextMarker + task);

                if (list.Kind == ListKind.Ordered)
                    RenumberSubsequentSiblings(buffer, lineIndex + 2, CountQuotes(list.QuotePrefix), list.IndentWidth(indent.Size), list.Delimiter, list.Number!.Value + 2, indent.Size);

                return Selection.At(caret);
            });

            if (renumberSeeds.Count > 0)
                result = RenumberAffectedBlocks(buffer, result, renumberSeeds, renumberSeeds.Min(), indent.Size);
            return result;
        });
    }

    public static Selections? TryIndent(TextBuffer buffer, Selections selections, Indentation indent, bool outdent)
    {
        var nonProse = NonProseLines(buffer.Lines);
        var blocks = LineBlocks(selections);
        var hasList = false;
        foreach (var (first, last) in blocks)
        {
            for (var line = first; line <= last; line++)
                if (!nonProse[line] && ListLine.TryParse(buffer[line], out _)) { hasList = true; break; }
            if (hasList) break;
        }
        if (!hasList) return null;

        var edits = new Dictionary<int, PrefixEdit>();
        var affectedLines = new List<int>();

        foreach (var (first, last) in blocks)
        {
            var minIndentLine = -1;
            var minIndentWidth = int.MaxValue;
            ListLine minList = default;
            for (var line = first; line <= last; line++)
            {
                if (nonProse[line] || !ListLine.TryParse(buffer[line], out var list)) continue;
                var w = list.IndentWidth(indent.Size);
                if (w < minIndentWidth)
                {
                    minIndentWidth = w;
                    minIndentLine = line;
                    minList = list;
                }
            }
            if (minIndentLine < 0) continue;

            if (!outdent)
            {
                var added = ComputeIndentAddition(buffer.Lines, nonProse, minIndentLine, minList, indent);
                var minQuoteDepth = CountQuotes(minList.QuotePrefix);
                for (var line = first; line <= last; line++)
                {
                    if (nonProse[line]) continue;
                    var text = buffer[line];
                    var quoteLen = QuotePrefixLength(text);
                    if (text.AsSpan(quoteLen).IsWhiteSpace() && first != last) continue;
                    if (CountQuotes(text.AsSpan(0, quoteLen)) != minQuoteDepth && !ListLine.TryParse(text, out _)) continue;
                    edits[line] = new(quoteLen, 0, added, PushAtStart: false);
                    affectedLines.Add(line);
                }
            }
            else
            {
                if (minIndentWidth > 0)
                {
                    var target = FindOutdentTarget(buffer.Lines, nonProse, minIndentLine, minList, indent);
                    var targetWidth = IndentWidthOf(target, indent.Size);
                    var removeWidth = Math.Max(0, minIndentWidth - targetWidth);
                    for (var line = first; line <= last; line++)
                    {
                        if (nonProse[line]) continue;
                        var text = buffer[line];
                        var quoteLen = QuotePrefixLength(text);
                        var remove = LeadingCharsForWidth(text.AsSpan(quoteLen), removeWidth, indent.Size);
                        if (remove > 0)
                        {
                            edits[line] = new(quoteLen, remove, "");
                            affectedLines.Add(line);
                        }
                    }
                }
                else
                {
                    for (var line = first; line <= last; line++)
                    {
                        if (nonProse[line]) continue;
                        var text = buffer[line];
                        var quoteLen = QuotePrefixLength(text);
                        var after = text.AsSpan(quoteLen);
                        var remove = after is ['\t', ..] ? 1 : Math.Min(indent.Size, CountLeadingSpaces(after));
                        if (remove > 0)
                        {
                            edits[line] = new(quoteLen, remove, "");
                            affectedLines.Add(line);
                        }
                    }
                }
            }
        }

        if (edits.Count == 0) return selections;

        return buffer.Edit(selections, () =>
        {
            var moved = ApplyPrefixEdits(buffer, selections, edits, pushLineStart: false);
            var earliest = affectedLines.Min();
            return RenumberAffectedBlocks(buffer, moved, affectedLines, earliest, indent.Size);
        });
    }

    public static Selections? TryBackspace(TextBuffer buffer, Selections selections, int tabSize = 4)
    {
        var nonProse = NonProseLines(buffer.Lines);
        var hasMatch = false;
        foreach (var s in selections)
        {
            if (s.IsEmpty && !nonProse[s.Caret.Line] && ListLine.TryParse(buffer[s.Caret.Line], out var list) && s.Caret.Column == list.ContentColumn)
            {
                hasMatch = true;
                break;
            }
        }
        if (!hasMatch) return null;

        return buffer.Edit(selections, () =>
        {
            var renumberLines = new List<int>();
            var result = buffer.EditEach(selections, s =>
            {
                var currentNonProse = NonProseLines(buffer.Lines);
                if (s.IsEmpty && !currentNonProse[s.Caret.Line] && ListLine.TryParse(buffer[s.Caret.Line], out var list) && s.Caret.Column == list.ContentColumn)
                {
                    if (list.IsTask)
                    {
                        var span = new TextSpan(new(s.Caret.Line, list.MarkerEnd), s.Caret);
                        buffer.Replace(span, "");
                        return Selection.At(span.Start);
                    }
                    else
                    {
                        var span = new TextSpan(new(s.Caret.Line, list.MarkerStart), s.Caret);
                        buffer.Replace(span, "");
                        if (list.Kind == ListKind.Ordered) renumberLines.Add(s.Caret.Line);
                        return Selection.At(span.Start);
                    }
                }

                if (!s.IsEmpty) return Selection.At(buffer.Replace(s.Span, ""));
                var caret = s.Caret;
                var target = caret.Column > 0 ? new Position(caret.Line, CellText.Previous(buffer[caret.Line], caret.Column))
                    : caret.Line > 0 ? new Position(caret.Line - 1, buffer[caret.Line - 1].Length)
                    : caret;
                return Selection.At(buffer.Replace(TextSpan.Between(target, caret), ""));
            });

            if (renumberLines.Count > 0)
            {
                var earliest = renumberLines.Min();
                var seeds = new List<int>(renumberLines.Count * 2);
                foreach (var line in renumberLines)
                {
                    seeds.Add(line);
                    if (line + 1 < buffer.LineCount) seeds.Add(line + 1);
                    if (line + 2 < buffer.LineCount) seeds.Add(line + 2);
                }
                result = RenumberAffectedBlocks(buffer, result, seeds, earliest, tabSize);
            }
            return result;
        });
    }

    public static Selections? TryPasteLink(TextBuffer buffer, Selections selections, string clipboardText)
    {
        var url = clipboardText.Trim();
        if (!IsHttpUrl(url)) return null;

        var nonProse = NonProseLines(buffer.Lines);
        foreach (var s in selections)
        {
            if (s.IsEmpty || s.Span.Start.Line != s.Span.End.Line || nonProse[s.Span.Start.Line]) return null;
            var selected = buffer.GetText(s.Span);
            if (selected.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || selected.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return null;
        }

        return buffer.EditEach(selections, s =>
        {
            var text = buffer.GetText(s.Span);
            return Selection.At(buffer.Replace(s.Span, $"[{text}]({url})"));
        });
    }

    internal static int QuotePrefixLength(ReadOnlySpan<char> line)
    {
        var i = 0;
        while (i < line.Length)
        {
            var j = i;
            while (j < line.Length && line[j] is ' ' or '\t') j++;
            if (j >= line.Length || line[j] != '>') break;
            i = j + 1;
            if (i < line.Length && line[i] is ' ' or '\t') i++;
        }
        return i;
    }

    internal static int CountQuotes(ReadOnlySpan<char> prefix)
    {
        var count = 0;
        foreach (var c in prefix) if (c == '>') count++;
        return count;
    }

    internal static int IndentWidthOf(ReadOnlySpan<char> indent, int tabSize)
    {
        var width = 0;
        foreach (var c in indent) width += c == '\t' ? tabSize - width % tabSize : 1;
        return width;
    }

    internal static bool TryParseHeading(string line, int quoteLen, out int hashStart, out int level, out int textStart)
    {
        hashStart = 0;
        level = 0;
        textStart = 0;
        var i = quoteLen;
        var spaces = 0;
        while (i < line.Length && line[i] == ' ' && spaces < 3) { i++; spaces++; }
        hashStart = i;
        while (i < line.Length && line[i] == '#' && i - hashStart < 7) i++;
        level = i - hashStart;
        if (level is < 1 or > 6 || (i < line.Length && line[i] is not (' ' or '\t'))) return false;
        while (i < line.Length && line[i] is ' ' or '\t') i++;
        textStart = i;
        return true;
    }

    internal static bool IsThematicBreakLine(ReadOnlySpan<char> content)
    {
        var trimmed = content.Trim(" \t");
        if (trimmed.Length < 3) return false;
        var ch = trimmed[0];
        if (ch is not ('-' or '*' or '_')) return false;
        var count = 0;
        foreach (var c in trimmed)
        {
            if (c == ch) count++;
            else if (c is not (' ' or '\t')) return false;
        }
        return count >= 3;
    }

    static bool TryOpenFence(ReadOnlySpan<char> afterQuote, out char fenceChar, out int fenceLen)
    {
        fenceChar = '\0';
        fenceLen = 0;
        var i = 0;
        while (i < afterQuote.Length && afterQuote[i] is ' ' or '\t') i++;
        if (i >= afterQuote.Length || afterQuote[i] is not ('`' or '~')) return false;
        var ch = afterQuote[i];
        var start = i;
        while (i < afterQuote.Length && afterQuote[i] == ch) i++;
        var len = i - start;
        if (len < 3) return false;
        if (ch == '`' && afterQuote[i..].Contains('`')) return false;
        fenceChar = ch;
        fenceLen = len;
        return true;
    }

    static bool IsClosingFence(ReadOnlySpan<char> afterQuote, char fenceChar, int minLen)
    {
        var i = 0;
        while (i < afterQuote.Length && afterQuote[i] is ' ' or '\t') i++;
        var start = i;
        while (i < afterQuote.Length && afterQuote[i] == fenceChar) i++;
        if (i - start < minLen) return false;
        return afterQuote[i..].Trim(" \t").IsEmpty;
    }

    static int CountLeft(string line, int column, char ch)
    {
        var i = column;
        while (i > 0 && line[i - 1] == ch) i--;
        return column - i;
    }

    static int CountRight(string line, int column, char ch)
    {
        var i = column;
        while (i < line.Length && line[i] == ch) i++;
        return i - column;
    }

    static int OutsideMarkerLength(TextBuffer buffer, TextSpan span, InlineStyle style, bool isEmpty)
    {
        var startLine = buffer[span.Start.Line];
        var endLine = buffer[span.End.Line];
        return style switch
        {
            InlineStyle.Bold => CountLeft(startLine, span.Start.Column, '*') >= 2 && CountRight(endLine, span.End.Column, '*') >= 2 ? 2 : 0,
            InlineStyle.Italic => CountLeft(startLine, span.Start.Column, '*') % 2 == 1 && CountRight(endLine, span.End.Column, '*') % 2 == 1 ? 1 : 0,
            InlineStyle.Strikethrough => startLine.AsSpan(0, span.Start.Column).EndsWith("~~") && endLine.AsSpan(span.End.Column).StartsWith("~~") ? 2 : 0,
            InlineStyle.Code => CountLeft(startLine, span.Start.Column, '`') is > 0 and var left && left == CountRight(endLine, span.End.Column, '`') && (!isEmpty || left < 3) ? left : 0,
            _ => 0,
        };
    }

    static int InsideMarkerLength(TextBuffer buffer, TextSpan span, InlineStyle style)
    {
        var startLine = buffer[span.Start.Line];
        var endLine = buffer[span.End.Line];
        var maxLen = span.Start.Line == span.End.Line ? span.End.Column - span.Start.Column : int.MaxValue;
        switch (style)
        {
            case InlineStyle.Bold:
            {
                var lead = Math.Min(CountRight(startLine, span.Start.Column, '*'), maxLen);
                var trail = Math.Min(CountLeft(endLine, span.End.Column, '*'), maxLen);
                return lead >= 2 && trail >= 2 && maxLen >= 4 ? 2 : 0;
            }
            case InlineStyle.Italic:
            {
                var lead = Math.Min(CountRight(startLine, span.Start.Column, '*'), maxLen);
                var trail = Math.Min(CountLeft(endLine, span.End.Column, '*'), maxLen);
                return lead % 2 == 1 && trail % 2 == 1 && maxLen >= 2 ? 1 : 0;
            }
            case InlineStyle.Strikethrough:
                return maxLen >= 4 && startLine.AsSpan(span.Start.Column).StartsWith("~~") && endLine.AsSpan(0, span.End.Column).EndsWith("~~") ? 2 : 0;
            case InlineStyle.Code:
            {
                var lead = Math.Min(CountRight(startLine, span.Start.Column, '`'), maxLen);
                var trail = Math.Min(CountLeft(endLine, span.End.Column, '`'), maxLen);
                return lead > 0 && lead == trail && maxLen >= 2 * lead ? lead : 0;
            }
            default:
                return 0;
        }
    }

    static List<(int First, int Last)> LineBlocks(Selections selections)
    {
        var blocks = new List<(int First, int Last)>(selections.Count);
        foreach (var s in selections)
        {
            var (first, last) = s.Lines;
            if (blocks.Count > 0 && first <= blocks[^1].Last) blocks[^1] = (blocks[^1].First, Math.Max(last, blocks[^1].Last));
            else blocks.Add((first, last));
        }
        return blocks;
    }

    static IEnumerable<int> TouchedLines(Selections selections)
    {
        foreach (var (first, last) in LineBlocks(selections))
            for (var line = first; line <= last; line++) yield return line;
    }

    static Selections ApplyPrefixEdits(TextBuffer buffer, Selections selections, Dictionary<int, PrefixEdit> edits, bool pushLineStart = true)
    {
        if (edits.Count == 0) return selections;
        return buffer.Edit(selections, () =>
        {
            var changes = new Dictionary<int, (TextChange Change, bool PushAtStart)>(edits.Count);
            foreach (var (line, edit) in edits)
            {
                var span = new TextSpan(new(line, edit.Start), new(line, edit.Start + edit.OldLength));
                changes[line] = (new(span, buffer.Replace(span, edit.Text)), edit.PushAtStart);
            }
            return selections.Map(s =>
            {
                return new(Moved(s.Anchor), Moved(s.Caret));

                Position Moved(Position p)
                {
                    if (!changes.TryGetValue(p.Line, out var entry)) return p;
                    var (change, push) = entry;
                    if (p == change.Old.Start && change.Old.IsEmpty)
                    {
                        var shouldPush = push || (pushLineStart ? s.IsEmpty : s.IsEmpty || p == s.Span.Start && p.Column > 0);
                        return shouldPush ? change.NewEnd : p;
                    }
                    return change.Map(p);
                }
            });
        });
    }

    static bool HasNonBlankBetween(TextBuffer buffer, int lineA, int lineB, bool[] nonProse)
    {
        for (var i = lineA + 1; i < lineB; i++)
        {
            if (nonProse[i]) return true;
            var text = buffer[i];
            if (!text.AsSpan(QuotePrefixLength(text)).IsWhiteSpace()) return true;
        }
        return false;
    }

    static List<OrderedItem> ScanOrderedLists(IReadOnlyList<string> lines, int preserveBeforeLine, int tabSize = 4)
    {
        var nonProse = NonProseLines(lines);
        var items = new List<OrderedItem>();
        var stack = new List<(int Indent, ListKind Kind, char Delimiter, int NextNumber, int BlockId)>();
        var activeQuoteDepth = -1;
        var consecutiveBlanks = 0;
        var nextBlockId = 0;
        var wasNonProse = false;

        for (var i = 0; i < lines.Count; i++)
        {
            if (nonProse[i])
            {
                if (!wasNonProse && stack.Count > 0)
                {
                    var fenceSpan = lines[i].AsSpan();
                    var fenceQuoteLen = QuotePrefixLength(fenceSpan);
                    var fenceQuoteDepth = CountQuotes(fenceSpan[..fenceQuoteLen]);
                    if (fenceQuoteDepth != activeQuoteDepth) stack.Clear();
                    else
                    {
                        var fenceIndent = LeadingIndentWidth(fenceSpan[fenceQuoteLen..], tabSize);
                        while (stack.Count > 0 && stack[^1].Indent >= fenceIndent) stack.RemoveAt(stack.Count - 1);
                    }
                }
                wasNonProse = true;
                continue;
            }
            wasNonProse = false;

            var line = lines[i];
            var quoteLen = QuotePrefixLength(line);
            var quoteDepth = CountQuotes(line.AsSpan(0, quoteLen));
            var afterQuote = line.AsSpan(quoteLen);

            if (afterQuote.IsWhiteSpace())
            {
                if (stack.Count > 0)
                {
                    if (quoteDepth != activeQuoteDepth || ++consecutiveBlanks >= 2) stack.Clear();
                }
                continue;
            }

            if (stack.Count > 0 && quoteDepth != activeQuoteDepth) stack.Clear();
            consecutiveBlanks = 0;

            if (ListLine.TryParse(line, out var list))
            {
                var indentW = list.IndentWidth(tabSize);
                if (stack.Count == 0) activeQuoteDepth = quoteDepth;
                while (stack.Count > 0 && stack[^1].Indent > indentW) stack.RemoveAt(stack.Count - 1);

                var blockId = stack.Count > 0 ? stack[0].BlockId : nextBlockId++;
                if (stack.Count > 0 && stack[^1].Indent == indentW)
                {
                    if (stack[^1].Kind == list.Kind && stack[^1].Delimiter == list.Delimiter)
                    {
                        var expected = stack[^1].NextNumber;
                        if (list.Kind == ListKind.Ordered)
                        {
                            items.Add(new(i, list, expected, blockId));
                            stack[^1] = (indentW, list.Kind, list.Delimiter, expected + 1, blockId);
                        }
                    }
                    else
                    {
                        stack.RemoveAt(stack.Count - 1);
                        var startNum = list.Kind == ListKind.Ordered && i < preserveBeforeLine ? list.Number!.Value : 1;
                        if (list.Kind == ListKind.Ordered) items.Add(new(i, list, startNum, blockId));
                        stack.Add((indentW, list.Kind, list.Delimiter, startNum + 1, blockId));
                    }
                }
                else
                {
                    var startNum = list.Kind == ListKind.Ordered && i < preserveBeforeLine ? list.Number!.Value : 1;
                    if (list.Kind == ListKind.Ordered) items.Add(new(i, list, startNum, blockId));
                    stack.Add((indentW, list.Kind, list.Delimiter, startNum + 1, blockId));
                }
            }
            else
            {
                var indentW = LeadingIndentWidth(afterQuote, tabSize);
                while (stack.Count > 0 && stack[^1].Indent >= indentW) stack.RemoveAt(stack.Count - 1);
            }
        }
        return items;
    }

    static Selections RenumberAffectedBlocks(TextBuffer buffer, Selections selections, IEnumerable<int> seedLines, int preserveBeforeLine, int tabSize)
    {
        var items = ScanOrderedLists(buffer.Lines, preserveBeforeLine, tabSize);
        if (items.Count == 0) return selections;

        var blockRanges = new Dictionary<int, (int Start, int End)>();
        foreach (var item in items)
        {
            blockRanges[item.BlockId] = blockRanges.TryGetValue(item.BlockId, out var range)
                ? (Math.Min(range.Start, item.Line), Math.Max(range.End, item.Line))
                : (item.Line, item.Line);
        }

        var touchedBlocks = new HashSet<int>();
        foreach (var seed in seedLines)
        {
            foreach (var (blockId, (start, end)) in blockRanges)
                if (seed >= start - 2 && seed <= end + 2) touchedBlocks.Add(blockId);
        }
        if (touchedBlocks.Count == 0) return selections;

        var edits = new Dictionary<int, PrefixEdit>();
        foreach (var item in items)
        {
            if (!touchedBlocks.Contains(item.BlockId)) continue;
            if (item.List.Number == item.Expected) continue;
            edits[item.Line] = new(item.List.MarkerStart, item.List.Marker.Length - 1, item.Expected.ToString());
        }
        return ApplyPrefixEdits(buffer, selections, edits);
    }

    static void RenumberSubsequentSiblings(TextBuffer buffer, int startLine, int quoteDepth, int indentWidth, char delimiter, int nextNumber, int tabSize)
    {
        var nonProse = NonProseLines(buffer.Lines);
        var blanks = 0;
        var wasNonProse = false;
        for (var i = startLine; i < buffer.LineCount; i++)
        {
            if (nonProse[i])
            {
                if (!wasNonProse)
                {
                    var fenceSpan = buffer[i].AsSpan();
                    var qLen = QuotePrefixLength(fenceSpan);
                    if (CountQuotes(fenceSpan[..qLen]) != quoteDepth) break;
                    if (LeadingIndentWidth(fenceSpan[qLen..], tabSize) <= indentWidth) break;
                }
                wasNonProse = true;
                continue;
            }
            wasNonProse = false;

            var line = buffer[i];
            var quoteLen = QuotePrefixLength(line);
            var qDepth = CountQuotes(line.AsSpan(0, quoteLen));
            var afterQuote = line.AsSpan(quoteLen);

            if (afterQuote.IsWhiteSpace())
            {
                if (qDepth != quoteDepth || ++blanks >= 2) break;
                continue;
            }
            if (qDepth != quoteDepth) break;
            blanks = 0;

            if (ListLine.TryParse(line, out var list))
            {
                var w = list.IndentWidth(tabSize);
                if (w < indentWidth) break;
                if (w > indentWidth) continue;
                if (list.Kind != ListKind.Ordered || list.Delimiter != delimiter) break;
                if (list.Number != nextNumber)
                {
                    var span = new TextSpan(new(i, list.MarkerStart), new(i, list.MarkerStart + list.Marker.Length - 1));
                    buffer.Replace(span, nextNumber.ToString());
                }
                nextNumber++;
            }
            else if (LeadingIndentWidth(afterQuote, tabSize) <= indentWidth) break;
        }
    }

    static string ComputeIndentAddition(IReadOnlyList<string> lines, bool[] nonProse, int lineIndex, ListLine current, Indentation indent)
    {
        if (indent.UseTabs) return "\t";
        var curWidth = current.IndentWidth(indent.Size);
        var prev = FindPrecedingList(lines, nonProse, lineIndex, CountQuotes(current.QuotePrefix), curWidth, PrecedingMatch.SameOrShallower, indent.Size);
        if (prev is { } parent)
            return new string(' ', parent.IndentWidth(indent.Size) == curWidth ? parent.MarkerTotalWidth : current.MarkerTotalWidth);
        return new string(' ', indent.Size);
    }

    static string FindOutdentTarget(IReadOnlyList<string> lines, bool[] nonProse, int lineIndex, ListLine current, Indentation indent)
    {
        var curWidth = current.IndentWidth(indent.Size);
        var shallower = FindPrecedingList(lines, nonProse, lineIndex, CountQuotes(current.QuotePrefix), curWidth, PrecedingMatch.Shallower, indent.Size);
        if (shallower is { } parent) return parent.Indent;
        if (current.Indent.EndsWith('\t')) return current.Indent[..^1];
        var spaces = 0;
        while (spaces < indent.Size && spaces < current.Indent.Length && current.Indent[current.Indent.Length - 1 - spaces] == ' ') spaces++;
        return spaces > 0 ? current.Indent[..^spaces] : "";
    }

    static ListLine? FindPrecedingList(IReadOnlyList<string> lines, bool[] nonProse, int lineIndex, int quoteDepth, int targetWidth, PrecedingMatch match, int tabSize)
    {
        var blanks = 0;
        var stopIndent = match == PrecedingMatch.Shallower ? targetWidth - 1 : targetWidth;
        for (var i = lineIndex - 1; i >= 0; i--)
        {
            if (nonProse[i]) return null;
            var line = lines[i];
            var quoteLen = QuotePrefixLength(line);
            var qDepth = CountQuotes(line.AsSpan(0, quoteLen));
            var afterQuote = line.AsSpan(quoteLen);
            if (afterQuote.IsWhiteSpace())
            {
                if (qDepth != quoteDepth || ++blanks >= 2) return null;
                continue;
            }
            if (qDepth != quoteDepth) return null;
            blanks = 0;

            if (ListLine.TryParse(line, out var list))
            {
                var w = list.IndentWidth(tabSize);
                if (match == PrecedingMatch.Exact)
                {
                    if (w == targetWidth) return list;
                    if (w < targetWidth) return null;
                }
                else if (match == PrecedingMatch.SameOrShallower ? w <= targetWidth : w < targetWidth)
                {
                    return list;
                }
            }
            else if (LeadingIndentWidth(afterQuote, tabSize) <= stopIndent)
            {
                return null;
            }
        }
        return null;
    }

    static int LeadingIndentWidth(ReadOnlySpan<char> span, int tabSize)
    {
        var i = 0;
        while (i < span.Length && span[i] is ' ' or '\t') i++;
        return IndentWidthOf(span[..i], tabSize);
    }

    static int CountLeadingSpaces(ReadOnlySpan<char> span)
    {
        var i = 0;
        while (i < span.Length && span[i] == ' ') i++;
        return i;
    }

    static int LeadingCharsForWidth(ReadOnlySpan<char> span, int targetWidth, int tabSize)
    {
        var width = 0;
        var chars = 0;
        while (chars < span.Length && width < targetWidth)
        {
            if (span[chars] == ' ') { width++; chars++; }
            else if (span[chars] == '\t') { width += tabSize - width % tabSize; chars++; }
            else break;
        }
        return chars;
    }

    static bool IsHttpUrl(string text)
    {
        if (text.Length == 0) return false;
        foreach (var c in text) if (char.IsWhiteSpace(c)) return false;
        if (!text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return false;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }
}
