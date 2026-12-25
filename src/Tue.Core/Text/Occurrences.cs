namespace Tue.Text;

/// <summary>Looks for a text as it is, which may go over several lines.</summary>
/// <param name="isWord">Leaves out the text where it is only a part of a word.</param>
public sealed class Occurrences(string text, bool matchCase, bool isWord)
{
    readonly string[] _lines = text.Split('\n');
    readonly StringComparison _comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>The first one at or after a place. After the end of the buffer the search goes on at its start.</summary>
    public TextSpan? Next(TextBuffer buffer, Position from) => FirstFrom(buffer, from) ?? FirstFrom(buffer, default);

    public TextSpan? Previous(TextBuffer buffer, Position before)
    {
        var all = All(buffer).ToList();
        return all.Count == 0 ? null : all.FindLast(found => found.End <= before) is { IsEmpty: false } above ? above : all[^1];
    }

    public IEnumerable<TextSpan> All(TextBuffer buffer)
    {
        for (var from = default(Position); FirstFrom(buffer, from) is { } found; from = found.End) yield return found;
    }

    TextSpan? FirstFrom(TextBuffer buffer, Position from)
    {
        for (var line = from.Line; line + _lines.Length <= buffer.LineCount; line++)
            if (FirstIn(buffer, line, line == from.Line ? from.Column : 0) is { } found) return found;
        return null;
    }

    TextSpan? FirstIn(TextBuffer buffer, int line, int column)
    {
        var text = buffer[line];
        if (_lines.Length == 1)
        {
            for (; text.IndexOf(_lines[0], column, _comparison) is >= 0 and var at; column = at + 1)
                if (!isWord || Words.At(text, at) == (at, at + _lines[0].Length)) return new(new(line, at), new(line, at + _lines[0].Length));
            return null;
        }
        var start = text.Length - _lines[0].Length;
        if (start < column || !text.AsSpan(start).Equals(_lines[0], _comparison)) return null;
        var last = _lines.Length - 1;
        for (var i = 1; i < last; i++) if (!buffer[line + i].Equals(_lines[i], _comparison)) return null;
        return buffer[line + last].StartsWith(_lines[last], _comparison) ? new(new(line, start), new(line + last, _lines[last].Length)) : null;
    }
}
