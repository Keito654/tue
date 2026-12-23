#:package XenoAtom.Terminal.UI@3.13.0
#:property PublishAot=false
// Feeds CodeEditor the exact event streams that check.cs observed from the Windows key handler.
using System.Runtime.CompilerServices;
using XenoAtom.Terminal;
using XenoAtom.Terminal.Backends;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Hosting;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Testing;

string Type(string input, bool textForSurrogates, bool workaround)
{
    var backend = new InMemoryTerminalBackend(new TerminalSize(60, 10), null);
    var terminal = new TerminalInstance(backend, new TerminalOptions());
    var editor = new CodeEditor("");
    char high = '\0';
    if (workaround) editor.KeyDown((_, e) =>
    {
        if (e.Char is not { } c || !char.IsSurrogate(c)) return;
        if (char.IsHighSurrogate(c)) high = c;
        else if (high != 0) { Access.RaiseEvent(editor, Visual.TextInputEvent, new TextInputEventArgs { Text = new string([high, c]) }); high = '\0'; }
        e.Handled = true;
    });
    var app = new TerminalApp(editor, terminal, new TerminalAppOptions { HostKind = TerminalHostKind.Fullscreen });
    using var driver = new TerminalAppDriver(app);
    driver.Start(); app.Focus(editor);
    foreach (var c in input)
    {
        backend.PushEvent(new TerminalKeyEvent { Key = TerminalKey.Unknown, Char = c });
        if (!char.IsSurrogate(c) || textForSurrogates) backend.PushEvent(new TerminalTextEvent { Text = c.ToString() });
        driver.Tick();
    }
    driver.Tick(); driver.Stop();
    return editor.Text ?? "";
}
const string want = "あ\U00020B9Fる👍x";
foreach (var (name, text, fix) in new[] { ("default route, no fix", false, false), ("default route, fixed", false, true), ("vt route, no fix", true, false) })
{ var got = Type(want, text, fix); Console.WriteLine($"{name,-22} ok={got == want,-5} got={got} [{string.Join(" ", got.Select(c => ((int)c).ToString("X4")))}]"); }

static class Access
{
    // RaiseEvent is protected internal, so an app outside the library cannot call it directly.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "RaiseEvent")]
    public static extern void RaiseEvent<T>(Visual v, RoutedEvent<T> e, T args) where T : RoutedEventArgs;
}
