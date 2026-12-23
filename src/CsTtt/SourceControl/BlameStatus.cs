using CsTtt.App;
using CsTtt.Editing;
using CsTtt.Git;
using CsTtt.Text;

namespace CsTtt.SourceControl;

/// <summary>Tells in the status bar who last changed the line of the caret.</summary>
sealed class BlameStatus
{
    /// <summary>Everything the answer depends on.</summary>
    sealed record Question(Document Document, int Version, int Line, string? Head);

    readonly Workbench _workbench;
    readonly RepositoryModel _model;
    readonly ChangeMarks _marks;
    readonly Debounce _pause;
    Question? _question;

    public BlameStatus(Workbench workbench, RepositoryModel model, ChangeMarks marks)
    {
        (_workbench, _model, _marks, _pause) = (workbench, model, marks, new(workbench, 200));
        workbench.CaretMoved += Update;
        workbench.ActiveEditorChanged += Update;
        model.Changed += Update;
        marks.TrackingChanged += Update;
    }

    public string Text { get; private set; } = "";

    void Update()
    {
        var question = _workbench.ActiveEditor is { Document: { IsReadOnly: false } document } editor && _marks.IsTracked(document)
            ? new Question(document, document.Buffer.Version, editor.Caret.Line, _model.Ready?.Status.Head) : null;
        if (question == _question) return;
        _question = question;
        // The old answer belongs to another line.
        Show("");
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
            if (question != _question || blame is null) return;
            Show(blame == Blame.Uncommitted ? "未コミット" : $"{blame.Author}, {RelativeTime.Describe(blame.Time, DateTimeOffset.Now)}, {blame.Subject}");
        });
    }

    static byte[] Encode(string[] lines, TextFormat format)
    {
        using var contents = new MemoryStream();
        // What the encoding lacks cannot be in a commit either, so the line numbers are all that matters then.
        try { TextFile.Write(contents, lines, format); }
        catch (NotEncodableException) { return Encode(lines, format with { Encoding = TextEncoding.Utf8 }); }
        return contents.ToArray();
    }

    void Show(string text)
    {
        if (text == Text) return;
        Text = text;
        _workbench.RedrawStatus();
    }
}
