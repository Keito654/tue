using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Input;

static class Log
{
    static StreamWriter? _file;
    static readonly long Start = Stopwatch.GetTimestamp();
    public static void Open(string path) => _file = new StreamWriter(path, false, new UTF8Encoding(true)) { AutoFlush = true };
    public static void Write(string message)
    {
        if (_file is null) return;
        lock (_file) _file.WriteLine($"{Stopwatch.GetElapsedTime(Start).TotalMilliseconds,9:F1} {message}");
    }
    public static string Hex(string s) => string.Join(' ', s.Select(c => ((int)c).ToString("X4")));
}

static class SurrogateInput
{
    // The Windows key handler publishes surrogate halves as key events and no text event.
    public static void Repair(CodeEditor editor)
    {
        var high = '\0';
        editor.KeyDown((_, e) =>
        {
            if (e.Char is not { } c || !char.IsSurrogate(c)) return;
            if (char.IsHighSurrogate(c)) high = c;
            else if (high != 0) { RaiseEvent(editor, Visual.TextInputEvent, new TextInputEventArgs { Text = new string([high, c]) }); high = '\0'; }
            e.Handled = true;
        });
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "RaiseEvent")]
    static extern void RaiseEvent<T>(Visual v, RoutedEvent<T> e, T args) where T : RoutedEventArgs;
}

// Same behaviour as harness/child_ime.py, for machines without Python.
static class ChildIme
{
    public static void Run()
    {
        Console.OutputEncoding = Encoding.UTF8; Console.InputEncoding = Encoding.UTF8;
        var text = ""; Console.Write("\x1b[2J\x1b[?25l");
        for (var n = 0; ; n++)
        {
            while (Console.KeyAvailable)
            {
                var c = Console.ReadKey(true).KeyChar;
                if (c == 3) { Console.Write("\x1b[?25h"); return; }
                if (c is '\b' or '\x7f') text = text.Length > 0 ? text[..^1] : text; else if (!char.IsControl(c)) text += c;
            }
            Console.Write($"\x1b[1;1H\x1b[33mspinner {n:D6}\x1b[0m"); Console.Write($"\x1b[8;40Htokens {n * 7:D7}"); Console.Write($"\x1b[4;1HIME>{text}\x1b[K");
            Console.Write($"\x1b[4;{5 + text.EnumerateRunes().Sum(r => r.Value < 0x1100 ? 1 : 2)}H");
            Thread.Sleep(30);
        }
    }
}
