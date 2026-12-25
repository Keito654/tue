using Tue.Text;

namespace Tue.Editing;

sealed partial class EditorView
{
    sealed record Growth((Selection From, List<TextSpan> Spans)[] Steps, int[] At, int Main);

    Position? _mark;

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

    public bool SelectFromMark()
    {
        if (_mark is not { } mark) return false;
        _mark = null;
        Select(new Selection(mark, Caret), onGap: true);
        return true;
    }

    public void ScrollRows(int rows) => ScrollTo(TopRow + rows, _leftCell);
    public void ScrollPages(int direction) => ScrollRows(direction * RowsOfPage);

    public string? TextToFind => !Selection.IsEmpty ? SelectedWord : WordAt(Caret) is { } word ? Buffer.GetText(word.Span) : null;
}
