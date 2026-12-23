namespace CsTtt.Lsp;

public static class DocumentUri
{
    /// <summary>The form that VS Code sends, because every server is tried with it.</summary>
    public static string From(string path)
    {
        var escaped = string.Join('/', path.Split(Path.DirectorySeparatorChar).Select(Uri.EscapeDataString));
        if (!OperatingSystem.IsWindows()) return "file://" + escaped;
        return path is [var drive, ':', ..] ? $"file:///{char.ToLowerInvariant(drive)}{escaped[1..]}" : "file:" + escaped;
    }

    /// <summary>The absolute path, or null when the address is not one of a file.</summary>
    public static string? ToPath(string uri)
    {
        const string scheme = "file://";
        if (!uri.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return null;
        var path = Uri.UnescapeDataString(uri[scheme.Length..]);
        if (path.Contains('\0')) return null;
        if (!OperatingSystem.IsWindows()) return path is ['/', ..] ? Path.GetFullPath(path) : null;
        if (path is ['/', var drive, ':', ..]) path = $"{char.ToUpperInvariant(drive)}:\\{path[3..].TrimStart('/')}";
        else if (path is ['/', ..] or []) return null;
        else path = @"\\" + path;
        return Path.GetFullPath(path);
    }
}
