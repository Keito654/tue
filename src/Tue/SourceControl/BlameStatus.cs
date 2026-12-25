using Tue.App;
using Tue.Editing;
using Tue.Git;
using Tue.Text;

namespace Tue.SourceControl;

sealed class BlameStatus
{
    sealed record Question(Document Document, int Version, int Line, string? Head);

    readonly Workbench _workbench;
    readonly RepositoryModel _model;
    readonly ChangeMarks _marks;
    readonly Debounce _pause;
    Question? _question;
    Blame? _blame;
    EditorView? _noted;

    public BlameStatus(Workbench workbench, RepositoryModel model, ChangeMarks marks)
    {
        (_workbench, _model, _marks, _pause) = (workbench, model, marks, new(workbench, 200));
        workbench.CaretMoved += Update;
        workbench.ActiveEditorChanged += Update;
        model.Changed += Update;
        marks.TrackingChanged += Update;
        workbench.SettingsChanged += ShowNote;
    }

    public string Text { get; private set; } = "";

    void Update()
    {
        var question = _workbench.ActiveEditor is { Document: { IsReadOnly: false } document } editor && _marks.IsTracked(document)
            ? new Question(document, document.Buffer.Version, editor.Caret.Line, _model.Ready?.Status.Head) : null;
        if (question == _question) return;
        _question = question;
        Show(null);
        if (question is null) _pause.Cancel();
        else _pause.Run(() => Ask(question));
    }

    void Ask(Question question)
    {
        var (document, _, line, _) = question;
        var (path, format) = (document.Path!, document.Format);
        var lines = document.IsDirty ? document.Buffer.Lines.ToArray() : null;
        _workbench.Start(() => Blame.ReadAsync(path, line + 1, lines is null ? null : Encode(lines, format)), blame =>
        {
            if (question == _question && blame is not null) Show(blame);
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
        if (_blame is { } blame && _question is { } question && _noted?.Document == question.Document && _workbench.Settings.Editor.InlineBlame) _noted.Note = (question.Line, $"{Icons.GitMerge}  {Describe(blame)}");
    }
}
