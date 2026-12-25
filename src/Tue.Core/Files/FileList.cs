using System.IO.Enumeration;
using System.Text;
using Tue.Git;

namespace Tue.Files;

/// <summary>Lists the files of a folder, for finding one of them by its name.</summary>
public static class FileList
{
    /// <summary>A folder can be the whole disk, and every key searches the names again. With this many of 135 characters the slowest search took 77 ms on an Apple M5.</summary>
    public const int Most = 100_000;

    /// <summary>Paths from the folder with "/", without .git. They are cut after <see cref="Most"/>.</summary>
    /// <param name="showHidden">Whether to list what begins with a dot, or lies in a folder that does.</param>
    /// <param name="showIgnored">Whether to list what Git ignores.</param>
    /// <exception cref="IOException">The folder cannot be read.</exception>
    public static async Task<(string[] Names, bool IsCut)> ReadAsync(string folder, bool showHidden, bool showIgnored, CancellationToken cancel = default)
    {
        string[] ripgrep = ["--no-config", "--no-messages", "--files", "--null", "--glob", "!.git", .. showHidden ? ["--hidden"] : Array.Empty<string>(), .. showIgnored ? ["--no-ignore-vcs"] : Array.Empty<string>()];
        string[] git = ["ls-files", "-z", "--cached", "--others", "--deduplicate", .. showIgnored ? Array.Empty<string>() : ["--exclude-standard"]];
        // 1 means that there are no files, and 2 that some folders could not be read.
        var names = await TryAsync("rg", ripgrep, result => result.Ok || result.ExitCode == 1 || result.Output.Length > 0).ConfigureAwait(false)
            ?? await TryAsync("git", git, result => result.Ok || result.IsCut).ConfigureAwait(false)
            ?? [.. Walk(folder, showHidden, cancel).Take(Most + 1)];
        return ([.. from name in names.Take(Most)
                    let path = OperatingSystem.IsWindows() ? name.Replace('\\', '/') : name
                    where !path.Split('/').Any(part => IsLeftOut(part, showHidden))
                    select path], names.Length > Most);

        async Task<string[]?> TryAsync(string program, string[] args, Func<CliResult, bool> isGood)
        {
            try
            {
                var result = await Cli.RunAsync(program, folder, args, [], cancel, Most).ConfigureAwait(false);
                return isGood(result) ? Encoding.UTF8.GetString(result.Output).Split('\0', StringSplitOptions.RemoveEmptyEntries) : null;
            }
            catch (IOException) { return null; }
        }
    }

    static bool IsLeftOut(ReadOnlySpan<char> name, bool showHidden) => name is ".git" || (!showHidden && name.StartsWith('.'));

    static FileSystemEnumerable<string> Walk(string folder, bool showHidden, CancellationToken cancel)
        => new(folder, (ref FileSystemEntry entry) => Path.GetRelativePath(folder, entry.ToFullPath()), new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 })
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) =>
            {
                cancel.ThrowIfCancellationRequested();
                return !entry.IsDirectory;
            },
            // A link to a folder may lead back up.
            ShouldRecursePredicate = (ref FileSystemEntry entry) => !entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && !IsLeftOut(entry.FileName, showHidden),
        };
}
