using Tue.App;
using Tue.Editing;
using Tue.Git;
using Tue.Text;

namespace Tue.SourceControl;

sealed class BlameStatus
{
    sealed record Target(Document Document, int Line, string? Head, bool IsDirty);
    sealed record CleanBlames(Document Document, string? Head, FileStamp? Stamp, Dictionary<int, Blame?> Lines);

    readonly Workbench _workbench;
    readonly RepositoryModel _model;
    readonly ChangeMarks _marks;
    readonly Debounce _pause;
    readonly Debounce _typing;
    Target? _target;
    int _version;
    CleanBlames? _clean;
    Blame? _blame;
    EditorView? _noted;

    public BlameStatus(Workbench workbench, RepositoryModel model, ChangeMarks marks)
    {
        (_workbench, _model, _marks, _pause, _typing) = (workbench, model, marks, new(workbench, 200), new(workbench, 1500));
        workbench.CaretMoved += Update;
        workbench.ActiveEditorChanged += Update;
        model.Changed += Update;
        marks.TrackingChanged += Update;
        workbench.SettingsChanged += ShowNote;
    }

    public string Text { get; private set; } = "";

    void Update()
    {
        var target = _workbench.ActiveEditor is { Document: { IsReadOnly: false } document } editor && _marks.IsTracked(document)
            ? new Target(document, editor.Caret.Line, _model.Ready?.Status.Head, document.IsDirty) : null;
        if (target is null)
        {
            _target = null;
            _pause.Cancel();
            _typing.Cancel();
            Show(null);
            return;
        }
        if (!target.IsDirty && _clean is { } clean && clean.Document == target.Document && clean.Head == target.Head && clean.Stamp == target.Document.Stamp && clean.Lines.TryGetValue(target.Line, out var cached))
        {
            _pause.Cancel();
            _typing.Cancel();
            (_target, _version) = (target, target.Document.Buffer.Version);
            Show(cached);
            return;
        }
        if (target == _target)
        {
            if (target.Document.Buffer.Version == _version) return;
            _version = target.Document.Buffer.Version;
            if (target.IsDirty)
            {
                if (_blame == Blame.Uncommitted)
                {
                    _pause.Cancel();
                    _typing.Run(() => Ask(target, _version));
                }
                else
                {
                    _typing.Cancel();
                    _pause.Run(() => Ask(target, _version));
                }
                return;
            }
        }
        (_target, _version) = (target, target.Document.Buffer.Version);
        _typing.Cancel();
        Show(null);
        _pause.Run(() => Ask(target, _version));
    }

    void Ask(Target target, int version)
    {
        var document = target.Document;
        if (target != _target || version != _version || document.Path is not { } path) return;
        var (format, stamp) = (document.Format, document.Stamp);
        var lines = target.IsDirty ? document.Buffer.Lines.ToArray() : null;
        _workbench.Start(() => Blame.ReadAsync(path, target.Line + 1, lines is null ? null : Encode(lines, format)), blame =>
        {
            if (target != _target || version != _version) return;
            if (!target.IsDirty && document.Stamp == stamp)
            {
                if (_clean is null || _clean.Document != document || _clean.Head != target.Head || _clean.Stamp != stamp)
                    _clean = new(document, target.Head, stamp, []);
                _clean.Lines[target.Line] = blame;
            }
            if (blame is not null) Show(blame);
        });
    }

    static byte[] Encode(string[] lines, TextFormat format)
    {
        using var contents = new MemoryStream();
        try { TextFile.Write(contents, lines, format); }
        catch (NotEncodableException) { return Encode(lines, format with { Encoding = TextEncoding.Utf8 }); }
        return contents.ToArray();
    }

    static string Describe(Blame blame) => blame == Blame.Uncommitted ? "未コミット" : $"{blame.Author}, {RelativeTime.Describe(blame.Time, DateTimeOffset.Now)}";

    void Show(Blame? blame)
    {
        _blame = blame;
        ShowNote();
        var text = blame is null ? "" : blame == Blame.Uncommitted ? Describe(blame) : $"{Describe(blame)}, {blame.Subject}";
        if (text == Text) return;
        Text = text;
        _workbench.RedrawStatus();
    }

    void ShowNote()
    {
        _noted?.Note = null;
        _noted = _workbench.ActiveEditor;
        if (_blame is { } blame && _target is { } target && _noted?.Document == target.Document && _workbench.Settings.Editor.InlineBlame) _noted.Note = (target.Line, $"{Icons.GitMerge}  {Describe(blame)}");
    }
}
