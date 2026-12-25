using System.ComponentModel;
using Tue.Text;
using XenoAtom.Terminal.UI;

namespace Tue.App;

sealed record CopiedText(string Text, IReadOnlyList<string>? Pieces = null, bool IsLine = false)
{
    public static implicit operator CopiedText(string text) => new(text);
}

/// <summary>The system clipboard, with a copy kept here for systems without one, such as a bare SSH session.</summary>
static class Clipboard
{
    static CopiedText _last = "";

    public static void Copy(TerminalApp? app, CopiedText copied)
    {
        _last = copied;
        try { app?.Terminal.Clipboard.TrySetText(copied.Text); }
        catch (Exception e) when (e is IOException or InvalidOperationException or Win32Exception) { }
    }

    public static string Text(TerminalApp? app)
    {
        try { return app?.Terminal.Clipboard.TryGetText(out var text) == true && text is { Length: > 0 } ? TextBuffer.WithLineFeeds(text) : _last.Text; }
        catch (Exception e) when (e is IOException or InvalidOperationException or Win32Exception) { return _last.Text; }
    }

    public static CopiedText Recall(string text) => text == _last.Text ? _last : text;
}
