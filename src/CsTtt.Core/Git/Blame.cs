using System.Globalization;

namespace CsTtt.Git;

public sealed record Blame(string Author, DateTimeOffset Time, string Subject)
{
    public static readonly Blame Uncommitted = new("", default, "");

    /// <param name="line">Counted from 1.</param>
    /// <param name="contents">What the file would be if the editor saved it now. Null when the file itself is up to date.</param>
    /// <returns>Null when git knows nothing about the line.</returns>
    public static async Task<Blame?> ReadAsync(string file, int line, byte[]? contents)
    {
        string[] from = contents is null ? [] : ["--contents", "-"];
        if (GitRepository.FindRootDirectory(file) is { } repoRoot)
        {
            var repo = new GitRepository(repoRoot);
            var relative = repo.Relative(file);
            var result = await RunAsync(repoRoot, relative, line, from, contents).ConfigureAwait(false);
            if (!result.Ok && OperatingSystem.IsWindows() && await repo.ResolveTrackedPathAsync(relative).ConfigureAwait(false) is { } tracked && tracked != relative)
                result = await RunAsync(repoRoot, tracked, line, from, contents).ConfigureAwait(false);
            return result.Ok ? Parse(result.Text) : null;
        }
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GIT_DIR")) || Path.GetDirectoryName(file) is not { Length: > 0 } folder) return null;
        var fallback = await RunAsync(folder, Path.GetFileName(file), line, from, contents).ConfigureAwait(false);
        return fallback.Ok ? Parse(fallback.Text) : null;
    }

    static Task<CliResult> RunAsync(string folder, string path, int line, string[] from, byte[]? contents)
        => Cli.RunAsync("git", folder, ["blame", "--porcelain", "--encoding=UTF-8", "-L", $"{line},{line}", .. from, "--", path], contents ?? []);

    static Blame Parse(string porcelain)
    {
        if (porcelain.StartsWith("0000000000", StringComparison.Ordinal)) return Uncommitted;
        var blame = Uncommitted;
        foreach (var rawLine in porcelain.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.StartsWith("author ", StringComparison.Ordinal)) blame = blame with { Author = line[7..] };
            else if (line.StartsWith("author-time ", StringComparison.Ordinal)) blame = blame with { Time = DateTimeOffset.FromUnixTimeSeconds(long.Parse(line[12..], CultureInfo.InvariantCulture)) };
            else if (line.StartsWith("summary ", StringComparison.Ordinal)) blame = blame with { Subject = line[8..] };
        }
        return blame;
    }
}

public static class RelativeTime
{
    public static string Describe(DateTimeOffset time, DateTimeOffset now) => (now - time) switch
    {
        { TotalMinutes: < 1 } => "たった今",
        { TotalHours: < 1 } age => $"{(int)age.TotalMinutes} 分前",
        { TotalDays: < 1 } age => $"{(int)age.TotalHours} 時間前",
        { TotalDays: < 30 } age => $"{(int)age.TotalDays} 日前",
        { TotalDays: < 365 } age => $"{(int)(age.TotalDays / 30)} か月前",
        var age => $"{(int)(age.TotalDays / 365)} 年前",
    };
}
