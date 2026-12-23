using CsTtt.Git;

namespace CsTtt.Files;

/// <summary>Changes to files and folders. Links are handled as links, never as what they point to.</summary>
/// <remarks>Everything here fails with <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>.</remarks>
public static class FileOperations
{
    /// <summary>Creates an empty file, and the folders above it when the name contains some.</summary>
    public static void CreateFile(string path)
    {
        CheckFree(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        new FileStream(path, FileMode.CreateNew).Dispose();
    }

    public static void CreateFolder(string path)
    {
        CheckFree(path);
        Directory.CreateDirectory(path);
    }

    public static void Rename(string from, string to)
    {
        // Where the file system ignores case, a.txt "exists" when a file is renamed to A.txt.
        if (!string.Equals(FileNames.Fold(from), FileNames.Fold(to), StringComparison.Ordinal)) CheckFree(to);
        if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
    }

    /// <summary>Copies a file or a whole folder next to itself and returns the new path.</summary>
    public static string Duplicate(string path)
    {
        var target = FreeCopyName(path);
        try { Copy(path, target); }
        catch when (Exists(target))
        {
            try { Delete(target); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
        return target;
    }

    /// <summary>"a.txt" becomes "a copy.txt", then "a copy 2.txt".</summary>
    static string FreeCopyName(string path)
    {
        var (folder, name) = (Path.GetDirectoryName(path)!, Path.GetFileName(path));
        var dot = IsRealFolder(path) ? -1 : name.LastIndexOf('.');
        var (stem, extension) = dot > 0 ? (name[..dot], name[dot..]) : (name, "");
        for (var i = 1; ; i++)
            if (Path.Combine(folder, $"{stem} copy{(i == 1 ? "" : $" {i}")}{extension}") is var target && !Exists(target)) return target;
    }

    static void Copy(string from, string to)
    {
        if (new FileInfo(from).LinkTarget is { } link) File.CreateSymbolicLink(to, link);
        else if (Directory.Exists(from))
        {
            // Listed first: a new folder inside its own source would otherwise be copied without end.
            var entries = Directory.GetFileSystemEntries(from);
            Directory.CreateDirectory(to);
            foreach (var entry in entries) Copy(entry, Path.Combine(to, Path.GetFileName(entry)));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(to, File.GetUnixFileMode(from));
        }
        else File.Copy(from, to);
    }

    /// <summary>Deletes for good.</summary>
    public static void Delete(string path)
    {
        if (IsRealFolder(path)) Directory.Delete(path, recursive: true);
        else File.Delete(path);
    }

    /// <summary>Moves to the trash of the system. It never deletes when that is not possible.</summary>
    public static async Task TrashAsync(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        var result = OperatingSystem.IsMacOS()
            ? await Cli.RunAsync("/usr/bin/trash", folder, ["-s", path]).ConfigureAwait(false)
            : await Cli.RunAsync("gio", folder, ["trash", "--", path]).ConfigureAwait(false);
        if (!result.Ok) throw new IOException(result.Message);
    }

    static bool IsRealFolder(string path) => new DirectoryInfo(path) is { Exists: true, LinkTarget: null };
    static bool Exists(string path) => Path.Exists(path) || new FileInfo(path).LinkTarget is not null;

    static void CheckFree(string path)
    {
        if (Exists(path)) throw new IOException($"{Path.GetFileName(path)} は既にあります");
    }
}
