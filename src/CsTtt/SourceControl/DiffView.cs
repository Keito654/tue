using CsTtt.App;
using CsTtt.Diff;
using CsTtt.Editing;
using CsTtt.Text;
using XenoAtom.Terminal.UI;

namespace CsTtt.SourceControl;

/// <summary>Two versions of a text in rows that belong together. The new one may be edited, and the rows follow.</summary>
sealed class DiffView
{
    const int Context = 3;

    sealed record Layout(IReadOnlyList<Hunk> Hunks, List<DiffGap> Gaps, RowMap Old, RowMap New);

    readonly Workbench _workbench;
    readonly Action _changed;
    readonly LiveDiff _diff;
    /// <summary>Unchanged lines that stay visible, as ranges of old lines.</summary>
    readonly List<(int Start, int End)> _opened = [];
    readonly Dictionary<int, (List<(int, int, Color)> Old, List<(int, int, Color)> New)> _emphasis = [];
    Layout? _layout;
    EditorView _active;
    bool _unified;
    bool _full;
    bool _edited;
    bool _following;
    bool _closed;

    /// <param name="changed">Called when the caret or the differences changed.</param>
    public DiffView(Workbench workbench, Document old, Document @new, Action changed)
    {
        (_workbench, _changed) = (workbench, changed);
        // Equal tab widths keep both sides in line.
        old.Indentation = @new.Indentation;
        string[] lines = [.. old.Buffer.Lines];
        // The differences have to follow an edit before the view asks for its rows.
        _diff = new LiveDiff(lines, @new.Buffer, LineDiff.Compute(lines, @new.Buffer.Lines));
        old.Buffer.Changed += OnOldChanged;
        @new.Buffer.Changed += OnNewChanged;
        Old = new EditorView(old, () => workbench.Settings.Editor) { RowSource = () => Rows.Old, Decorations = new Look(this, isOld: true) };
        New = _active = new EditorView(@new, () => workbench.Settings.Editor) { RowSource = () => Rows.New, Decorations = new Look(this, isOld: false) };
        Old.Moved += OnMoved;
        New.Moved += OnMoved;
    }

    public EditorView Old { get; }
    public EditorView New { get; }

    /// <summary>The side that has the focus or had it last.</summary>
    public EditorView Active => _active = Old.HasFocus ? Old : New.HasFocus ? New : _active;

    public IReadOnlyList<Hunk> Hunks => Rows.Hunks;

    public void Detach()
    {
        _closed = true;
        _diff.Detach();
        Old.Document.Buffer.Changed -= OnOldChanged;
        New.Document.Buffer.Changed -= OnNewChanged;
        Old.Detach();
        New.Detach();
    }

    // ---- Rows ----

    Layout Rows
    {
        get
        {
            if (_layout is not null) return _layout;
            var hunks = _diff.Hunks;
            var (oldLines, newLines) = (Old.Document.Buffer.LineCount, New.Document.Buffer.LineCount);
            var gaps = Gaps();
            // Undoing the only change of a place must not fold the text away under the caret.
            if (_edited && gaps.FindIndex(g => New.Caret.Line >= g.NewStart && New.Caret.Line < g.NewStart + g.Count) is >= 0 and var over)
            {
                var line = gaps[over].OldStart + New.Caret.Line - gaps[over].NewStart;
                Open(line - Context, line + 1 + Context);
                gaps = Gaps();
            }
            _edited = false;
            var (old, @new) = _unified ? (RowMap.Plain(oldLines), DiffLayout.Unified(hunks, gaps, oldLines, newLines)) : DiffLayout.SideBySide(hunks, gaps, oldLines, newLines);
            return _layout = new(hunks, gaps, old, @new);

            List<DiffGap> Gaps() => _full ? [] : DiffLayout.Gaps(hunks, oldLines, _opened);
        }
    }

    void Outdate(DiffGap? keep = null)
    {
        _layout = null;
        _emphasis.Clear();
        Old.RefreshRows(keep?.OldStart);
        New.RefreshRows(keep?.NewStart);
    }

    void Rebuild(DiffGap? keep = null)
    {
        Outdate(keep);
        Follow(Active);
        _changed();
    }

    void Open(int start, int end)
    {
        foreach (var other in _opened.Where(o => o.Start <= end && o.End >= start).ToArray())
        {
            (start, end) = (Math.Min(start, other.Start), Math.Max(end, other.End));
            _opened.Remove(other);
        }
        _opened.Add((start, end));
    }

    public void Show(bool unified, bool full)
    {
        if ((_unified, _full) == (unified, full)) return;
        (_unified, _full) = (unified, full);
        if (unified) _active = New;
        Rebuild();
    }

    // ---- Following changes ----

    void OnOldChanged(TextChange change)
    {
        for (var i = 0; i < _opened.Count; i++) _opened[i] = (change.Map(new(_opened[i].Start, 0)).Line, change.Map(new(_opened[i].End, 0)).Line);
    }

    void OnNewChanged(TextChange change)
    {
        _edited = !New.Document.IsReadOnly;
        Outdate();
        Refine();
        _changed();
    }

    /// <summary>Compares the whole texts once typing pauses. Until then the differences are exact, but may pair moved lines less well.</summary>
    void Refine()
    {
        var (buffer, old, version) = (New.Document.Buffer, _diff.Old, New.Document.Buffer.Version);
        bool IsCurrent() => !_closed && old == _diff.Old && version == buffer.Version;
        _workbench.Start(async () => { await Task.Delay(250).ConfigureAwait(false); return true; }, _ =>
        {
            if (!IsCurrent()) return;
            string[] lines = [.. buffer.Lines];
            _workbench.Start(() => Task.FromResult(LineDiff.Compute(old, lines)), hunks =>
            {
                if (!IsCurrent()) return;
                if (!hunks.SequenceEqual(_diff.Hunks)) _diff.Reset(old, hunks);
                Rebuild();
            });
        });
    }

    /// <summary>Takes over other versions. Carets, scroll position and opened lines stay where they are.</summary>
    /// <param name="new">Null when the new side is a file that is open for editing.</param>
    public void Update((List<string> Lines, TextFormat Format) old, (List<string> Lines, TextFormat Format)? @new)
    {
        Old.Document.Replace(old.Lines, old.Format);
        if (@new is var (lines, format)) New.Document.Replace(lines, format);
        _diff.Reset(old.Lines, LineDiff.Compute(old.Lines, New.Document.Buffer.Lines));
        Rebuild();
    }

    // ---- Moving ----

    void OnMoved(EditorView view)
    {
        if (_following) return;
        // Both sides report a move while they are laid out. Only the one in use leads.
        Follow(view.IsHovered ? view : Active);
        _changed();
    }

    void Follow(EditorView leader)
    {
        if (_unified) return;
        var other = leader == Old ? New : Old;
        _following = true;
        if (leader == Active) other.Select(Selection.At(new(other.Rows.NearestLine(leader.Rows.RowOf(leader.Caret.Line), 1), 0)), reveal: false);
        other.ScrollTo(leader.TopRow, leader.LeftCell);
        _following = false;
    }

    /// <summary>Where the caret goes for a change: its first line, or the line below removed ones.</summary>
    int Home(Hunk hunk) => Math.Min(Active == Old ? hunk.OldStart : hunk.NewStart, Active.Document.Buffer.LineCount - 1);

    /// <summary>The number of changes down to the caret.</summary>
    public int Reached => Hunks.Count(h => Home(h) <= Active.Caret.Line);

    /// <summary>Goes to the next or previous change. Returns false when there is none.</summary>
    public bool Step(int direction)
    {
        var hunks = Hunks.ToList();
        var at = direction > 0 ? hunks.FindIndex(h => Home(h) > Active.Caret.Line) : hunks.FindLastIndex(h => Home(h) < Active.Caret.Line);
        if (at < 0) return false;
        GoTo(hunks[at]);
        return true;
    }

    public void GoTo(Hunk hunk)
    {
        Active.GoTo(new(Home(hunk), 0));
        // Removed lines are above the caret.
        if (RowOf(hunk) < Active.TopRow) Active.ScrollTo(RowOf(hunk), Active.LeftCell);
    }

    int RowOf(Hunk hunk)
    {
        if (!_unified) return hunk.NewCount > 0 ? Rows.New.RowOf(hunk.NewStart) : Rows.Old.RowOf(hunk.OldStart);
        return (hunk.NewStart < New.Document.Buffer.LineCount ? Rows.New.RowOf(hunk.NewStart) : Rows.New.Count) - hunk.OldCount;
    }

    // ---- Drawing ----

    Hunk? HunkAt(bool isOld, int line)
    {
        var hunks = Hunks;
        var (low, high) = (0, hunks.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if ((isOld ? hunks[middle].OldEnd : hunks[middle].NewEnd) <= line) low = middle + 1; else high = middle;
        }
        return low < hunks.Count && (isOld ? hunks[low].OldStart : hunks[low].NewStart) <= line ? hunks[low] : null;
    }

    (List<(int, int, Color)> Old, List<(int, int, Color)> New) EmphasisOf(int oldLine, int newLine)
    {
        if (_emphasis.TryGetValue(newLine, out var known)) return known;
        var (old, @new) = InlineDiff.Compute(Old.Document.Buffer[oldLine], New.Document.Buffer[newLine]);
        return _emphasis[newLine] = ([.. old.Select(p => (p.Start, p.End, Palette.RemovedText))], [.. @new.Select(p => (p.Start, p.End, Palette.AddedText))]);
    }

    sealed class Look(DiffView diff, bool isOld) : EditorDecorations
    {
        public override Color? LineBackground(int line) => diff.HunkAt(isOld, line) is null ? null : isOld ? Palette.RemovedLine : Palette.AddedLine;

        public override (string Glyph, Color Color)? Mark(Document document, int line)
            => diff.HunkAt(isOld, line) is null ? null : ("▎", isOld ? Palette.Danger : Palette.Success);

        public override IReadOnlyList<(int Start, int End, Color Color)> Emphasis(int line)
        {
            if (diff.HunkAt(isOld, line) is not { } hunk || line - (isOld ? hunk.OldStart : hunk.NewStart) is var at && at >= Math.Min(hunk.OldCount, hunk.NewCount)) return [];
            var (old, @new) = diff.EmphasisOf(hunk.OldStart + at, hunk.NewStart + at);
            return isOld ? old : @new;
        }

        public override IEnumerable<(int Row, Color Color)> ScrollMarks(Document document, RowMap rows)
            => from hunk in diff.Hunks
               let color = hunk.OldCount == 0 ? Palette.Success : hunk.NewCount == 0 ? Palette.Danger : Palette.Accent
               from row in Enumerable.Range(diff.RowOf(hunk), diff._unified ? hunk.OldCount + hunk.NewCount : Math.Max(hunk.OldCount, hunk.NewCount))
               select (row, color);

        public override string GapText(int id) => $"⋯ {diff.Rows.Gaps[id].Count} 行 ⋯";

        public override void OpenGap(int id)
        {
            var gap = diff.Rows.Gaps[id];
            diff.Open(gap.OldStart, gap.OldStart + gap.Count);
            diff.Rebuild(gap);
        }

        public override (Document Document, EditorDecorations Look)? Removed => !isOld && diff._unified ? (diff.Old.Document, diff.Old.Decorations) : null;
    }
}
