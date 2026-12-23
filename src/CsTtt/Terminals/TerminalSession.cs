using System.Buffers;
using System.Diagnostics;
using System.IO.Pipelines;
using System.Text;
using System.Threading.Channels;
using CsTtt.Settings;
using Porta.Pty;

namespace CsTtt.Terminals;

/// <summary>A program in a pseudo terminal, and the screen it draws on.</summary>
/// <remarks>The screen belongs to the UI thread. Reading and writing the pseudo terminal happens in the background.</remarks>
sealed class TerminalSession
{
    // The screen takes in at most one batch per frame, which costs a few milliseconds. Typing stays smooth while a
    // program floods the terminal, and the program has to wait instead of filling the memory.
    const int BatchBytes = 256 * 1024;
    static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(16);
    // One update of a program often arrives in several pieces. Showing it half done flickers and moves the IME.
    static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(2);
    static readonly TimeSpan LongestWait = TimeSpan.FromMilliseconds(12);
    static readonly TimeSpan UnfinishedLimit = TimeSpan.FromMilliseconds(100);
    static readonly TimeSpan KillGrace = TimeSpan.FromMilliseconds(300);

    readonly Channel<string> _input = Channel.CreateUnbounded<string>(new() { SingleReader = true });
    readonly string _program;
    readonly string[] _arguments;
    readonly string _folder;
    readonly Action<Action> _post;
    Task<IPtyConnection>? _starting;
    IPtyConnection? _pty;
    bool _typed;
    bool _heldBack;

    public TerminalSession(TerminalSettings settings, string folder, Action<Action> post)
    {
        _program = settings.Shell.Length > 0 ? settings.Shell : DefaultShell;
        (_arguments, _folder, _post) = (settings.Args, folder, post);
        Title = Path.GetFileNameWithoutExtension(_program);
        Screen = new XTerm.Terminal(new XTerm.Options.TerminalOptions
        {
            Scrollback = Math.Clamp(settings.Scrollback, 0, 100_000),
            WordSeparators = " ()[]{}<>'\"`,;|│",
            // Features that this app cannot show or encode must not be advertised to programs.
            KittyKeyboardEnabled = false, SixelEnabled = false, KittyGraphicsEnabled = false, ITerm2ImagesEnabled = false,
            KittyNotificationsEnabled = false, PointerShapesEnabled = false, ClipboardWriteEnabled = false,
        }) { AlternateScrollDefault = true };
        Screen.DataReceived += (_, e) => Send(e.Data);
        Screen.TitleChanged += (_, e) =>
        {
            Title = string.IsNullOrWhiteSpace(e.Title) ? Path.GetFileNameWithoutExtension(_program) : e.Title.ReplaceLineEndings(" ");
            TitleChanged?.Invoke();
        };
        // The view stays on the same lines when old ones fall out of the scrollback.
        Screen.Buffer.Trimmed += count => { if (!Screen.Buffer.IsAtBottom) Screen.Buffer.ScrollDisp(-count); };
        // The pane decides the size. With huge numbers, as in binary files, these sequences would also hang the app or fail.
        Screen.RegisterCsiHandler("t", p => p.GetParam(0) >= 24);
        Screen.RegisterCsiHandler("*|", _ => true);
        Screen.RegisterCsiHandler("I", p => p.GetParam(0) > Screen.Cols);
        Screen.RegisterCsiHandler("$x", p => !Rune.IsValid(p.GetParam(0)));
    }

    public XTerm.Terminal Screen { get; }
    public string Title { get; private set; }

    /// <summary>The screen should be drawn again.</summary>
    public event Action? Changed;
    public event Action? TitleChanged;
    /// <summary>The program ended by itself, or could not start. The text tells why when that is a failure.</summary>
    public event Action<string?>? Ended;

    static string DefaultShell => OperatingSystem.IsWindows()
        ? Find("pwsh") is null ? "powershell" : "pwsh"
        : Environment.GetEnvironmentVariable("SHELL") is { Length: > 0 } shell ? shell : "/bin/sh";

    static string? Find(string program)
    {
        string[] names = OperatingSystem.IsWindows() ? [program, program + ".exe"] : [program];
        string[] folders = Path.GetFileName(program) == program ? (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator) : [""];
        return folders.SelectMany(folder => names.Select(name => Path.Combine(folder, name))).FirstOrDefault(File.Exists);
    }

    /// <summary>Follows the size of the pane. The first call starts the program, so its first output already fits.</summary>
    public void Resize(int columns, int rows)
    {
        if (_stopping is not null || (_starting is not null && (columns, rows) == (Screen.Cols, Screen.Rows))) return;
        Screen.Selection.ClearSelection();
        Screen.Resize(columns, rows);
        if (_starting is null)
        {
            _starting = Task.Run(() => Start(columns, rows));
            _ = Run(_starting);
        }
        else ResizeProgram();
        Changed?.Invoke();
    }

    void ResizeProgram()
    {
        try { _pty?.Resize(Screen.Cols, Screen.Rows); }
        catch (InvalidOperationException) { } // It is about to end.
    }

    Task<IPtyConnection> Start(int columns, int rows)
    {
        var path = Find(_program) ?? throw new FileNotFoundException($"シェルが見つかりません: {_program}");
        return PtyProvider.SpawnAsync(new PtyOptions
        {
            App = path, CommandLine = _arguments, Cwd = _folder, Cols = columns, Rows = rows, UseAsyncIo = true,
            // The outer terminal's name would make programs use features that only that terminal has.
            Environment = new Dictionary<string, string> { ["TERM"] = "xterm-256color", ["COLORTERM"] = "truecolor", ["TERM_PROGRAM"] = "cs-ttt", ["TERM_PROGRAM_VERSION"] = "" },
        }, CancellationToken.None);
    }

    async Task Run(Task<IPtyConnection> starting)
    {
        try
        {
            var pty = await starting.ConfigureAwait(false);
            _post(() => { _pty = pty; ResizeProgram(); });
            pty.ProcessExited += (_, _) => StopReading(pty);
            if (pty.HasExited) StopReading(pty);
            _ = Write(pty.WriterStream);
            await Read(pty.ReaderStream).ConfigureAwait(false);
            var failed = pty.WaitForExit(500) && pty.ExitCode != 0;
            _post(() => Ended?.Invoke(failed && !_typed ? $"{Path.GetFileName(_program)} が終了しました (コード {pty.ExitCode}): {LastLine()}" : null));
        }
        catch (Exception e)
        {
            _post(() => Ended?.Invoke($"ターミナルを開始できません: {(e is DllNotFoundException ? "libporta_pty を cs-ttt と同じフォルダに置いてください" : e.Message)}"));
        }
    }

    /// <summary>A background job can keep the terminal open after the shell is gone.</summary>
    static async void StopReading(IPtyConnection pty)
    {
        await Task.Delay(200).ConfigureAwait(false);
        pty.ReaderStream.Dispose();
    }

    string LastLine()
    {
        for (var y = Screen.Buffer.Y; y >= 0; y--)
            if (Screen.Buffer.Lines[Screen.Buffer.YBase + y]?.TranslateToString(trimRight: true) is { Length: > 0 } line) return line;
        return "";
    }

    // ---- Input ----

    /// <summary>Sends what the user typed.</summary>
    public void Type(string text)
    {
        _typed = true;
        Send(text);
    }

    /// <summary>Sends without waiting. A program that does not read its input must not block the UI.</summary>
    public void Send(string text)
    {
        if (text.Length > 0) _input.Writer.TryWrite(text);
    }

    async Task Write(Stream input)
    {
        try
        {
            await foreach (var text in _input.Reader.ReadAllAsync().ConfigureAwait(false))
                await input.WriteAsync(Encoding.UTF8.GetBytes(text)).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { } // The program is gone.
    }

    // ---- Output ----

    async Task Read(Stream output)
    {
        var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: BatchBytes, resumeWriterThreshold: BatchBytes / 2, useSynchronizationContext: false));
        _ = Fill(output, pipe.Writer);
        var reader = pipe.Reader;
        using var timer = new Timer(_ => reader.CancelPendingRead());
        while (true)
        {
            var read = await reader.ReadAsync().ConfigureAwait(false);
            var started = Stopwatch.GetTimestamp();
            while (read is { IsCompleted: false, IsCanceled: false } && read.Buffer.Length < BatchBytes && Stopwatch.GetElapsedTime(started) < LongestWait)
            {
                reader.AdvanceTo(read.Buffer.Start, read.Buffer.End);
                timer.Change(Quiet, Timeout.InfiniteTimeSpan);
                read = await reader.ReadAsync().ConfigureAwait(false);
            }
            timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            var heldBack = await OnUi(() => Apply(read.Buffer)).ConfigureAwait(false);
            reader.AdvanceTo(read.Buffer.End);
            if (read.IsCompleted) return;
            await Task.Delay(Frame).ConfigureAwait(false);
            if (heldBack) timer.Change(UnfinishedLimit, Timeout.InfiniteTimeSpan);
        }
    }

    static async Task Fill(Stream output, PipeWriter writer)
    {
        try { await output.CopyToAsync(writer).ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { } // The program is gone.
        await writer.CompleteAsync().ConfigureAwait(false);
    }

    Task<T> OnUi<T>(Func<T> action)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _post(() => done.SetResult(action()));
        return done.Task;
    }

    /// <summary>Returns true when the program is in the middle of a synchronized update, and drawing waits for the rest.</summary>
    bool Apply(ReadOnlySequence<byte> output)
    {
        var (columns, rows) = (Screen.Cols, Screen.Rows);
        try
        {
            foreach (var part in output) Screen.Write(part.Span);
        }
        // A sequence that the emulator cannot handle must not take the editor and its unsaved files down.
        catch (Exception) { Screen.Buffer.SetCursor(Screen.Buffer.X, Screen.Buffer.Y); }
        // Programs can ask for 132 columns.
        if ((columns, rows) != (Screen.Cols, Screen.Rows)) Screen.Resize(columns, rows);
        _heldBack = Screen.SynchronizedOutput && !_heldBack;
        if (!_heldBack) Changed?.Invoke();
        return _heldBack;
    }

    // ---- End ----

    Task? _stopping;

    /// <summary>Ends the program and what it runs in the foreground.</summary>
    public Task Stop() => _stopping ??= Kill();

    async Task Kill()
    {
        _input.Writer.TryComplete();
        if (_starting is null) return;
        try
        {
            using var pty = await _starting.ConfigureAwait(false);
            await pty.KillAsync(entireProcessTree: true, KillGrace).ConfigureAwait(false);
        }
        catch (Exception) { } // It never started, or it is already gone.
    }
}
