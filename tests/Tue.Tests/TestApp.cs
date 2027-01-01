using System.Text;
using Tue.App;
using Tue.Editing;
using Tue.Files;
using Tue.Lsp;
using XenoAtom.Terminal;
using XenoAtom.Terminal.Backends;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Testing;

namespace Tue.Tests;

sealed class TestApp : IDisposable
{
    readonly InMemoryTerminalBackend _backend;
    readonly TerminalInstance _terminal;
    readonly KeyEncoding _keys;
    readonly bool _ownsRoot;

    public TestApp(params (string Path, string Text)[] files) : this(100, 30, _ => { }, files) { }
    public TestApp(int columns, int rows, params (string Path, string Text)[] files) : this(columns, rows, _ => { }, files) { }
    public TestApp(int columns, int rows, Action<string> prepare, params (string Path, string Text)[] files) : this(KeyEncoding.Vt, false, columns, rows, prepare, files) { }

    /// <summary>An app in a terminal that sends keys in a certain way. The other constructors take a traditional terminal, and the keys of Windows and Linux on every system.</summary>
    public TestApp(KeyEncoding keys, params (string Path, string Text)[] files) : this(keys, false, 100, 30, _ => { }, files) { }

    public TestApp(KeyEncoding keys, bool isMac, int columns, int rows, Action<string> prepare, params (string Path, string Text)[] files)
        : this(keys, isMac, columns, rows, CreateTempRoot(), ownsRoot: true, sharedLsp: null, prepare, files) { }

    public TestApp(string existingRoot, SharedLspConnector? sharedLsp, int columns = 100, int rows = 30)
        : this(KeyEncoding.Vt, false, columns, rows, FileNames.Real(existingRoot), ownsRoot: false, sharedLsp, _ => { }) { }

    static string CreateTempRoot()
    {
        // On Windows .NET makes the name six characters longer, which would take room from what stands next to it on the screen.
        var root = (OperatingSystem.IsWindows() ? Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"tue-{Path.GetRandomFileName()[..6]}")) : Directory.CreateTempSubdirectory("tue-")).FullName;
        // macOS reports the temporary folder through a link. Git and the file system then disagree about paths.
        return FileNames.Real(root);
    }

    TestApp(KeyEncoding keys, bool isMac, int columns, int rows, string root, bool ownsRoot, SharedLspConnector? sharedLsp, Action<string> prepare, params (string Path, string Text)[] files)
    {
        (_keys, Root, _ownsRoot) = (keys, root, ownsRoot);
        foreach (var (path, text) in files) Write(path, text);
        prepare(Root);
        Workbench = new Workbench(Root, PathOf(".settings/settings.json"), isMac) { TickInterval = TimeSpan.FromMilliseconds(200), RunBackground = SlowWork(), SharedLsp = sharedLsp };
        Features.Register(Workbench);
        _terminal = new TerminalInstance(_backend = new InMemoryTerminalBackend(new TerminalSize(columns, rows)));
        Driver = new TerminalAppDriver(new TerminalApp(Workbench.View, _terminal, Workbench.Options));
        Workbench.Attach(Driver.App);
        Driver.Start();
        // The backend for tests has no way to choose this. The one for Unix also learns it only after the start.
        typeof(TerminalCapabilities).GetProperty(nameof(TerminalCapabilities.ExtendedKeyProtocol))!.SetValue(_terminal.Capabilities, keys switch
        {
            KeyEncoding.Kitty => TerminalExtendedKeyProtocol.KittyKeyboard,
            KeyEncoding.Windows => TerminalExtendedKeyProtocol.WindowsConsole,
            _ => TerminalExtendedKeyProtocol.None,
        });
        Workbench.Commands.Refresh();
        Tick();
    }

    public string Root { get; }
    public Workbench Workbench { get; }
    public TerminalAppDriver Driver { get; }
    public EditorView Editor => Workbench.ActiveEditor ?? throw new AssertFailedException("No editor is open.");
    public string Text => string.Join('\n', Editor.Document.Buffer.Lines);
    public string Screen => Driver.Screen.GetText();
    public string Output => _backend.GetOutText();

    /// <summary>What a terminal shows after all of <see cref="Output"/>, as long as the window kept its size. The library sends only the cells that it thinks have changed, so this can differ from <see cref="Screen"/>.</summary>
    public string Shown
    {
        get
        {
            var (columns, rows) = (Driver.Screen.Width, Driver.Screen.Height);
            var terminal = new XTerm.Terminal(new XTerm.Options.TerminalOptions { Cols = columns, Rows = rows });
            terminal.Write(Output);
            var text = new StringBuilder();
            for (var y = 0; y < rows; y++)
            {
                if (y > 0) text.Append('\n');
                // The emulator does not always mark the second cell of a wide character as such.
                for (var x = 0; x < columns; x += Math.Max(1, terminal.Buffer.Lines[y]![x].Width))
                    text.Append(terminal.Buffer.Lines[y]![x].Content is { Length: > 0 } content ? content : " ");
            }
            return text.ToString();
        }
    }

    /// <summary>The wide characters whose second cell belongs to something else. A terminal shows them over that, often a line of the frame.</summary>
    public string HalfCharacters
    {
        get
        {
            var screen = Driver.Screen;
            return string.Join(' ', from y in Enumerable.Range(0, screen.Height) from x in Enumerable.Range(0, screen.Width)
                                    where CellText.WidthOf(screen[x, y].Text) > 1 && (x + 1 == screen.Width || !screen[x + 1, y].IsWideContinuation) select $"{screen[x, y].Text}({x},{y})");
        }
    }

    public string PathOf(string path) => Path.Combine(Root, path);
    public string Read(string path) => File.ReadAllText(PathOf(path));

    public void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(path))!);
        File.WriteAllText(PathOf(path), text);
    }

    public static byte[] Sjis(string text) => CodePagesEncodingProvider.Instance.GetEncoding("shift_jis", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!.GetBytes(text);
    public void WriteSjis(string path, string text) => File.WriteAllBytes(PathOf(path), Sjis(text));

    public EditorView Open(string path)
    {
        var view = Workbench.OpenFile(PathOf(path))!;
        Tick();
        return view;
    }

    public void Resize(int columns, int rows)
    {
        Driver.Resize(columns, rows);
        Tick();
    }

    public void Tick()
    {
        for (var i = 0; i < 3; i++) Driver.Tick();
    }

    public void WaitFor(Func<bool> condition, string what)
    {
        IOException? refusal = null;
        for (var end = DateTime.UtcNow.AddSeconds(15); !IsMet(); Thread.Sleep(5))
        {
            if (DateTime.UtcNow > end) Assert.Fail($"Timed out waiting for {what}. {refusal?.Message} Focus: {Workbench.Focused?.ToString() ?? "none"}. Screen:\n{Screen}");
            Driver.Tick();
        }
        Tick();

        // Windows does not open a file that another program is still writing.
        bool IsMet()
        {
            refusal = null;
            try { return condition(); }
            catch (IOException e) { refusal = e; return false; }
        }
    }

    public void Type(string text)
    {
        Driver.SendRaw(text);
        Tick();
    }

    /// <summary>Presses keys as this terminal sends them: "ctrl+k ctrl+c", "f12".</summary>
    public void Press(params string[] keys)
    {
        foreach (var stroke in keys.SelectMany(k => k.Split(' ')))
        {
            Driver.SendRaw(KeyBytes.Of(stroke, _keys));
            Tick();
        }
    }

    public (int X, int Y)? Cursor => Workbench.Focused is ICursorProvider provider && provider.TryGetCursorCell(out var x, out var y) ? (x, y) : null;

    public (int X, int Y) Find(string text)
    {
        for (var y = 0; y < Driver.Screen.Height; y++)
        {
            var row = "";
            var starts = new List<int>();
            for (var x = 0; x < Driver.Screen.Width; x++)
            {
                var cell = Driver.Screen[x, y];
                if (cell.IsWideContinuation) continue;
                foreach (var _ in cell.Text) starts.Add(x);
                row += cell.Text;
            }
            if (row.IndexOf(text, StringComparison.Ordinal) is >= 0 and var at) return (starts[at], y);
        }
        throw new AssertFailedException($"\"{text}\" is not on the screen:\n{Screen}");
    }

    public string[] RowsOf(Visual visual)
    {
        var (area, screen) = (visual.Bounds, Driver.Screen);
        return [.. Enumerable.Range(area.Y, area.Height).Select(y => string.Concat(Enumerable.Range(area.X, area.Width).Where(x => !screen[x, y].IsWideContinuation).Select(x => screen[x, y].Text)).TrimEnd())];
    }

    public void ClickOn(string text)
    {
        var (x, y) = Find(text);
        Driver.Click(x, y);
        Tick();
    }

    /// <summary>Clicks the way a terminal reports it, so that quick clicks at one place also count as a double click.</summary>
    public void ClickLikeATerminal(int x, int y) => Type($"\e[<0;{x + 1};{y + 1}M\e[<0;{x + 1};{y + 1}m");

    public void Point(int x, int y) => Type($"\e[<35;{x + 1};{y + 1}M");

    public string Pointer => Output.LastIndexOf("\e]22;", StringComparison.Ordinal) is >= 0 and var at ? Output[(at + 5)..].Split('\e')[0] : "";

    public string PointerAt(int x, int y)
    {
        Point(x, y);
        return Pointer;
    }

    public string PointerAt(string text, int dx = 0) => Find(text) is var (x, y) ? PointerAt(x + dx, y) : "";

    public void PressAt(int x, int y) => Type($"\e[<0;{x + 1};{y + 1}M");
    public void DragTo(int x, int y) => Type($"\e[<32;{x + 1};{y + 1}M");
    public void ReleaseAt(int x, int y) => Type($"\e[<0;{x + 1};{y + 1}m");

    public void Dispose()
    {
        foreach (var tab in Workbench.Editors.Tabs.ToArray()) Workbench.CloseNow(tab);
        Workbench.Quit();
        Driver.Dispose();
        _terminal.Dispose();
        try { if (_ownsRoot && Directory.Exists(Root)) FileOperations.Delete(Root); }
        catch (IOException) { }
    }

    static Func<Func<Task>, Task>? SlowWork()
    {
        if (Environment.GetEnvironmentVariable("TUE_SLOW_WORK") is not { Length: > 0 } setting) return null;
        var parts = setting.Split(',');
        var baseMs = int.Parse(parts[0]);
        var overlapMs = parts.Length > 1 ? int.Parse(parts[1]) : baseMs;
        if (baseMs <= 0 && overlapMs <= 0) return null;
        var nextId = 0;
        return async run =>
        {
            var id = Interlocked.Increment(ref nextId);
            var task = run();
            await task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (!task.IsCanceled)
            {
                if (baseMs > 0) await Task.Delay(baseMs).ConfigureAwait(false);
                if (overlapMs > 0 && Volatile.Read(ref nextId) != id) await Task.Delay(overlapMs).ConfigureAwait(false);
            }
            await task.ConfigureAwait(false);
        };
    }
}
