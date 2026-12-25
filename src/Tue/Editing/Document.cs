using Tue.Files;
using Tue.Lsp;
using Tue.Settings;
using Tue.Text;

namespace Tue.Editing;

enum LineMark : byte { None, Added, Modified, RemovedAbove }

sealed class Document
{
    static int _untitled;

    readonly Action<Action> _post;
    bool _pumping;

    Document(string? path, string title, TextBuffer buffer, TextFormat format, FileStamp? stamp, AppSettings settings, Action<Action> post)
    {
        (Path, Title, Buffer, Format, Stamp, _post) = (path, title, buffer, format, stamp, post);
        Indentation = Indentation.Detect(buffer.Lines, settings.Editor.Indentation);
        Highlighter = new Highlighter(buffer);
        Highlighter.Restarted += Pump;
        IsHighlighted = settings.Editor.SyntaxHighlight;
        buffer.Changed += change =>
        {
            if (Problems.Count > 0) Problems = [.. Problems.Select(p => p with { Span = new(change.Map(p.Span.Start), change.Map(p.Span.End)) })];
            Pump();
            Changed?.Invoke();
        };
    }

    public string? Path { get; private set; }
    public string Title { get; private set; }
    public TextBuffer Buffer { get; }
    public TextFormat Format { get; private set; }
    public Highlighter Highlighter { get; private set; }
    /// <summary>Follows the settings. The language is loaded when it is needed for the first time.</summary>
    public bool IsHighlighted
    {
        get;
        set
        {
            field = value;
            if (value && !_hasLanguage) LoadLanguage();
        }
    }
    bool _hasLanguage;
    /// <summary>The name of VS Code, such as "markdown". Until the language is loaded it comes from the servers that know the file.</summary>
    public string? LanguageId => Highlighter.LanguageId ?? (Path is null ? null : ServerCatalog.LanguageOf(Path));
    public Indentation Indentation { get; set; }
    public FileStamp? Stamp { get; private set; }
    public bool IsReadOnly { get; init; }
    public (Func<IReadOnlyList<string>> Save, Func<byte[], TextFormat> Load)? Storage { get; init; }
    public IReadOnlyList<string> FileLines => Storage?.Save() ?? Buffer.Lines;
    public bool IsDirty => !IsReadOnly && Buffer.IsDirty;

    public event Action? Changed;

    public IReadOnlyList<LineMark> Marks { get; private set; } = [];
    public IReadOnlyList<(int Line, LineMark Mark)> MarkedLines { get; private set; } = [];

    public void SetMarks(IReadOnlyList<LineMark> marks)
    {
        Marks = marks;
        List<(int Line, LineMark Mark)>? marked = null;
        for (var i = 0; i < marks.Count; i++)
            if (marks[i] != LineMark.None) (marked ??= []).Add((i, marks[i]));
        MarkedLines = marked is null ? [] : marked;
        Changed?.Invoke();
    }

    public IReadOnlyList<Diagnostic> Problems { get; private set; } = [];

    public void SetProblems(IEnumerable<Diagnostic> problems)
    {
        Problems = [.. problems.OrderBy(p => p.Span.Start)];
        Changed?.Invoke();
    }

    public static Document Open(string path, AppSettings settings, Action<Action> post)
    {
        if (Directory.Exists(path)) throw new IOException($"{System.IO.Path.GetFileName(path)} はフォルダです");
        if (!File.Exists(path)) return new(path, System.IO.Path.GetFileName(path), new TextBuffer(), NewFormat(settings), null, settings, post);
        var (lines, format, stamp) = TextFile.Load(path, settings.Editor.Encoding);
        return new(path, System.IO.Path.GetFileName(path), new TextBuffer(lines), format, stamp, settings, post);
    }

    public static Document Untitled(AppSettings settings, Action<Action> post)
        => new(null, $"untitled{(++_untitled == 1 ? "" : $"-{_untitled}")}", new TextBuffer(), NewFormat(settings), null, settings, post);

    static TextFormat NewFormat(AppSettings settings) => TextFormat.Default with { Encoding = settings.Editor.Encoding };

    public static Document FromText(string title, string path, IEnumerable<string> lines, AppSettings settings, Action<Action> post, TextFormat? format = null)
        => new(path, title, new TextBuffer([.. lines]), format ?? TextFormat.Default, null, settings, post) { IsReadOnly = true };

    public static Document ForMerge(string path, TextBuffer buffer, TextFormat format, FileStamp? stamp, AppSettings settings, Action<Action> post, Func<IReadOnlyList<string>> save, Func<byte[], TextFormat> load)
        => new(path, System.IO.Path.GetFileName(path), buffer, format, stamp, settings, post) { Storage = (save, load) };

    public void Replace(IReadOnlyList<string> lines, TextFormat format)
    {
        Format = format;
        Buffer.SetLines(lines);
        Buffer.ForgetEdits();
        Changed?.Invoke();
    }

    public void Save(EditorSettings settings, string? newPath = null, TextEncoding? encoding = null)
    {
        var path = newPath ?? Path ?? throw new InvalidOperationException("The document has no path.");
        if (settings.TrimTrailingWhitespace && Storage is null) LineEdits.TrimTrailingWhitespace(Buffer, Selection.At(Buffer.End));
        if (settings.InsertFinalNewline && Storage is null && Buffer[Buffer.LineCount - 1].Length > 0) Buffer.Replace(TextSpan.At(Buffer.End), "\n");
        var format = Format with { Encoding = encoding ?? Format.Encoding };
        (Stamp, Format) = (TextFile.Save(path, FileLines, format), format);
        if (newPath is not null) Rename(newPath);
        Buffer.MarkSaved();
        Changed?.Invoke();
    }

    public void Rename(string path)
    {
        var canonical = FileNames.Canonical(path);
        var language = System.IO.Path.GetExtension(Path) != System.IO.Path.GetExtension(canonical);
        Path = canonical;
        Title = System.IO.Path.GetFileName(canonical);
        _hasLanguage &= !language;
        IsHighlighted = IsHighlighted;
        Changed?.Invoke();
    }

    (FileStamp? Stamp, bool WasDirty)? _reported;

    public bool ChangedOnDisk => Path is not null && !IsReadOnly && FileStamp.Of(Path) is { } now && now != Stamp;
    /// <summary>False for a change that was reported already. Once the text here has no unsaved changes, the change can be loaded and counts again.</summary>
    public bool HasNewsOnDisk => ChangedOnDisk && _reported != (FileStamp.Of(Path!), IsDirty);

    /// <summary>Another try follows at every tick, so only the first failure in a row is worth a message.</summary>
    public bool ReloadFailed { get; set; }

    public void Reload(EditorSettings settings, TextEncoding? encoding = null)
    {
        if (Storage is { } storage)
        {
            var before = FileStamp.Of(Path!);
            (Format, Stamp) = (storage.Load(File.ReadAllBytes(Path!)), before);
        }
        else
        {
            var (lines, format, stamp) = encoding is { } known ? TextFile.LoadAs(Path!, known) : TextFile.Load(Path!, settings.Encoding);
            (Format, Stamp) = (format, stamp);
            Buffer.SetLines(lines);
        }
        ReloadFailed = false;
        Buffer.MarkSaved();
        Changed?.Invoke();
    }

    public void IgnoreDiskChange() => _reported = (FileStamp.Of(Path!), IsDirty);

    void LoadLanguage()
    {
        _hasLanguage = true;
        if (Path is not null) _ = Highlighter.LoadAsync(Path, _post, () => { Pump(); Changed?.Invoke(); });
    }

    void Pump()
    {
        if (_pumping || Highlighter.IsComplete) return;
        _pumping = true;
        _ = Task.Delay(2).ContinueWith(_ => _post(() =>
        {
            _pumping = false;
            if (Highlighter.Advance(TimeSpan.FromMilliseconds(4))) Pump();
            else Changed?.Invoke();
        }), TaskScheduler.Default);
    }
}
