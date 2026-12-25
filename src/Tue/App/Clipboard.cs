using System.ComponentModel;
using Tue.Text;
using XenoAtom.Terminal.UI;

namespace Tue.App;

/// <summary>A copied text with what only the place that it comes from knows.</summary>
/// <param name="Pieces">The texts of several selections, which go to as many carets again.</param>
/// <param name="IsLine">A line that was copied without selecting it. It goes above the line of the caret.</param>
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

    /// <summary>What is known about a text that is pasted, which may have been copied in another program.</summary>
    public static CopiedText Recall(string text) => text == _last.Text ? _last : text;
}
