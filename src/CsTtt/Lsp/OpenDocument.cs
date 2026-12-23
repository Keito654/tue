using CsTtt.App;
using CsTtt.Editing;
using CsTtt.Text;

namespace CsTtt.Lsp;

/// <summary>What one server knows of one document.</summary>
sealed class OpenDocument
{
    /// <summary>How many edits an answer may be late.</summary>
    const int LongestLog = 1000;

    readonly Workbench _workbench;
    readonly List<TextEdit> _unsent = [];
    readonly List<TextChange> _log = [];
    FileStamp? _saved;
    CancellationTokenSource _diagnosis = new();
    string? _reportId;

    public OpenDocument(Workbench workbench, LanguageServer server, Document document)
    {
        (_workbench, Server, Document, Path, _saved, SentVersion) = (workbench, server, document, document.Path!, document.Stamp, document.Buffer.Version);
        Uri = DocumentUri.From(Path);
        document.Buffer.Changed += OnChanged;
        server.Open(Uri, server.Definition.LanguageOf(Path)!, SentVersion, document.Buffer.GetText());
    }

    public LanguageServer Server { get; }
    public Document Document { get; }
    /// <summary>The path when the server was told. The document can get another one.</summary>
    public string Path { get; }
    public string Uri { get; }
    public int SentVersion { get; private set; }
    TextBuffer Buffer => Document.Buffer;

    public void Close()
    {
        Buffer.Changed -= OnChanged;
        _diagnosis.Cancel();
        Server.Close(Uri);
        if (Document.Problems.Count > 0) Document.SetProblems([]);
    }

    void OnChanged(TextChange change)
    {
        if (Server.Capabilities.Sync == SyncKind.Incremental) _unsent.Add(new(change.Old, Buffer.GetText(new(change.Old.Start, change.NewEnd))));
        _log.Add(change);
        if (_log.Count > 2 * LongestLog) _log.RemoveRange(0, LongestLog);
    }

    public void Send()
    {
        if (SentVersion == Buffer.Version) return;
        SentVersion = Buffer.Version;
        if (Server.Capabilities.Sync == SyncKind.Incremental) Server.Change(Uri, SentVersion, _unsent);
        else if (Server.Capabilities.Sync == SyncKind.Full) Server.Replace(Uri, SentVersion, Buffer.GetText());
        _unsent.Clear();
    }

    public void SendSave()
    {
        if (Document.Stamp == _saved) return;
        _saved = Document.Stamp;
        Send();
        Server.Save(Uri, Buffer.GetText);
    }

    /// <summary>Where a position of an earlier version is now, or null when that was too many edits ago.</summary>
    public Position? Map(int version, Position position)
    {
        var edits = Buffer.Version - version;
        if (edits < 0 || edits > _log.Count) return null;
        for (var i = _log.Count - edits; i < _log.Count; i++) position = _log[i].Map(position);
        return position;
    }

    public void Accept(IReadOnlyList<Diagnostic> found, int version, bool isPulled)
    {
        Document.SetProblems(Document.Problems.Where(p => p.IsPulled != isPulled).Concat(found.Select(p => p with { Span = new(Now(p.Span.Start), Now(p.Span.End)) })));
        _workbench.RedrawStatus();

        Position Now(Position position) => Buffer.Clamp(Map(version, position) ?? position);
    }

    /// <summary>Asks a server for the problems when it does not report them on its own.</summary>
    public void Diagnose()
    {
        if (Server.Capabilities.DiagnosticsName is null) return;
        _diagnosis.Cancel();
        var (run, version) = (_diagnosis = new(), SentVersion);
        var report = Server.DiagnoseAsync(Uri, _reportId, run.Token);
        _workbench.Start(async () =>
        {
            try { return await report.ConfigureAwait(false); }
            catch (IOException) { return default; /* The next edit asks again. */ }
        }, answer =>
        {
            if (run != _diagnosis || run.IsCancellationRequested) return;
            _reportId = answer.Id;
            if (answer.Diagnostics is { } found) Accept(found, version, isPulled: true);
        });
    }
}
