using Tue.Text;

namespace Tue.Editing;

/// <summary>The width of every line in cells. A line is measured when it is first asked for and again only after an edit of it, because measuring all of a long Japanese text takes longer than a key press may.</summary>
sealed class LineWidths
{
    const int Unknown = -1;

    readonly TextBuffer _buffer;
    readonly List<int> _widths = [];
    int _tabSize;

    public LineWidths(TextBuffer buffer)
    {
        _buffer = buffer;
        buffer.Changed += OnChanged;
    }

    public int Of(int line, int tabSize)
    {
        if (tabSize != _tabSize || _widths.Count == 0)
        {
            _tabSize = tabSize;
            _widths.Clear();
            _widths.AddRange(Enumerable.Repeat(Unknown, _buffer.LineCount));
        }
        return _widths[line] is not Unknown and var known ? known : _widths[line] = CellText.Width(_buffer[line], tabSize);
    }

    void OnChanged(TextChange change)
    {
        if (_widths.Count == 0) return;
        var first = change.Old.Start.Line;
        if (change.LineDelta > 0) _widths.InsertRange(first, Enumerable.Repeat(Unknown, change.LineDelta));
        else _widths.RemoveRange(first, -change.LineDelta);
        for (var line = first; line <= change.NewEnd.Line; line++) _widths[line] = Unknown;
    }
}
