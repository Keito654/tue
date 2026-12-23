using CsTtt.Text;

namespace CsTtt.Diff;

/// <summary>The differences between a fixed old text and a buffer, kept valid while the buffer is edited.</summary>
/// <remarks>
/// An edit only costs a comparison of the lines around it. The result always describes the texts exactly, but a full
/// <see cref="LineDiff.Compute(IReadOnlyList{string}, IReadOnlyList{string})"/> may match moved lines better.
/// </remarks>
public sealed class LiveDiff
{
    /// <summary>Larger edits are first shown as one change, so that they never hold up typing.</summary>
    const int MaxLines = 20_000;

    readonly TextBuffer _buffer;
    IReadOnlyList<string> _old;
    List<Hunk> _hunks;
    // Lines at both ends of the buffer that did not change since _hunks was right for _lines lines.
    int _head;
    int _tail;
    int _lines;
    int _linesNow;

    public LiveDiff(IReadOnlyList<string> old, TextBuffer buffer, List<Hunk> hunks)
    {
        (_buffer, _old, _hunks) = (buffer, old, hunks);
        Settle();
        buffer.Changed += OnChanged;
    }

    public IReadOnlyList<string> Old => _old;

    public void Reset(IReadOnlyList<string> old, List<Hunk> hunks)
    {
        (_old, _hunks) = (old, hunks);
        Settle();
    }

    public void Detach() => _buffer.Changed -= OnChanged;

    public IReadOnlyList<Hunk> Hunks
    {
        get
        {
            if (_head + _tail >= _lines && _lines == _linesNow) return _hunks;
            _hunks = Update();
            Settle();
            return _hunks;
        }
    }

    void Settle() => _head = _tail = _lines = _linesNow = _buffer.LineCount;

    void OnChanged(TextChange change)
    {
        _head = Math.Min(_head, change.Old.Start.Line);
        _tail = Math.Min(_tail, _linesNow - 1 - change.Old.End.Line);
        _linesNow += change.LineDelta;
    }

    List<Hunk> Update()
    {
        // The edited lines and every change that touches them are compared again.
        var (start, end) = (_head, _lines - _tail);
        var before = _hunks.FindIndex(h => h.NewEnd >= start) is >= 0 and var first ? first : _hunks.Count;
        var after = _hunks.FindIndex(before, h => h.NewStart > end) is >= 0 and var next ? next : _hunks.Count;
        var shift = before == 0 ? 0 : _hunks[before - 1].OldEnd - _hunks[before - 1].NewEnd;
        var oldStart = start + shift;
        if (before < after && _hunks[before].NewStart < start) (oldStart, start) = (_hunks[before].OldStart, _hunks[before].NewStart);
        if (before < after) shift = _hunks[after - 1].OldEnd - _hunks[after - 1].NewEnd;
        var oldEnd = end + shift;
        if (before < after && _hunks[after - 1].NewEnd > end) (oldEnd, end) = (_hunks[after - 1].OldEnd, _hunks[after - 1].NewEnd);
        var grown = _linesNow - _lines;
        end += grown;

        var result = _hunks[..before];
        if (oldEnd - oldStart + end - start > MaxLines) result.Add(new(oldStart, oldEnd - oldStart, start, end - start));
        else
            foreach (var hunk in LineDiff.Compute(Slice(_old, oldStart, oldEnd), Slice(_buffer.Lines, start, end)))
                result.Add(hunk with { OldStart = hunk.OldStart + oldStart, NewStart = hunk.NewStart + start });
        foreach (var hunk in _hunks[after..]) result.Add(hunk with { NewStart = hunk.NewStart + grown });
        return result;
    }

    static string[] Slice(IReadOnlyList<string> lines, int start, int end)
    {
        var slice = new string[end - start];
        for (var i = 0; i < slice.Length; i++) slice[i] = lines[start + i];
        return slice;
    }
}
