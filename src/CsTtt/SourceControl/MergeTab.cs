using CsTtt.App;
using CsTtt.Editing;
using CsTtt.Merge;
using CsTtt.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;

namespace CsTtt.SourceControl;

/// <summary>Resolves the conflicts of one file: both sides on top, the editable result below.</summary>
sealed class MergeTab : Tab, IHasChanges
{
    /// <summary>The rows of a view, and where each conflict is in them, its heading included.</summary>
    sealed record Placed(RowMap Map, int[] Starts, int[] Ends);

    const int Untouched = -1;
    const int Merged = -2;

    readonly Workbench _workbench;
    readonly Conflict _conflict;
    readonly MergeSession _session;
    readonly EditorView _incoming;
    readonly EditorView _current;
    readonly EditorView _result;
    readonly State<int> _version = new(0);
    /// <summary>For each line of a side, its conflict, or how it was merged.</summary>
    readonly int[] _incomingLines;
    readonly int[] _currentLines;
    IReadOnlyList<MergeSegment> _segments = [];
    /// <summary>Rows of the incoming side. The conflicts are on the same rows of the current one.</summary>
    Placed _sources = null!;
    RowMap _currentRows = null!;
    Placed? _resultRows;
    object? _shownState;
    EditorView _active;
    int _at;
    bool _following;
    bool _closed;

    /// <param name="read">Reads the file in the working tree again.</param>
    public MergeTab(Workbench workbench, Conflict conflict, MergeSession session, TextFormat format, Func<byte[], (List<string>? Lines, TextFormat Format)?> read)
    {
        (_workbench, _conflict, _session) = (workbench, conflict, session);
        (_incomingLines, _currentLines) = (new int[session.Incoming.Count], new int[session.Current.Count]);
        PlaceSources();
        // The result has to be laid out again before its view asks for rows.
        session.Result.Changed += OnResultChanged;
        var document = Document.ForMerge(conflict.FullPath, session.Result, format, conflict.Stamp, workbench.Settings, workbench.Post, session.ToFile, bytes =>
        {
            var (lines, stored) = read(bytes) ?? throw new NotTextException(conflict.FullPath);
            session.Load(lines);
            Refresh();
            return stored;
        });
        _result = new EditorView(document, () => workbench.Settings.Editor) { RowSource = () => ResultRows.Map, Decorations = new ResultLook(this) };
        _incoming = _active = Side(session.Incoming, isIncoming: true);
        _current = Side(session.Current, isIncoming: false);
        document.Changed += RaiseChanged;
        foreach (var view in Views)
        {
            view.Document.Indentation = document.Indentation;
            view.Moved += OnMoved;
            workbench.Watch(view);
        }
        workbench.FilesChanged += CloseWhenResolved;

        Chip more = null!;
        more = new Chip("⋮", () => ContextMenu.Show(more, Menu, more.Bounds.X, more.Bounds.Y + 1));
        var sides = new SplitPane(sideBySide: true, SplitPane.Sizing.Ratio, 0.5) { First = WithHeader(_incoming, "Incoming", session.IncomingName, Choice.Incoming), Second = WithHeader(_current, "Current", session.CurrentName, Choice.Current) };
        var header = new DockRow(new Label(() => $"結果 {Redrawn(_session.Confirmed)}/{_session.Blocks.Count} 確認済み"),
            new Chip("▲", () => Step(-1)), new Chip("▼", () => Step(1)), more, new Chip("やり直す", Reset), new Chip("完了", Finish, () => Redrawn(_session.Confirmed) == _session.Blocks.Count));
        View = new SplitPane(sideBySide: false, SplitPane.Sizing.Ratio, 0.5) { First = sides, Second = new DockLayout(header, _result, null) };
        if (session.Blocks.Count > 0) GoTo(Math.Max(0, session.Blocks.ToList().FindIndex(b => b.Choice == Choice.Pending)));

        EditorView Side(IReadOnlyList<string> lines, bool isIncoming)
            => new(Document.FromText(document.Title, conflict.FullPath, lines, workbench.Settings, workbench.Post, format), () => workbench.Settings.Editor) { RowSource = () => isIncoming ? _sources.Map : _currentRows, Decorations = new SideLook(this, isIncoming) };

        DockLayout WithHeader(EditorView view, string side, string name, Choice choice)
            => new(new DockRow(new Label(() => name.Length > 0 ? $"{side} ({name})" : side), new Chip("すべて採用", () => ChooseAll(choice), () => _session.Blocks.All(b => b.Choice == Redrawn(choice)))), view, null);
    }

    IReadOnlyList<EditorView> Views => [_incoming, _current, _result];
    EditorView Active => _active = Views.FirstOrDefault(view => view.HasFocus) ?? _active;

    public override string Title => $"{Document.Title} (競合)";
    public override Visual View { get; }
    public override string Key => $"conflict:{_conflict.FullPath}";
    public override bool IsDirty => Document.IsDirty;
    public override EditorView Editor => Active;
    /// <summary>Always the result, so that saving works from every pane.</summary>
    public override Document Document => _result.Document;
    public override IReadOnlyList<Visual> Panes => Views;

    public override void OnClosed()
    {
        _closed = true;
        _workbench.FilesChanged -= CloseWhenResolved;
        _session.Result.Changed -= OnResultChanged;
        Document.Changed -= RaiseChanged;
        foreach (var view in Views) view.Detach();
    }

    /// <summary>Makes the control that shows a value draw again when decisions change.</summary>
    T Redrawn<T>(T value) { _ = _version.Value; return value; }

    // ---- Rows ----

    /// <summary>Lays out both sides in rows of equal height, so that the same place is level.</summary>
    void PlaceSources()
    {
        _segments = _session.Segments;
        var (left, right, starts, ends) = (new List<int>(), new List<int>(), new List<int>(), new List<int>());
        foreach (var (kind, current, incoming) in _segments)
        {
            var isConflict = kind == MergeKind.Conflict;
            _incomingLines.AsSpan(incoming.Start, incoming.Count).Fill(isConflict ? starts.Count : kind is MergeKind.Incoming or MergeKind.Merged ? Merged : Untouched);
            _currentLines.AsSpan(current.Start, current.Count).Fill(isConflict ? starts.Count : kind is MergeKind.Current or MergeKind.Merged ? Merged : Untouched);
            if (isConflict)
            {
                left.Add(RowMap.Gap(starts.Count));
                right.Add(RowMap.Gap(starts.Count));
                starts.Add(left.Count - 1);
            }
            for (var i = 0; i < Math.Max(incoming.Count, current.Count); i++)
            {
                left.Add(i < incoming.Count ? incoming.Start + i : RowMap.Filler);
                right.Add(i < current.Count ? current.Start + i : RowMap.Filler);
            }
            if (isConflict) ends.Add(left.Count);
        }
        _sources = new(RowMap.From([.. left], _incomingLines.Length), [.. starts], [.. ends]);
        _currentRows = RowMap.From([.. right], _currentLines.Length);
    }

    Placed ResultRows
    {
        get
        {
            if (_resultRows is not null) return _resultRows;
            var (rows, starts, ends, line) = (new List<int>(), new List<int>(), new List<int>(), 0);
            foreach (var (lines, _) in _session.Blocks)
            {
                while (line < lines.Start) rows.Add(line++);
                starts.Add(rows.Count);
                rows.Add(RowMap.Gap(starts.Count - 1));
                while (line < lines.End) rows.Add(line++);
                ends.Add(rows.Count);
            }
            while (line < _session.Result.LineCount) rows.Add(line++);
            return _resultRows = new(RowMap.From([.. rows], _session.Result.LineCount), [.. starts], [.. ends]);
        }
    }

    Placed RowsOf(EditorView view) => view == _result ? ResultRows : _sources;

    void OnResultChanged(TextChange change) => _resultRows = null;

    /// <summary>Shows decisions that changed, which does not always change the text.</summary>
    void Refresh()
    {
        _shownState = _session.Result.State;
        if (!ReferenceEquals(_segments, _session.Segments)) PlaceSources();
        _resultRows = null;
        foreach (var view in Views) view.RefreshRows();
        _version.Value++;
        RaiseChanged();
    }

    // ---- Moving ----

    void OnMoved(EditorView view)
    {
        if (_following) return;
        if (!ReferenceEquals(_shownState, _session.Result.State)) Refresh();
        if (ConflictAt(Active, Active.Caret.Line) is { } at) _at = at;
        Follow(view.IsHovered ? view : Active);
    }

    /// <summary>Brings the other panes to the same place. Conflicts have different heights in the result, so each is lined up on its own.</summary>
    void Follow(EditorView leader)
    {
        _following = true;
        foreach (var view in Views)
        {
            if (view == leader) continue;
            int There(int row) => (leader == _result) == (view == _result) ? row : Matching(row, RowsOf(leader), RowsOf(view));
            if (leader == Active) view.Select(Selection.At(new(view.Rows.NearestLine(There(leader.Rows.RowOf(leader.Caret.Line)), 1), 0)), reveal: false);
            view.ScrollTo(There(leader.TopRow), leader.LeftCell);
        }
        _following = false;
    }

    static int Matching(int row, Placed from, Placed to)
    {
        var (start, target, limit) = (0, 0, to.Map.Count);
        for (var i = 0; i < Math.Min(from.Starts.Length, to.Starts.Length); i++)
        {
            if (row < from.Starts[i]) { limit = to.Starts[i]; break; }
            (start, target, limit) = (from.Starts[i], to.Starts[i], to.Ends[i]);
            if (row < from.Ends[i]) break;
            (start, target, limit) = (from.Ends[i], to.Ends[i], to.Map.Count);
        }
        return Math.Min(target + row - start, limit);
    }

    int? ConflictAt(EditorView view, int line)
    {
        var at = view == _result ? _session.Blocks.ToList().FindIndex(b => line >= b.Lines.Start && line < b.Lines.End) : (view == _incoming ? _incomingLines : _currentLines)[line];
        return at >= 0 ? at : null;
    }

    /// <summary>The first line of a conflict, or the one below when it has no lines here.</summary>
    int Home(EditorView view, int at)
    {
        var line = view == _result ? _session.Blocks[at].Lines.Start : view == _incoming ? _session.ConflictOf(at).Incoming.Start : _session.ConflictOf(at).Current.Start;
        return Math.Min(line, view.Document.Buffer.LineCount - 1);
    }

    void GoTo(int at)
    {
        _at = at;
        _following = true;
        foreach (var view in Views)
        {
            view.Select(Selection.At(new(Home(view, at), 0)), reveal: false);
            view.ScrollTo(RowsOf(view).Starts[at] - 2, 0);
        }
        _following = false;
    }

    public bool Step(int direction)
    {
        var count = _session.Blocks.Count;
        if (count == 0) return false;
        var (view, line) = (Active, Active.Caret.Line);
        var ids = Enumerable.Range(0, count).ToList();
        var next = direction > 0 ? ids.FindIndex(i => Home(view, i) > line) : ids.FindLastIndex(i => Home(view, i) < line);
        GoTo(next >= 0 ? next : direction > 0 ? 0 : count - 1);
        return true;
    }

    // ---- Deciding ----

    /// <summary>Changes decisions, asking first when text written by hand would go.</summary>
    void Decide(IEnumerable<int> blocks, Action change)
    {
        if (blocks.Any(_session.HasOwnText)) _workbench.Choose("手で直した内容を置き換えますか？", ("置き換える", Apply));
        else Apply();

        void Apply()
        {
            change();
            Refresh();
            Follow(Active);
        }
    }

    void Toggle(int at, bool incoming) { _at = at; Decide([at], () => _session.Toggle(at, incoming)); }
    void ChooseAll(Choice choice) => Decide(Enumerable.Range(0, _session.Blocks.Count), () => _session.ChooseAll(choice));
    void Choose(Choice choice) => Decide([_at], () => _session.Choose(_at, choice));

    void Confirm(int at)
    {
        if (_session.Blocks[at].Choice != Choice.Pending) return;
        _session.Confirm(at);
        Refresh();
    }

    void Reset()
    {
        _session.Reset();
        Refresh();
        if (_session.Blocks.Count > 0) GoTo(0);
        _workbench.Info("最初の状態に戻しました。Ctrl+Z で取り消せます");
    }

    /// <summary>Commands for the conflict that the caret was in last.</summary>
    public static void Register(Workbench workbench)
    {
        void Add(string id, string title, Action<MergeTab> run) => workbench.Commands.Add(id, title, null, Scope.App, () => { if (workbench.ActiveTab is MergeTab { _session.Blocks.Count: > 0 } tab) run(tab); });

        Add("merge.incoming", "Incoming を採用 / 外す", tab => tab.Toggle(tab._at, incoming: true));
        Add("merge.current", "Current を採用 / 外す", tab => tab.Toggle(tab._at, incoming: false));
        Add("merge.swap", "両方を採用し、順序を入れ替える", tab => tab.Choose(tab._session.Blocks[tab._at].Choice == Choice.IncomingThenCurrent ? Choice.CurrentThenIncoming : Choice.IncomingThenCurrent));
        Add("merge.neither", "どちらも採用しない", tab => tab.Choose(Choice.Neither));
        Add("merge.manual", "今の内容で確定する", tab => tab.Confirm(tab._at));
        Add("merge.acceptAllIncoming", "すべて Incoming を採用", tab => tab.ChooseAll(Choice.Incoming));
        Add("merge.acceptAllCurrent", "すべて Current を採用", tab => tab.ChooseAll(Choice.Current));
        Add("merge.reset", "競合の解決をやり直す", tab => tab.Reset());
        workbench.Commands.Add("merge.complete", "競合の解決を完了する", null, Scope.App, () => (workbench.ActiveTab as MergeTab)?.Finish());
    }

    IEnumerable<MenuItem> Menu => new[] { "merge.incoming", "merge.current", "merge.swap", "merge.neither", "merge.manual" }.Select(_workbench.Commands.Entry)
        .Append(MenuItem.Separator()).Concat(new[] { "merge.acceptAllIncoming", "merge.acceptAllCurrent" }.Select(_workbench.Commands.Entry));

    // ---- Finishing ----

    void Finish()
    {
        var open = _session.Blocks.Count - _session.Confirmed;
        if (open > 0)
            _workbench.Choose($"確認していない競合が {open} 件あります。",
                ("その競合へ移動", () => GoTo(_session.Blocks.ToList().FindIndex(b => b.Choice == Choice.Pending))),
                ("今の内容で確定して完了", () =>
                {
                    for (var i = 0; i < _session.Blocks.Count; i++) if (_session.Blocks[i].Choice == Choice.Pending) _session.Confirm(i);
                    Refresh();
                    Finish();
                }));
        else if (_session.HasMarkers) _workbench.Choose("競合の印 (<<<<<<< や >>>>>>>) が結果に残っています。このまま完了しますか？", ("完了する", Complete));
        else Complete();
    }

    void Complete()
    {
        var (repository, path) = (_conflict.Repository, _conflict.Path);
        _workbench.Start(() => Conflict.StagesAsync(repository, path), stages =>
        {
            if (stages != _conflict.Stages) { _workbench.Error("競合の状態がほかで変わりました。開き直してください"); return; }
            _workbench.Save(Document, () => _workbench.Start(() => repository.CheckAsync(["--literal-pathspecs", "add", "--", path]), _ =>
            {
                _workbench.CloseNow(this);
                _workbench.NotifyFilesChanged();
                _workbench.Info($"{Document.Title} の競合を解決し、ステージしました");
            }));
        });
    }

    /// <summary>Another program may have resolved the conflict or started the next one.</summary>
    void CloseWhenResolved() => _workbench.Start(() => Conflict.StagesAsync(_conflict.Repository, _conflict.Path), stages =>
    {
        if (_closed || IsDirty || stages == _conflict.Stages) return;
        _workbench.CloseNow(this);
        if (stages.Length > 0) Comparisons.OpenConflict(_workbench, _conflict.Repository, _conflict.Path);
    });

    // ---- Drawing ----

    Color ColorOf(int at) => _session.Blocks[at].Choice == Choice.Pending ? Palette.Danger : Palette.Success;

    IEnumerable<(int, Color)> ScrollMarks(Placed rows)
        => from at in Enumerable.Range(0, rows.Starts.Length) from row in Enumerable.Range(rows.Starts[at], rows.Ends[at] - rows.Starts[at]) select (row, ColorOf(at));

    sealed class SideLook(MergeTab tab, bool isIncoming) : EditorDecorations
    {
        int[] Lines => isIncoming ? tab._incomingLines : tab._currentLines;
        bool IsTaken(int at) => tab._session.Includes(at) is var (incoming, current) && (isIncoming ? incoming : current);

        public override Color? LineBackground(int line)
            => Lines[line] is not (>= 0 and var at) ? null : IsTaken(at) ? Palette.AddedLine : tab._session.Blocks[at].Choice == Choice.Pending ? Palette.RemovedLine : Palette.Filler;

        public override (string Glyph, Color Color)? Mark(Document document, int line)
            => Lines[line] switch { Untouched => null, Merged => ("▎", Palette.Accent), var at => ("▎", tab.ColorOf(at)) };

        public override string GapText(int id)
        {
            var place = tab._session.Blocks[id].Choice switch
            {
                Choice.IncomingThenCurrent => isIncoming ? " (先)" : " (後)",
                Choice.CurrentThenIncoming => isIncoming ? " (後)" : " (先)",
                _ => "",
            };
            return $"{(IsTaken(id) ? "☑" : "☐")} 競合 {id + 1}/{tab._session.Blocks.Count}{(IsTaken(id) ? " 採用" : "")}{place}";
        }

        public override void OpenGap(int id) => tab.Toggle(id, isIncoming);

        public override void Activate(int line)
        {
            if (tab._session.Blocks.Count == 0) return;
            // A side without lines leaves the caret on the line below its conflict.
            var view = isIncoming ? tab._incoming : tab._current;
            if ((tab.ConflictAt(view, line) ?? (line == tab.Home(view, tab._at) ? tab._at : null)) is { } at) tab.Toggle(at, isIncoming);
        }

        public override IEnumerable<(int Row, Color Color)> ScrollMarks(Document document, RowMap rows) => tab.ScrollMarks(tab._sources);
        public override EditorView UndoTarget => tab._result;
    }

    sealed class ResultLook(MergeTab tab) : EditorDecorations
    {
        public override Color? LineBackground(int line)
            => tab.ConflictAt(tab._result, line) is not { } at ? null : tab._session.Blocks[at].Choice == Choice.Pending ? Palette.RemovedLine : Palette.AddedLine;

        public override (string Glyph, Color Color)? Mark(Document document, int line)
            => tab.ConflictAt(tab._result, line) is { } at ? ("▎", tab.ColorOf(at)) : null;

        public override string GapText(int id) => $"{(tab._session.Blocks[id].Choice == Choice.Pending ? "☐" : "☑")} 競合 {id + 1}/{tab._session.Blocks.Count} " + tab._session.Blocks[id].Choice switch
        {
            Choice.Pending => "未確認。ここを押すと今の内容で確定",
            Choice.Incoming => "Incoming",
            Choice.Current => "Current",
            Choice.IncomingThenCurrent => "Incoming、Current の順",
            Choice.CurrentThenIncoming => "Current、Incoming の順",
            Choice.Neither => "どちらも採用しない",
            _ => "手で編集",
        };

        public override void OpenGap(int id) => tab.Confirm(id);
        public override IEnumerable<(int Row, Color Color)> ScrollMarks(Document document, RowMap rows) => tab.ScrollMarks(tab.ResultRows);
    }
}
