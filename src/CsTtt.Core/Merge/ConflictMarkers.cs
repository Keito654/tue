namespace CsTtt.Merge;

/// <summary>Reads and writes the "&lt;&lt;&lt;&lt;&lt;&lt;&lt;" blocks that git leaves in a file with conflicts.</summary>
public static class ConflictMarkers
{
    const int Size = 7;

    /// <summary>Whether a line looks like the first or last line of a block.</summary>
    public static bool IsEdge(string line) => WidthOf(line, '<') >= Size || WidthOf(line, '>') >= Size;

    /// <summary>The number of markers at the start of a line, or 0 when the line is ordinary text.</summary>
    static int WidthOf(string line, char marker)
    {
        var width = line.AsSpan().IndexOfAnyExcept(marker);
        if (width < 0) width = line.Length;
        return width == line.Length || line[width] == ' ' ? width : 0;
    }

    /// <summary>Splits a file into the text with the current side of each block and the text with the incoming side.</summary>
    /// <returns>Both texts, where the blocks are in them, and the names written on the first block.</returns>
    public static (List<string> Ours, List<string> Theirs, List<(LineRange Ours, LineRange Theirs)> Open, string CurrentName, string IncomingName) Parse(IReadOnlyList<string> file, IReadOnlyList<string> current, IReadOnlyList<string> incoming)
    {
        file = WithoutByteOrderMarks(file);
        var (withOurs, withTheirs, open) = (new List<string>(file.Count), new List<string>(file.Count), new List<(LineRange, LineRange)>());
        var (currentName, incomingName) = ("", "");
        for (var i = 0; i < file.Count; i++)
        {
            if (Block(file, i, current, incoming) is not var (ours, theirs, end))
            {
                withOurs.Add(file[i]);
                withTheirs.Add(file[i]);
                continue;
            }
            if (currentName.Length + incomingName.Length == 0) (currentName, incomingName) = (file[i].Trim('<', ' '), file[end].Trim('>', ' '));
            var places = (new LineRange(withOurs.Count, withOurs.Count + ours.Count), new LineRange(withTheirs.Count, withTheirs.Count + theirs.Count));
            for (var line = ours.Start; line < ours.End; line++) withOurs.Add(file[line]);
            for (var line = theirs.Start; line < theirs.End; line++) withTheirs.Add(file[line]);
            // Git also reports a conflict when only the line breaks differ. There is nothing to choose then.
            if (!Same(file, ours, theirs)) open.Add(places);
            i = end;
        }
        return (withOurs, withTheirs, open, currentName, incomingName);
    }

    /// <summary>When a file starts with a conflict, git leaves the byte order mark of each side inside the block.</summary>
    static IReadOnlyList<string> WithoutByteOrderMarks(IReadOnlyList<string> file)
    {
        if (WidthOf(file[0], '<') < Size) return file;
        string[] lines = [.. file];
        for (var i = 1; i < lines.Length && WidthOf(lines[i - 1], '>') < Size; i++)
            if ("<|=".Any(marker => WidthOf(lines[i - 1], marker) >= Size)) lines[i] = lines[i].TrimStart('\uFEFF');
        return lines;
    }

    static (LineRange Ours, LineRange Theirs, int End)? Block(IReadOnlyList<string> file, int start, IReadOnlyList<string> current, IReadOnlyList<string> incoming)
    {
        var width = WidthOf(file[start], '<');
        if (width < Size) return null;
        var (ancestor, middles) = (-1, new List<int>());
        for (var i = start + 1; i < file.Count; i++)
        {
            if (WidthOf(file[i], '<') == width) return null;
            if (WidthOf(file[i], '|') == width && ancestor < 0 && middles.Count == 0) ancestor = i;
            else if (WidthOf(file[i], '=') == width) middles.Add(i);
            else if (WidthOf(file[i], '>') == width)
            {
                if (middles.Count == 0) return null;
                // A heading underlined with "=======" looks like the middle. The right one leaves text that both sides really have.
                var middle = middles.FirstOrDefault(m => Contains(current, file, Ours(m)) && Contains(incoming, file, new(m + 1, i)), middles[0]);
                return (Ours(middle), new(middle + 1, i), i);
            }
        }
        return null;

        LineRange Ours(int middle) => new(start + 1, ancestor < 0 ? middle : ancestor);
    }

    static bool Contains(IReadOnlyList<string> text, IReadOnlyList<string> file, LineRange part)
    {
        for (var at = 0; at + part.Count <= text.Count; at++)
        {
            var i = 0;
            while (i < part.Count && text[at + i] == file[part.Start + i]) i++;
            if (i == part.Count) return true;
        }
        return false;
    }

    static bool Same(IReadOnlyList<string> file, LineRange a, LineRange b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++) if (file[a.Start + i] != file[b.Start + i]) return false;
        return true;
    }

    /// <summary>Writes one block. Longer markers are used when the text contains lines that look like markers.</summary>
    public static IEnumerable<string> Write(IReadOnlyList<string> ours, IReadOnlyList<string> theirs, string currentName, string incomingName)
    {
        var width = ours.Concat(theirs).Select(line => "<|=>".Max(marker => WidthOf(line, marker))).Append(Size - 1).Max() + 1;
        yield return $"{new string('<', width)} {currentName}";
        foreach (var line in ours) yield return line;
        yield return new string('=', width);
        foreach (var line in theirs) yield return line;
        yield return $"{new string('>', width)} {incomingName}";
    }
}
