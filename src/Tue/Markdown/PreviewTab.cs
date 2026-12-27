using Tue.App;
using Tue.Editing;
using Tue.Settings;
using Tue.Text;
using XenoAtom.Terminal.UI;

namespace Tue.Markdown;

/// <summary><see cref="Document"/> is the source, so saving and closing treat this tab like any other tab of that document.</summary>
sealed class PreviewTab : Tab
{
    readonly Workbench _workbench;
    readonly EditorView _view;
    readonly Debounce _pause;
    readonly CodeColors _code;
    IReadOnlyList<MarkdownRow> _rows = [];
    (int Version, int Width, ThemeFile? Theme) _asked;
    int _width;
    int _requests;
    int? _goTo;

    public PreviewTab(Workbench workbench, Document source)
    {
        (_workbench, Document, _pause) = (workbench, source, new(workbench, 150));
        var rendered = Document.FromText(Title, Title, [], workbench.Settings, workbench.Post, source.Format);
        _view = new EditorView(rendered, () => workbench.Settings.Editor with { LineNumbers = false, GutterStyle = GutterStyle.Compact })
        {
            Decorations = new Look(this), RowSource = () => RowMap.Plain(rendered.Buffer.LineCount),
        };
        _view.Placed += Refresh;
        _code = new CodeColors(workbench.Post, _view.Redraw);
        source.Changed += OnSourceChanged;
        workbench.ThemeChanged += Refresh;
        workbench.SettingsChanged += Refresh;
    }

    public override string Title => $"{Document.Title} (プレビュー)";
    public override Visual View => _view;
    public override string Key => "preview:" + (Document.Path ?? Document.Title);
    public override bool IsDirty => Document.IsDirty;
    public override EditorView Editor => _view;
    public override Document Document { get; }

    public int SourceLine => _goTo ?? SourceOf(_view.Caret.Line);

    public override Tab Duplicate()
    {
        var copy = new PreviewTab(_workbench, Document);
        copy.ShowSource(SourceLine);
        return copy;
    }

    public override void OnClosed()
    {
        Document.Changed -= OnSourceChanged;
        _workbench.ThemeChanged -= Refresh;
        _workbench.SettingsChanged -= Refresh;
        _view.Detach();
        _pause.Cancel();
        _requests++;
    }

    public void ShowSource(int line)
    {
        (_goTo, _asked) = (line, default);
        _pause.Cancel();
        Refresh();
    }

    void OnSourceChanged()
    {
        RaiseChanged();
        Refresh();
    }

    void Refresh()
    {
        if (_view.App is null || _view.TextWidth <= 0) return;
        // Two cells stay free, so the caret at the end of a full row does not scroll the view.
        var now = (Document.Buffer.Version, Math.Clamp(_view.TextWidth - 2, 1, _workbench.Settings.Markdown.WrapWidth), Palette.Source);
        if (now == _asked) return;
        var isFirst = _asked == default;
        _asked = now;
        if (isFirst) Render(); else _pause.Run(Render);
    }

    void Render()
    {
        var (request, width, text) = (++_requests, _asked.Width, Document.Buffer.GetText());
        _workbench.Start(() => Task.FromResult(MarkdownLayout.Render(text, width)), rows => { if (request == _requests) Show(rows, width); });
    }

    void Show(IReadOnlyList<MarkdownRow> rows, int width)
    {
        var (caret, top, isWrappedAnew) = (SourceOf(_view.Caret.Line), SourceOf(_view.TopRow), width != _width);
        var topOffset = _view.TopRow - RowOf(top);
        (_rows, _width) = (rows, width);
        _code.Read(rows);
        _view.Document.Replace([.. rows.Select(row => row.Text)], Document.Format);
        if (_goTo is { } line)
        {
            _goTo = null;
            _view.GoTo(new(RowOf(line), 0));
        }
        else if (isWrappedAnew)
        {
            if (_view.Selection.IsEmpty) _view.Select(Selection.At(new(RowOf(caret), 0)), reveal: false);
            var start = RowOf(top);
            var end = start;
            while (end + 1 < _rows.Count && _rows[end + 1].Source == top) end++;
            _view.ScrollTo(Math.Min(start + topOffset, end), _view.LeftCell);
        }
    }

    int SourceOf(int row) => row < _rows.Count ? _rows[row].Source : 0;

    /// <summary>The first row of the last thing that starts at or above a line of the source.</summary>
    int RowOf(int line)
    {
        var found = 0;
        for (var i = 1; i < _rows.Count; i++) if (_rows[i].Source <= line && _rows[i].Source > _rows[found].Source) found = i;
        return found;
    }

    sealed class Look(PreviewTab tab) : EditorDecorations
    {
        public override ReadOnlySpan<StyledSpan> Styles(Document document, int line) => line >= tab._rows.Count ? [] : tab._workbench.Settings.Editor.SyntaxHighlight ? tab._code.SpansOf(tab._rows[line]) : tab._rows[line].Spans;
        public override int Margin => 1;
    }
}
