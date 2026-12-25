using System.Collections;

namespace Tue.Text;

public readonly record struct Selection(Position Anchor, Position Caret)
{
    public static Selection At(Position p) => new(p, p);
    public TextSpan Span => TextSpan.Between(Anchor, Caret);
    public bool IsEmpty => Anchor == Caret;

    /// <summary>Lines the selection touches. A selection ending at column 0 does not touch that last line.</summary>
    public (int First, int Last) Lines
    {
        get
        {
            var span = Span;
            return (span.Start.Line, span.End is { Column: 0 } && span.End.Line > span.Start.Line ? span.End.Line - 1 : span.End.Line);
        }
    }

    public Selection After(TextChange change) => new(change.Map(Anchor), change.Map(Caret));

    /// <summary>The same direction over another span.</summary>
    public Selection Over(TextSpan span) => Caret < Anchor ? new(span.End, span.Start) : new(span.Start, span.End);
}

/// <summary>The selections of one view, in text order and without overlaps. One of them is the main one, which stays when the others go away.</summary>
/// <remarks>A single selection is kept without an array, because that is what nearly every edit and every move works with.</remarks>
public readonly struct Selections : IReadOnlyList<Selection>, IEquatable<Selections>
{
    readonly Selection _main;
    readonly Selection[]? _all;
    readonly int _mainIndex;

    Selections(Selection main, Selection[]? all = null, int mainIndex = 0) => (_main, _all, _mainIndex) = (main, all, mainIndex);

    public static implicit operator Selections(Selection only) => new(only);

    /// <summary>Puts selections in order and joins the ones that overlap. A caret also joins a selection that it touches.</summary>
    public static Selections Of(IReadOnlyList<Selection> selections, int main)
    {
        if (selections.Count == 1) return selections[0];
        var ordered = new (Selection Selection, bool IsMain)[selections.Count];
        for (var i = 0; i < ordered.Length; i++) ordered[i] = (selections[i], i == main);
        if (!IsOrdered(ordered)) Array.Sort(ordered, Compare);
        var last = 0;
        for (var i = 1; i < ordered.Length; i++)
        {
            var ((above, isAboveMain), (next, isNextMain)) = (ordered[last], ordered[i]);
            var touches = above.IsEmpty || next.IsEmpty ? next.Span.Start <= above.Span.End : next.Span.Start < above.Span.End;
            if (!touches) { ordered[++last] = ordered[i]; continue; }
            var end = next.Span.End > above.Span.End ? next.Span.End : above.Span.End;
            var isDirectedByNext = above.IsEmpty || isNextMain && !next.IsEmpty;
            ordered[last] = ((isDirectedByNext ? next : above).Over(new(above.Span.Start, end)), isAboveMain || isNextMain);
        }
        if (last == 0) return ordered[0].Selection;
        var all = new Selection[last + 1];
        for (var i = 0; i <= last; i++) all[i] = ordered[i].Selection;
        var mainIndex = Array.FindIndex(ordered, s => s.IsMain);
        return new(all[mainIndex], all, mainIndex);

        static int Compare((Selection Selection, bool IsMain) a, (Selection Selection, bool IsMain) b)
            => a.Selection.Span.Start.CompareTo(b.Selection.Span.Start) is not 0 and var order ? order : a.Selection.Span.End.CompareTo(b.Selection.Span.End);

        static bool IsOrdered((Selection, bool)[] selections)
        {
            for (var i = 1; i < selections.Length; i++) if (Compare(selections[i - 1], selections[i]) > 0) return false;
            return true;
        }
    }

    public Selection Main => _main;
    public int MainIndex => _mainIndex;
    public int Count => _all?.Length ?? 1;
    public Selection this[int index] => _all is null ? _main : _all[index];

    public Selections Map(Func<Selection, Selection> change) => _all is null ? change(_main) : Of(Array.ConvertAll(_all, s => change(s)), _mainIndex);

    /// <summary>Adds a selection, which joins the ones it touches.</summary>
    public Selections With(Selection added) => Of([.. this, added], _mainIndex);

    /// <summary>Puts another selection in the place of one.</summary>
    public Selections Replace(int index, Selection selection) => Of([.. this.Select((s, i) => i == index ? selection : s)], _mainIndex);

    /// <summary>Takes one away. The first of the others becomes the main one when it was the main one.</summary>
    public Selections Without(int index)
        => Of([.. this.Where((_, i) => i != index)], index == _mainIndex ? 0 : index < _mainIndex ? _mainIndex - 1 : _mainIndex);

    /// <summary>The index of the first selection that ends at or after a place, or <see cref="Count"/>.</summary>
    public int IndexFrom(Position place)
    {
        var (low, high) = (0, Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (this[middle].Span.End < place) low = middle + 1; else high = middle;
        }
        return low;
    }

    public bool Equals(Selections other)
    {
        if (_main != other._main || _mainIndex != other._mainIndex || Count != other.Count) return false;
        return _all == other._all || _all.AsSpan().SequenceEqual(other._all);
    }
    public override bool Equals(object? obj) => obj is Selections other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(_main, _mainIndex, Count);
    public static bool operator ==(Selections a, Selections b) => a.Equals(b);
    public static bool operator !=(Selections a, Selections b) => !a.Equals(b);
    public override string ToString() => string.Join(", ", this);

    public IEnumerator<Selection> GetEnumerator()
    {
        for (var i = 0; i < Count; i++) yield return this[i];
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Selections that move with the text while edits are made at one after the other.</summary>
/// <remarks>The ones further down share a single shift, so an edit costs the same however many follow it.</remarks>
sealed class SelectionWalk(Selections selections)
{
    readonly Selection[] _places = [.. selections];
    int _next;
    /// <summary>What the places from <see cref="_next"/> on still have to move by. An edit moves columns on one line only.</summary>
    (int Lines, int Line, int Columns) _shift = (0, -1, 0);

    public Selections EditEach(Func<Selection, int, Selection> edit)
    {
        while (_next < _places.Length)
        {
            var (at, place) = (_next, Shifted(_places[_next]));
            _next++;
            _places[at] = edit(place, at);
        }
        return Selections.Of(_places, selections.MainIndex);
    }

    public void Follow(TextChange change)
    {
        var (start, end) = change.Old;
        // The place that is being edited now is not one of the finished ones. Its edit returns where it goes.
        var finished = _next - 1;
        var isBelowFinished = finished < 1 || start >= _places[finished - 1].Span.End;
        var isAboveOthers = _next == _places.Length || Shifted(_places[_next]).Span.Start is var next && end <= next && start < next;
        if (isBelowFinished && isAboveOthers)
        {
            var line = end.Line - _shift.Lines;
            if (line >= _shift.Line) _shift = (_shift.Lines, line, (line == _shift.Line ? _shift.Columns : 0) + change.NewEnd.Column - end.Column);
            _shift.Lines += change.LineDelta;
            return;
        }
        for (var i = 0; i < finished; i++) _places[i] = _places[i].After(change);
        for (var i = _next; i < _places.Length; i++) _places[i] = Shifted(_places[i]).After(change);
        _shift = (0, -1, 0);
    }

    Selection Shifted(Selection s) => new(Shifted(s.Anchor), Shifted(s.Caret));
    Position Shifted(Position p) => new(p.Line + _shift.Lines, p.Line == _shift.Line ? p.Column + _shift.Columns : p.Column);
}
