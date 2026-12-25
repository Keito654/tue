using System.Text;
using Tue.App;
using Tue.Settings;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Editing;

/// <summary>Rows to mark in the scroll bar. The highest rank shows where several fall on one place.</summary>
readonly record struct ScrollMark(int Row, int Count, Color Color, int Rank);

/// <summary>The scroll bar of an editor, a list or a terminal. Marks are an eighth of a cell high, as in ttt.</summary>
readonly ref struct ScrollBar(int height, int total, int topRow, ReadOnlySpan<ScrollMark> marks)
{
    const int Slots = 8;

    /// <summary>Glyphs that fill the eighths of a cell from the first to the last.</summary>
    static readonly (Rune Glyph, int First, int Last)[] Blocks =
        [(new('█'), 0, 7), (new('▀'), 0, 3), (new('▄'), 4, 7), (new('▔'), 0, 0), (new('▁'), 7, 7), (new('▂'), 6, 7), (new('▃'), 5, 7), (new('▅'), 3, 7), (new('▆'), 2, 7), (new('▇'), 1, 7)];

    /// <summary>With the thin and the upper blocks of Symbols for Legacy Computing, which many fonts lack.</summary>
    static readonly (Rune Glyph, int First, int Last)[] Legacy =
    [
        .. Blocks, .. Enumerable.Range(0, 6).Select(i => (new Rune(0x1FB76 + i), i + 1, i + 1)),
        (new(0x1FB82), 0, 1), (new(0x1FB83), 0, 2), (new(0x1FB84), 0, 4), (new(0x1FB85), 0, 5), (new(0x1FB86), 0, 6),
    ];

    readonly ReadOnlySpan<ScrollMark> _marks = marks;
    readonly int _size = total > height ? Math.Max(1, (int)((long)height * height / total)) : height;

    public bool IsNeeded => height > 0 && total > height;
    int ThumbTop => (int)((long)topRow * (height - _size) / Math.Max(1, total - height));
    bool IsThumb(int y) => y >= ThumbTop && y < ThumbTop + _size;

    public void Draw(CellBuffer buffer, int x, int top, ScrollbarGlyphs glyphs)
    {
        if (!IsNeeded)
        {
            for (var y = 0; y < height; y++) buffer.SetCell(x, top + y, new Rune(' '), Palette.Base);
            return;
        }
        Span<int> owners = _marks.IsEmpty ? [] : stackalloc int[Math.Min(height, 1000) * Slots];
        FillOwners(owners);
        for (var y = 0; y < height; y++)
        {
            var back = IsThumb(y) ? Palette.ScrollThumb : Palette.ScrollTrack;
            var (glyph, style) = (new Rune(' '), Style.None.WithBackground(back));
            if ((y + 1) * Slots <= owners.Length && owners.Slice(y * Slots, Slots) is var slots && BestOf(slots) is >= 0 and var best)
                // Marks never cover the thumb. It keeps the left half of the cell.
                (glyph, style) = IsThumb(y) ? (new('▐'), style.WithForeground(_marks[best].Color)) : Cell(slots, back, glyphs == ScrollbarGlyphs.Legacy ? Legacy : Blocks);
            buffer.SetCell(x, top + y, glyph, style);
        }
    }

    /// <summary>The first row of the mark that shows at a height of the bar, but not beside the thumb.</summary>
    public int? MarkAt(int y)
    {
        if (_marks.IsEmpty || y < 0 || y >= Math.Min(height, 1000) || IsThumb(y)) return null;
        Span<int> owners = stackalloc int[Math.Min(height, 1000) * Slots];
        FillOwners(owners);
        return BestOf(owners.Slice(y * Slots, Slots)) is >= 0 and var best ? _marks[best].Row : null;
    }

    /// <summary>Finds the mark for every eighth of a cell, or -1. Every mark gets at least one.</summary>
    void FillOwners(Span<int> owners)
    {
        owners.Fill(-1);
        for (var i = 0; i < _marks.Length; i++)
        {
            var (row, count, _, rank) = _marks[i];
            for (var slot = SlotOf(row, owners.Length); slot <= SlotOf(row + Math.Max(count, 1) - 1, owners.Length); slot++)
                if (owners[slot] < 0 || rank > _marks[owners[slot]].Rank) owners[slot] = i;
        }
    }

    int SlotOf(int row, int slots) => (int)Math.Clamp((long)row * height * Slots / total, 0, slots - 1);

    int BestOf(ReadOnlySpan<int> owners)
    {
        var best = -1;
        foreach (var owner in owners) if (owner >= 0 && (best < 0 || _marks[owner].Rank > _marks[best].Rank)) best = owner;
        return best;
    }

    /// <summary>A cell shows only two colors. So this tries every glyph with every pair and takes what comes closest.</summary>
    (Rune, Style) Cell(ReadOnlySpan<int> owners, Color track, ReadOnlySpan<(Rune Glyph, int First, int Last)> glyphs)
    {
        Span<Color> wanted = stackalloc Color[Slots];
        Span<Color> colors = stackalloc Color[Slots + 1];
        colors[0] = track;
        var count = 1;
        for (var i = 0; i < Slots; i++)
        {
            wanted[i] = owners[i] < 0 ? track : _marks[owners[i]].Color;
            if (!colors[..count].Contains(wanted[i])) colors[count++] = wanted[i];
        }
        var (best, least) = ((glyphs[0].Glyph, Style.None), int.MaxValue);
        foreach (var (glyph, first, last) in glyphs)
            foreach (var front in colors[..count])
                foreach (var back in colors[..count])
                    if (CostOf(wanted, track, first, last, front, back) is var cost && cost < least) (best, least) = ((glyph, Style.None.WithForeground(front).WithBackground(back)), cost);
        return best;
    }

    /// <summary>To hide some of a mark is worse than to paint over some of the track, and no color may be missing altogether.</summary>
    static int CostOf(ReadOnlySpan<Color> wanted, Color track, int first, int last, Color front, Color back)
    {
        var cost = 0;
        for (var i = 0; i < Slots; i++)
        {
            var drawn = i >= first && i <= last ? front : back;
            if (drawn != wanted[i]) cost += wanted[i] != track && drawn == track ? 3 : 1;
            if (wanted[i] != track && wanted[i] != front && (wanted[i] != back || first == 0 && last == Slots - 1)) cost += 100;
        }
        return cost;
    }
}
