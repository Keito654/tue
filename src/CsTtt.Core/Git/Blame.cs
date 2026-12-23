using System.Globalization;

namespace CsTtt.Git;

/// <summary>Who last changed a line.</summary>
public sealed record Blame(string Author, DateTimeOffset Time, string Subject)
{
    /// <summary>Stands for a line that is not in any commit yet.</summary>
    public static readonly Blame Uncommitted = new("", default, "");

    /// <param name="line">Counted from 1.</param>
    /// <param name="contents">What the file would be if the editor saved it now. Null when the file itself is up to date.</param>
    /// <returns>Null when git knows nothing about the line.</returns>
    public static async Task<Blame?> ReadAsync(string file, int line, byte[]? contents)
    {
        string[] from = contents is null ? [] : ["--contents", "-"];
        var result = await Cli.RunAsync("git", Path.GetDirectoryName(file)!, ["blame", "--porcelain", "--encoding=UTF-8", "-L", $"{line},{line}", .. from, "--", Path.GetFileName(file)], contents ?? []).ConfigureAwait(false);
        return result.Ok ? Parse(result.Text) : null;
    }

    static Blame Parse(string porcelain)
    {
        if (porcelain.StartsWith("0000000000", StringComparison.Ordinal)) return Uncommitted;
        var blame = Uncommitted;
        foreach (var line in porcelain.Split('\n'))
        {
            if (line.StartsWith("author ", StringComparison.Ordinal)) blame = blame with { Author = line[7..] };
            else if (line.StartsWith("author-time ", StringComparison.Ordinal)) blame = blame with { Time = DateTimeOffset.FromUnixTimeSeconds(long.Parse(line[12..], CultureInfo.InvariantCulture)) };
            else if (line.StartsWith("summary ", StringComparison.Ordinal)) blame = blame with { Subject = line[8..] };
        }
        return blame;
    }
}

public static class RelativeTime
{
    /// <summary>Such as "3 日前".</summary>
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
