using System.Globalization;
using System.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Editing;

static class CellText
{
    static readonly byte[] BmpWidths = new byte[65536];

    internal static int BmpRawWidth(char c)
    {
        var cached = BmpWidths[c];
        if (cached != 0) return cached - 1;
        Span<char> one = stackalloc char[1];
        one[0] = c;
        var w = TerminalTextUtility.GetWidth(one, TerminalWideRuneResolvers.Default);
        var stored = (byte)(w <= 0 ? 1 : w == 1 ? 2 : 3);
        BmpWidths[c] = stored;
        return stored - 1;
    }

    static bool IsStandaloneNext(char c1)
        => c1 < 0x300 || (c1 is >= '\u3040' and <= '\u9FFF' and not '\u3099' and not '\u309A' or >= '\u3000' and <= '\u3029');

    public ref struct Walker(ReadOnlySpan<char> text, int tabSize)
    {
        readonly ReadOnlySpan<char> _text = text;
        int _next;
        int _nextCell;

        public int Column { get; private set; }
        public int Cell { get; private set; }
        public int Width { get; private set; }
        public readonly int EndColumn => _next;
        public readonly int EndCell => _nextCell;
        public readonly ReadOnlySpan<char> Element => _text[Column.._next];

        public bool MoveNext()
        {
            if (_next >= _text.Length) return false;
            (Column, Cell) = (_next, _nextCell);
            var rest = _text[_next..];
            var c0 = rest[0];
            if (c0 is >= ' ' and < '\x7f' && (rest.Length == 1 || IsStandaloneNext(rest[1])))
            {
                _next++;
                Width = 1;
                _nextCell++;
                return true;
            }
            var len = LengthAt(rest);
            _next += len;
            Width = c0 == '\t' ? tabSize - Cell % tabSize
                : len == 1 && !char.IsSurrogate(c0) ? Math.Max(1, BmpRawWidth(c0))
                : WidthOf(Element);
            _nextCell += Width;
            return true;
        }
    }

    static int LengthAt(ReadOnlySpan<char> text)
    {
        if (text.Length < 2) return 1;
        var c0 = text[0];
        var c1 = text[1];
        if (!char.IsSurrogate(c0) && c0 != '\u200D' && !(c0 is >= '\u0600' and < '\u0E00') && IsStandaloneNext(c1)) return 1;
        var length = StringInfo.GetNextTextElementLength(text);
        // Unicode joins half-width voicing marks to the kana before them, but terminals give them a cell of their own.
        var mark = text[1..length].IndexOfAny('\uFF9E', '\uFF9F');
        return mark < 0 ? length : mark + 1;
    }

    public static int WidthOf(ReadOnlySpan<char> element)
    {
        if (element.Length == 1)
        {
            var c = element[0];
            if (c is >= ' ' and < '\x7f') return 1;
            if (!char.IsSurrogate(c)) return Math.Max(1, BmpRawWidth(c));
        }
        return Math.Max(1, TerminalTextUtility.GetWidth(element, TerminalWideRuneResolvers.Default));
    }

    /// <summary>Whether a text is a single character that fills exactly one cell.</summary>
    public static bool IsOneCell(string text)
        => text.EnumerateRunes().Count() == 1 && !char.IsControl(text[0]) && TerminalTextUtility.GetWidth(text, TerminalWideRuneResolvers.Default) == 1;

    public static int Width(ReadOnlySpan<char> line, int tabSize) => CellAt(line, line.Length, tabSize);

    public static int CellAt(ReadOnlySpan<char> line, int column, int tabSize)
    {
        if (!line[..Math.Min(column, line.Length)].ContainsAnyExceptInRange(' ', '~')) return Math.Min(column, line.Length);
        var walker = new Walker(line, tabSize);
        while (walker.MoveNext())
            if (column < walker.EndColumn) return walker.Cell;
        return walker.Cell + walker.Width;
    }

    public static int ColumnAt(ReadOnlySpan<char> line, int cell, int tabSize, bool nearest = false)
    {
        var walker = new Walker(line, tabSize);
        while (walker.MoveNext())
            if (cell < walker.Cell + walker.Width)
                return nearest && (cell - walker.Cell) * 2 >= walker.Width && walker.Width > 1 ? walker.EndColumn : walker.Column;
        return line.Length;
    }

    public static int Next(string line, int column)
        => column >= line.Length ? line.Length : column + LengthAt(line.AsSpan(column));

    public static int Previous(string line, int column)
    {
        var at = TerminalTextUtility.GetPreviousTextElementIndex(line, column);
        while (at + LengthAt(line.AsSpan(at)) is var next && next < column) at = next;
        return at;
    }

    public static int Snap(string line, int column, bool forward)
    {
        if (column <= 0 || column >= line.Length || line[column] < 0x300) return column;
        var walker = new Walker(line, 4);
        while (walker.MoveNext())
            if (column < walker.EndColumn) return column == walker.Column ? column : forward ? walker.EndColumn : walker.Column;
        return line.Length;
    }

    /// <summary>Draws text one character at a time. <see cref="CellBuffer.WriteText(int, int, ReadOnlySpan{char}, Style)"/> measures half-width kana differently from terminals.</summary>
    public static void Write(this CellBuffer buffer, int x, int y, string text, Style style, params ReadOnlySpan<StyledSpan> spans)
    {
        var walker = new Walker(text, 4);
        while (walker.MoveNext())
        {
            var shown = style;
            foreach (var span in spans) if (span.Start <= walker.Column && walker.Column < span.End) shown |= span.Style;
            var element = walker.Element;
            if (element.Length == 1 && element[0] is var c && c >= ' ' && c != '\x7f' && !(c is >= '\x80' and < '\xa0') && !char.IsSurrogate(c) && (c < '\x7f' || BmpRawWidth(c) > 0))
                buffer.SetCell(x + walker.Cell, y, new Rune(c), shown);
            else buffer.WriteText(x + walker.Cell, y, Visible(element), shown);
        }
    }

    /// <summary>What to draw for one element. Control characters would otherwise reach the real terminal.</summary>
    public static ReadOnlySpan<char> Visible(ReadOnlySpan<char> element)
        => element.Length == 1 && element[0] is >= ' ' and < '\x7f' ? element : element[0] switch
    {
        < ' ' => ControlPictures.AsSpan(element[0], 1),
        '\x7f' => "␡",
        >= '\x80' and < '\xa0' => "�",
        _ when element.Length == 1 && char.IsSurrogate(element[0]) => "�",
        _ when (element.Length == 1 && !char.IsSurrogate(element[0]) ? BmpRawWidth(element[0]) : TerminalTextUtility.GetWidth(element, TerminalWideRuneResolvers.Default)) == 0 => "·",
        _ => element,
    };

    static readonly string ControlPictures = string.Concat(Enumerable.Range(0x2400, 32).Select(c => ((char)c).ToString()));

    public static string Fit(string text, int cells)
    {
        if (cells <= 0) return "";
        if (Width(text, 4) <= cells) return text;
        return text[..ColumnAt(text, cells - 1, 4)] + "…";
    }

    /// <summary>Like <see cref="Fit"/>, but it is the start that goes.</summary>
    public static string FitEnd(string text, int cells)
    {
        if (cells <= 0) return "";
        var excess = Width(text, 4) - cells;
        if (excess <= 0) return text;
        var cut = ColumnAt(text, excess + 1, 4);
        while (Width(text.AsSpan(cut), 4) >= cells) cut = Next(text, cut);
        return "…" + text[cut..];
    }

    public static bool HasWideRune(string text) => text.EnumerateRunes().Any(r => TerminalTextUtility.GetRuneWidth(r, TerminalWideRuneResolvers.Default) > 1);
}
