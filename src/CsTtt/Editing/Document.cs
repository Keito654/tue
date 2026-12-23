using CsTtt.Settings;
using CsTtt.Text;

namespace CsTtt.Editing;

enum LineMark : byte { None, Added, Modified, RemovedAbove }

/// <summary>An open text and where it is stored. Every view of the same file shares one document.</summary>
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
        if (settings.Editor.SyntaxHighlighting) LoadLanguage();
        buffer.Changed += _ => { Pump(); Changed?.Invoke(); };
    }

    public string? Path { get; private set; }
    public string Title { get; private set; }
    public TextBuffer Buffer { get; }
    public TextFormat Format { get; private set; }
    public Highlighter Highlighter { get; private set; }
    public Indentation Indentation { get; set; }
    /// <summary>State of the file when it was last read or written, null when it is not on disk.</summary>
    public FileStamp? Stamp { get; private set; }
    /// <summary>True for text that must not be edited, such as an old version in a diff.</summary>
    public bool IsReadOnly { get; init; }
    public bool IsDirty => !IsReadOnly && Buffer.IsDirty;

    /// <summary>Raised on the UI thread when text, colors, marks, name or saved state changed. Views redraw on it.</summary>
    public event Action? Changed;

    /// <summary>One mark per line against the staged version, shown in the gutter. Set by source control.</summary>
    public IReadOnlyList<LineMark> Marks { get; private set; } = [];

    public void SetMarks(IReadOnlyList<LineMark> marks)
    {
        Marks = marks;
        Changed?.Invoke();
    }

    /// <exception cref="NotTextException">The file is binary or in an encoding that is not supported.</exception>
    public static Document Open(string path, AppSettings settings, Action<Action> post)
    {
        path = System.IO.Path.GetFullPath(path);
        if (!File.Exists(path)) return new(path, System.IO.Path.GetFileName(path), new TextBuffer(), NewFormat(settings), null, settings, post);
        var (lines, format, stamp) = TextFile.Load(path, settings.Editor.Encoding);
        return new(path, System.IO.Path.GetFileName(path), new TextBuffer(lines), format, stamp, settings, post);
    }

    public static Document Untitled(AppSettings settings, Action<Action> post)
        => new(null, $"untitled{(++_untitled == 1 ? "" : $"-{_untitled}")}", new TextBuffer(), NewFormat(settings), null, settings, post);

    static TextFormat NewFormat(AppSettings settings) => TextFormat.Default with { Encoding = settings.Editor.Encoding };

    /// <summary>Text that is not a file of its own, such as one side of a diff. <paramref name="path"/> only picks the language.</summary>
    public static Document FromText(string title, string path, IEnumerable<string> lines, AppSettings settings, Action<Action> post)
        => new(path, title, new TextBuffer([.. lines]), TextFormat.Default, null, settings, post) { IsReadOnly = true };

    /// <summary>Writes the text, first applying the clean-ups chosen in settings.</summary>
    /// <param name="encoding">Changes how the file is stored from now on.</param>
    /// <exception cref="NotEncodableException">The encoding lacks a character. The file is as before.</exception>
    public void Save(EditorSettings settings, string? newPath = null, TextEncoding? encoding = null)
    {
        var path = newPath ?? Path ?? throw new InvalidOperationException("The document has no path.");
        if (settings.TrimTrailingWhitespace)
            Buffer.Edit(Buffer.End, () =>
            {
                for (var i = 0; i < Buffer.LineCount; i++)
                    if (Buffer[i].TrimEnd(' ', '\t').Length is var kept && kept < Buffer[i].Length) Buffer.Replace(new TextSpan(new(i, kept), new(i, Buffer[i].Length)), "");
            });
        if (settings.InsertFinalNewline && Buffer[Buffer.LineCount - 1].Length > 0) Buffer.Replace(TextSpan.At(Buffer.End), "\n");
        var format = Format with { Encoding = encoding ?? Format.Encoding };
        (Stamp, Format) = (TextFile.Save(path, Buffer.Lines, format), format);
        if (newPath is not null) Rename(newPath);
        Buffer.MarkSaved();
        Changed?.Invoke();
    }

    /// <summary>Follows a file that was renamed or saved elsewhere.</summary>
    public void Rename(string path)
    {
        var language = System.IO.Path.GetExtension(Path) != System.IO.Path.GetExtension(path);
        Path = System.IO.Path.GetFullPath(path);
        Title = System.IO.Path.GetFileName(path);
        if (language) LoadLanguage();
        Changed?.Invoke();
    }

    public bool ChangedOnDisk => Path is not null && !IsReadOnly && FileStamp.Of(Path) is { } now && now != Stamp;

    /// <summary>Takes over the text on disk as an undoable edit.</summary>
    /// <param name="encoding">How to read it. Null detects the encoding.</param>
    public void Reload(EditorSettings settings, TextEncoding? encoding = null)
    {
        var (lines, format, stamp) = encoding is { } known ? TextFile.LoadAs(Path!, known) : TextFile.Load(Path!, settings.Encoding);
        (Format, Stamp) = (format, stamp);
        Buffer.Edit(Buffer.End, () => Buffer.SetLines(lines));
        Buffer.MarkSaved();
        Changed?.Invoke();
    }

    /// <summary>Keeps the text in the editor although the file differs, until the file changes again.</summary>
    public void IgnoreDiskChange() => Stamp = FileStamp.Of(Path!);

    void LoadLanguage()
    {
        if (Path is not null) _ = Highlighter.LoadAsync(Path, _post, () => { Pump(); Changed?.Invoke(); });
    }

    /// <summary>Colors the rest of the text in the background without ever holding the UI for long.</summary>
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

    /// <summary>The token that starts a line comment, or null when the language has none.</summary>
    public string? LineComment => System.IO.Path.GetExtension(Path)?.ToLowerInvariant() switch
    {
        ".py" or ".rb" or ".sh" or ".bash" or ".zsh" or ".fish" or ".yml" or ".yaml" or ".toml" or ".ps1" or ".psm1" or ".pl" or ".r" or ".mk" or ".conf" or ".tf" or ".nix" or ".ex" or ".exs" => "#",
        ".sql" or ".lua" or ".hs" or ".elm" or ".ada" => "--",
        ".vb" or ".vbs" => "'",
        ".ini" or ".asm" or ".clj" or ".lisp" or ".el" => ";",
        ".tex" or ".erl" or ".m" => "%",
        ".bat" or ".cmd" => "REM",
        ".html" or ".xml" or ".css" or ".md" or ".json" or ".csproj" or ".props" or ".slnx" or ".txt" or "" => System.IO.Path.GetFileName(Path) is "Dockerfile" or "Makefile" or ".gitignore" or ".editorconfig" ? "#" : null,
        null => null,
        _ => System.IO.Path.GetFileName(Path) is ".gitignore" or ".env" or ".editorconfig" ? "#" : "//",
    };
}
