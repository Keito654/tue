using Tue.Text;

namespace Tue.Editing;

/// <summary>Moves and selections that depend on what the text is.</summary>
sealed partial class EditorView
{
    /// <summary>The run of <see cref="Expand"/>: what every selection can grow to, and how far it is.</summary>
    sealed record Growth((Selection From, List<TextSpan> Spans)[] Steps, int[] At, int Main);

    /// <summary>Where a selection starts that <see cref="SelectFromMark"/> makes.</summary>
    Position? _mark;

    /// <summary>Selects what is around every selection (+1), or goes back to what it was before (-1).</summary>
    public void Expand(int step)
    {
        var growth = _run as Growth ?? new([.. _selections.Select(s => (s, Expansion.Of(Buffer, s)))], new int[_selections.Count], _selections.MainIndex);
        int[] at = [.. growth.Steps.Zip(growth.At, (s, i) => Math.Clamp(i + step, 0, s.Spans.Count))];
        Select(Selections.Of([.. growth.Steps.Zip(at, (s, i) => i == 0 ? s.From : Selected(s.Spans[i - 1]))], growth.Main), reveal: false, run: growth with { At = at });
    }

    public void GoToBrackets()
    {
        Select(_selections.Map(s => Selection.At(Brackets.Jump(Buffer, s.Span.Start) ?? s.Span.Start)), reveal: false);
        RevealCentered(Selection);
    }

    public void SetMark() => _mark = Caret;

    /// <returns>Whether there was a mark.</returns>
    public bool SelectFromMark()
    {
        if (_mark is not { } mark) return false;
        _mark = null;
        Select(new Selection(mark, Caret), onGap: true);
        return true;
    }

    public void ScrollRows(int rows) => ScrollTo(TopRow + rows, _leftCell);
    public void ScrollPages(int direction) => ScrollRows(direction * RowsOfPage);

    /// <summary>What to search for from here: the selection, or the word at the caret.</summary>
    public string? TextToFind => !Selection.IsEmpty ? SelectedWord : WordAt(Caret) is { } word ? Buffer.GetText(word.Span) : null;
}
