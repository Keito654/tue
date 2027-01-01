using Tue.App;
using Tue.Diff;
using Tue.Editing;
using Tue.Settings;
using Tue.Text;
using XenoAtom.Terminal.UI;

namespace Tue.SourceControl;

sealed class DiffView
{
    const int Context = 3;

    sealed record Layout(IReadOnlyList<Hunk> Hunks, List<DiffGap> Gaps, RowMap Old, RowMap New, Wrap OldWrap, Wrap NewWrap);

    readonly Workbench _workbench;
    readonly Action _changed;
    readonly LiveDiff _diff;
    readonly List<(int Start, int End)> _opened = [];
    readonly Dictionary<int, (List<(int, int, Tone)> Old, List<(int, int, Tone)> New)> _emphasis = [];
    Layout? _layout;
    EditorView _active;
    bool _unified;
    bool _full;
    bool _edited;
    bool _following;
    bool _closed;
    int? _hoveredGap;
    Wrap _followed;

    public DiffView(Workbench workbench, Document old, Document @new, Action changed)
    {
        (_workbench, _changed) = (workbench, changed);
        old.Indentation = @new.Indentation;
        string[] lines = [.. old.Buffer.Lines];
        _diff = new LiveDiff(lines, @new.Buffer, LineDiff.Compute(lines, @new.Buffer.Lines));
        old.Buffer.Changed += OnOldChanged;
        @new.Buffer.Changed += OnNewChanged;
        Old = new EditorView(old, () => workbench.Settings.Editor) { RowSource = () => Rows.Old, WrapSource = () => WrapOf(isOld: true), ScrollGroup = () => Shown, Decorations = new Look(this, isOld: true) };
        New = _active = new EditorView(@new, () => workbench.Settings.Editor) { RowSource = () => Rows.New, WrapSource = () => WrapOf(isOld: false), ScrollGroup = () => Shown, Decorations = new Look(this, isOld: false) };
        Old.Moved += OnMoved;
        New.Moved += OnMoved;
        Old.Placed += KeepLevel;
        New.Placed += KeepLevel;
    }

    public EditorView Old { get; }
    public EditorView New { get; }

    IReadOnlyList<EditorView> Shown => _unified ? [New] : [Old, New];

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

    Layout Rows
    {
        get
        {
            var (oldWrap, newWrap) = (WrapOf(isOld: true), WrapOf(isOld: false));
            if (_layout is not null && _layout.OldWrap == oldWrap && _layout.NewWrap == newWrap) return _layout;
            var hunks = _diff.Hunks;
            var (oldLines, newLines) = (Old.Document.Buffer.LineCount, New.Document.Buffer.LineCount);
            var gaps = Gaps();
            if (_edited && gaps.FindIndex(g => New.Caret.Line >= g.NewStart && New.Caret.Line < g.NewStart + g.Count) is >= 0 and var over)
            {
                var line = gaps[over].OldStart + New.Caret.Line - gaps[over].NewStart;
                Open(line - Context, line + 1 + Context);
                gaps = Gaps();
            }
            _edited = false;
            var (old, @new) = _unified ? (RowMap.Plain(oldLines), DiffLayout.Unified(hunks, gaps, oldLines, newLines)) : DiffLayout.SideBySide(hunks, gaps, oldLines, newLines);
            if (newWrap.Cells > 0)
            {
                int[] OldBreaks(int line) => TextWrap.Breaks(Old.Document.Buffer[line], oldWrap);
                int[] NewBreaks(int line) => TextWrap.Breaks(New.Document.Buffer[line], newWrap);
                if (_unified) @new = DiffLayout.Wrap(@new, newLines, OldBreaks, NewBreaks);
                else (old, @new) = DiffLayout.Wrap(old, @new, oldLines, newLines, OldBreaks, NewBreaks);
            }
            return _layout = new(hunks, gaps, old, @new, oldWrap, newWrap);

            List<DiffGap> Gaps() => _full ? [] : DiffLayout.Gaps(hunks, oldLines, _opened);
        }
    }

    Wrap WrapOf(bool isOld)
    {
        if (!_workbench.Settings.Editor.DiffWordWrap) return default;
        var (old, @new) = (Old.FittingWrap, New.FittingWrap);
        if (_unified || old.Cells == 0) return @new;
        return isOld ? old with { Beside = @new.Cells } : @new with { Beside = old.Cells };
    }

    void KeepLevel()
    {
        if (WrapOf(isOld: false) is var wrap && wrap == _followed) return;
        _followed = wrap;
        BindingManager.Current.RunAfterTracking(() => { if (!_closed) Follow(Active); });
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
        if ((_unified, _full) == (unified, full)) { KeepLevel(); return; }
        (_unified, _full) = (unified, full);
        if (unified) _active = New;
        Rebuild();
    }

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

    public void Update((List<string> Lines, TextFormat Format) old, (List<string> Lines, TextFormat Format)? @new)
    {
        Old.Document.Replace(old.Lines, old.Format);
        if (@new is var (lines, format)) New.Document.Replace(lines, format);
        _diff.Reset(old.Lines, LineDiff.Compute(old.Lines, New.Document.Buffer.Lines));
        Rebuild();
    }

    void OnMoved(EditorView view)
    {
        if (_following) return;
        Follow(view.IsHovered ? view : Active);
        _changed();
    }

    void Follow(EditorView leader)
    {
        if (_unified) return;
        var other = leader == Old ? New : Old;
        _following = true;
        if (leader == Active) other.Select(Selection.At(new(other.Rows.NearestLine(leader.Rows.RowOf(leader.Caret.Line), 1), 0)), reveal: false);
        // The leader can be past the last place it may scroll to when its rows changed, and the other side would stop there.
        leader.ScrollTo(leader.TopRow, leader.LeftCell);
        other.ScrollTo(leader.TopRow, leader.LeftCell);
        _following = false;
    }

    int Home(Hunk hunk) => Math.Min(Active == Old ? hunk.OldStart : hunk.NewStart, Active.Document.Buffer.LineCount - 1);

    public int Reached => Hunks.Count(h => Home(h) <= Active.Caret.Line);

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
        if (RowOf(hunk) < Active.TopRow) Active.ScrollTo(RowOf(hunk), Active.LeftCell);
    }

    int RowOf(Hunk hunk)
    {
        if (!_unified) return hunk.NewCount > 0 ? Rows.New.RowOf(hunk.NewStart) : Rows.Old.RowOf(hunk.OldStart);
        var row = hunk.NewStart < New.Document.Buffer.LineCount ? Rows.New.RowOf(hunk.NewStart) : Rows.New.Count;
        while (row > 0 && RowMap.RemovedLine(Rows.New[row - 1]) >= hunk.OldStart) row--;
        return row;
    }

    int LastRowOf(Hunk hunk)
    {
        var last = hunk.NewCount > 0 ? Rows.New.LastRowOf(Rows.New.RowOf(hunk.NewEnd - 1)) : -1;
        if (_unified) return last >= 0 ? last : (hunk.NewStart < New.Document.Buffer.LineCount ? Rows.New.RowOf(hunk.NewStart) : Rows.New.Count) - 1;
        return hunk.OldCount > 0 ? Math.Max(last, Rows.Old.LastRowOf(Rows.Old.RowOf(hunk.OldEnd - 1))) : last;
    }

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

    (List<(int, int, Tone)> Old, List<(int, int, Tone)> New) EmphasisOf(int oldLine, int newLine)
    {
        if (_emphasis.TryGetValue(newLine, out var known)) return known;
        var (old, @new) = InlineDiff.Compute(Old.Document.Buffer[oldLine], New.Document.Buffer[newLine]);
        return _emphasis[newLine] = ([.. old.Select(p => (p.Start, p.End, Palette.RemovedText))], [.. @new.Select(p => (p.Start, p.End, Palette.AddedText))]);
    }

    public static StyledSpan[] HighContrast(Tone color) => [new(0, int.MaxValue, Style.None.WithForeground(color))];

    sealed class Look(DiffView diff, bool isOld) : EditorDecorations
    {
        EditorSettings Settings => diff._workbench.Settings.Editor;
        Tone LineColor => isOld ? Palette.RemovedLine : Palette.AddedLine;
        Tone MarkColor => isOld ? Palette.RemovedMark : Palette.AddedMark;

        public override ReadOnlySpan<StyledSpan> Styles(Document document, int line)
            => Settings.DiffHighContrast && diff.HunkAt(isOld, line) is not null ? HighContrast(MarkColor) : base.Styles(document, line);

        public override Color? LineBackground(int line) => diff.HunkAt(isOld, line) is null ? null : LineColor;

        public override GutterLook? Gutter(int line)
        {
            if (diff.HunkAt(isOld, line) is null) return null;
            var settings = Settings;
            return new(settings.DiffColorGutterNumbers ? MarkColor : null, settings.DiffGutterHighlight ? LineColor : Palette.Background,
                settings.DiffSigns ? isOld ? '−' : '+' : '\0', settings.DiffSignsColor ? MarkColor : Palette.LineNumber);
        }

        public override IReadOnlyList<(int Start, int End, Tone Color)> Emphasis(int line)
        {
            if (diff.HunkAt(isOld, line) is not { } hunk || line - (isOld ? hunk.OldStart : hunk.NewStart) is var at && at >= Math.Min(hunk.OldCount, hunk.NewCount)) return [];
            var (old, @new) = diff.EmphasisOf(hunk.OldStart + at, hunk.NewStart + at);
            return isOld ? old : @new;
        }

        public override IEnumerable<ScrollMark> ScrollMarks(Document document, RowMap rows)
            => !Settings.DiffScrollbarGitMarks ? [] :
               from hunk in diff.Hunks
               let mark = hunk.OldCount == 0 ? LineMark.Added : hunk.NewCount == 0 ? LineMark.RemovedAbove : LineMark.Modified
               let row = diff.RowOf(hunk)
               select new ScrollMark(row, diff.LastRowOf(hunk) - row + 1, ChangeLook.ColorOf(mark), (int)mark);

        public override string GapText(int id) => $"⋯ {diff.Rows.Gaps[id].Count} 行 ⋯";
        public override char GapSign => '›';
        public override Style GapStyle(int id) => diff._hoveredGap == id ? Palette.CollapsedRowHover : Settings.DiffEmphasizeCollapsedRows ? Palette.CollapsedRow : Palette.Base.WithForeground(Palette.Muted);

        public override void HoverGap(int? id)
        {
            diff._hoveredGap = id;
            diff.Old.Redraw();
            diff.New.Redraw();
        }

        public override void OpenGap(int id)
        {
            var gap = diff.Rows.Gaps[id];
            diff.Open(gap.OldStart, gap.OldStart + gap.Count);
            diff.Rebuild(gap);
        }

        public override (Document Document, EditorDecorations Look)? Removed => !isOld && diff._unified ? (diff.Old.Document, diff.Old.Decorations) : null;
    }
}
