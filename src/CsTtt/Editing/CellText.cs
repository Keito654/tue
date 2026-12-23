using System.Globalization;
using System.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;

namespace CsTtt.Editing;

/// <summary>Converts between UTF-16 columns and terminal cells. Every caret, click and selection goes through here.</summary>
static class CellText
{
    /// <summary>Walks the characters a reader sees: combining marks and emoji sequences stay in one piece.</summary>
    public ref struct Walker(ReadOnlySpan<char> text, int tabSize)
    {
        readonly ReadOnlySpan<char> _text = text;
        int _next;
        int _nextCell;

        public int Column { get; private set; }
        public int Cell { get; private set; }
        public int Width { get; private set; }
        public readonly int EndColumn => _next;
        public readonly ReadOnlySpan<char> Element => _text[Column.._next];

        public bool MoveNext()
        {
            if (_next >= _text.Length) return false;
            (Column, Cell) = (_next, _nextCell);
            var rest = _text[_next..];
            _next += rest.Length > 1 && rest[1] >= 0x300 ? StringInfo.GetNextTextElementLength(rest) : 1;
            Width = rest[0] == '\t' ? tabSize - Cell % tabSize : WidthOf(Element);
            _nextCell += Width;
            return true;
        }
    }

    public static int WidthOf(ReadOnlySpan<char> element)
    {
        if (element.Length == 1 && element[0] is >= ' ' and < '\x7f') return 1;
        return Math.Max(1, TerminalTextUtility.GetWidth(element, TerminalWideRuneResolvers.Default));
    }

    public static int Width(string line, int tabSize) => CellAt(line, line.Length, tabSize);

    /// <summary>The cell where the character at <paramref name="column"/> starts.</summary>
    public static int CellAt(string line, int column, int tabSize)
    {
        if (!line.AsSpan(0, Math.Min(column, line.Length)).ContainsAnyExceptInRange(' ', '~')) return Math.Min(column, line.Length);
        var walker = new Walker(line, tabSize);
        while (walker.MoveNext())
            if (column < walker.EndColumn) return walker.Cell;
        return walker.Cell + walker.Width;
    }

    /// <summary>The column of the character covering <paramref name="cell"/>.</summary>
    /// <param name="nearest">Picks the following column when the cell is in the right half of a wide character.</param>
    public static int ColumnAt(string line, int cell, int tabSize, bool nearest = false)
    {
        var walker = new Walker(line, tabSize);
        while (walker.MoveNext())
            if (cell < walker.Cell + walker.Width)
                return nearest && (cell - walker.Cell) * 2 >= walker.Width && walker.Width > 1 ? walker.EndColumn : walker.Column;
        return line.Length;
    }

    public static int Next(string line, int column)
        => column >= line.Length ? line.Length : column + StringInfo.GetNextTextElementLength(line.AsSpan(column));

    public static int Previous(string line, int column) => TerminalTextUtility.GetPreviousTextElementIndex(line, column);

    /// <summary>What to draw for one element. Control characters would otherwise reach the real terminal.</summary>
    public static ReadOnlySpan<char> Visible(ReadOnlySpan<char> element) => element[0] switch
    {
        < ' ' => ControlPictures.AsSpan(element[0], 1),
        '\x7f' => "␡",
        >= '\x80' and < '\xa0' => "�",
        _ when element.Length == 1 && char.IsSurrogate(element[0]) => "�",
        _ when TerminalTextUtility.GetWidth(element, TerminalWideRuneResolvers.Default) == 0 => "·",
        _ => element,
    };

    static readonly string ControlPictures = string.Concat(Enumerable.Range(0x2400, 32).Select(c => ((char)c).ToString()));

    /// <summary>Shortens text to a number of cells, ending in "…" when something was cut.</summary>
    public static string Fit(string text, int cells)
    {
        if (cells <= 0) return "";
        if (Width(text, 4) <= cells) return text;
        return text[..ColumnAt(text, cells - 1, 4)] + "…";
    }

    public static bool HasWideRune(string text) => text.EnumerateRunes().Any(r => TerminalTextUtility.GetRuneWidth(r, TerminalWideRuneResolvers.Default) > 1);
}
