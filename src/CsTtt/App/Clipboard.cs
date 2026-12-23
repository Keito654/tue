using System.ComponentModel;
using CsTtt.Text;
using XenoAtom.Terminal.UI;

namespace CsTtt.App;

/// <summary>The system clipboard, with a copy kept here for systems without one, such as a bare SSH session.</summary>
static class Clipboard
{
    static string _last = "";

    public static void Copy(TerminalApp? app, string text)
    {
        _last = text;
        try { app?.Terminal.Clipboard.TrySetText(text); }
        catch (Exception e) when (e is IOException or InvalidOperationException or Win32Exception) { }
    }

    public static string Text(TerminalApp? app)
    {
        try { return app?.Terminal.Clipboard.TryGetText(out var text) == true && text is { Length: > 0 } ? TextBuffer.WithLineFeeds(text) : _last; }
        catch (Exception e) when (e is IOException or InvalidOperationException or Win32Exception) { return _last; }
    }
}
