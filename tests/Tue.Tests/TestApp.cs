using System.Text;
using Tue.App;
using Tue.Editing;
using Tue.Files;
using XenoAtom.Terminal;
using XenoAtom.Terminal.Backends;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Testing;

namespace Tue.Tests;

sealed class TestApp : IDisposable
{
    readonly TerminalInstance _terminal;

    public TestApp(params (string Path, string Text)[] files) : this(100, 30, _ => { }, files) { }
    public TestApp(int columns, int rows, params (string Path, string Text)[] files) : this(columns, rows, _ => { }, files) { }

    public TestApp(int columns, int rows, Action<string> prepare, params (string Path, string Text)[] files)
    {
        Root = Directory.CreateTempSubdirectory("tue-").FullName;
        // macOS reports the temporary folder through a link. Git and the file system then disagree about paths.
        Root = new DirectoryInfo(Root).ResolveLinkTarget(true)?.FullName ?? (Root.StartsWith("/var/") ? "/private" + Root : Root);
        foreach (var (path, text) in files) Write(path, text);
        prepare(Root);
        Workbench = new Workbench(Root, PathOf(".settings/settings.json"));
        Features.Register(Workbench);
        _terminal = new TerminalInstance(new InMemoryTerminalBackend(new TerminalSize(columns, rows)));
        Driver = new TerminalAppDriver(new TerminalApp(Workbench.View, _terminal, Workbench.Options));
        Workbench.Attach(Driver.App);
        Driver.Start();
        Tick();
    }

    public string Root { get; }
    public Workbench Workbench { get; }
    public TerminalAppDriver Driver { get; }
    public EditorView Editor => Workbench.ActiveEditor ?? throw new AssertFailedException("No editor is open.");
    public string Text => string.Join('\n', Editor.Document.Buffer.Lines);
    public string Screen => Driver.Screen.GetText();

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

    public void Press(params string[] keys)
    {
        foreach (var stroke in keys.SelectMany(k => k.Split(' ')))
        {
            Driver.SendRaw(Vt(stroke));
            Tick();
        }
    }

    static string Vt(string stroke)
    {
        var parts = stroke.Split('+');
        var (shift, alt, ctrl) = (parts.Contains("shift"), parts.Contains("alt"), parts.Contains("ctrl"));
        var modifier = 1 + (shift ? 1 : 0) + (alt ? 2 : 0) + (ctrl ? 4 : 0);
        string Csi(string number, char final) => modifier == 1 ? (final == '~' ? $"\e[{number}~" : $"\e[{final}") : $"\e[{(number == "" ? "1" : number)};{modifier}{final}";
        return parts[^1] switch
        {
            "up" => Csi("", 'A'), "down" => Csi("", 'B'), "right" => Csi("", 'C'), "left" => Csi("", 'D'),
            "home" => Csi("", 'H'), "end" => Csi("", 'F'),
            "delete" => Csi("3", '~'), "pageup" => Csi("5", '~'), "pagedown" => Csi("6", '~'),
            "f2" => "\eOQ", "f3" => modifier == 1 ? "\eOR" : Csi("", 'R'), "f6" => Csi("17", '~'), "f7" => Csi("18", '~'), "f8" => Csi("19", '~'), "f12" => Csi("24", '~'),
            "enter" => modifier == 1 ? "\r" : $"\e[27;{modifier};13~",
            "escape" => "\e", "backspace" => alt ? "\e\x7f" : "\x7f",
            "tab" => shift ? "\e[Z" : "\t",
            "space" => ctrl ? "\0" : " ",
            "/" when ctrl => "\x1f",
            [var c] when ctrl => ((char)(char.ToUpperInvariant(c) - '@')).ToString(),
            [var c] => alt ? $"\e{(shift ? char.ToUpperInvariant(c) : c)}" : c.ToString(),
            _ => throw new ArgumentException($"Unknown key: {stroke}"),
        };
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

    public void ClickOn(string text)
    {
        var (x, y) = Find(text);
        Driver.Click(x, y);
        Tick();
    }

    /// <summary>Clicks the way a terminal reports it, so that quick clicks at one place also count as a double click.</summary>
    public void ClickLikeATerminal(int x, int y) => Type($"\e[<0;{x + 1};{y + 1}M\e[<0;{x + 1};{y + 1}m");

    public void Dispose()
    {
        foreach (var tab in Workbench.Editors.Tabs.ToArray()) Workbench.CloseNow(tab);
        Driver.Dispose();
        _terminal.Dispose();
        try { if (Directory.Exists(Root)) FileOperations.Delete(Root); }
        catch (IOException) { }
    }
}
