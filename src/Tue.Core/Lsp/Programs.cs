namespace Tue.Lsp;

/// <summary>Finds programs without the help of the system, which on Windows looks in the current folder first. That folder may hold anything.</summary>
public static class Programs
{
    /// <summary>What Windows can start. The rest of PATHEXT needs a program of its own.</summary>
    static readonly string[] Endings = OperatingSystem.IsWindows() ? [".com", ".exe", ".bat", ".cmd"] : [""];

    public static string SearchPath { get; set; } = Environment.GetEnvironmentVariable("PATH") ?? "";

    public static IEnumerable<string> Folders => SearchPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Select(folder => folder.Trim('"')).Where(Path.IsPathFullyQualified);

    public static string? Find(string name)
    {
        if (Path.IsPathFullyQualified(name)) return Candidates(name).FirstOrDefault(CanRun);
        return Path.GetFileName(name) == name ? Folders.SelectMany(folder => Candidates(Path.Combine(folder, name))).FirstOrDefault(CanRun) : null;
    }

    static IEnumerable<string> Candidates(string path)
        => Endings.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) || !OperatingSystem.IsWindows() ? [path] : Endings.Select(ending => path + ending);

    static bool CanRun(string path)
    {
        const UnixFileMode anyone = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        if (!File.Exists(path)) return false;
        if (OperatingSystem.IsWindows())
        {
            // Here a link exists even when it leads nowhere. The aliases of the Microsoft Store cannot be resolved, but run.
            try { return File.ResolveLinkTarget(path, returnFinalTarget: true) is not { Exists: false }; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
        }
        try { return (File.GetUnixFileMode(path) & anyone) != 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
