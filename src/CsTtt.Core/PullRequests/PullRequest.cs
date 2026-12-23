using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CsTtt.PullRequests;

/// <param name="Repository">The owner and the name, such as "octo/app".</param>
public sealed partial record PullRequestAddress(string Repository, int Number)
{
    public string Url => $"https://github.com/{Repository}/pull/{Number}";

    /// <summary>Reads an address such as "https://github.com/octo/app/pull/12/files".</summary>
    public static PullRequestAddress? Parse(string text)
        => WebAddress().Match(text.Trim()) is { Success: true } match ? new(match.Groups[1].Value, int.Parse(match.Groups[2].Value)) : null;

    /// <summary>The owner and the name of a remote such as "git@github.com:octo/app.git", or null when it is not on GitHub.</summary>
    public static string? RepositoryOf(string remote) => Remote().Match(remote.Trim()) is { Success: true } match ? match.Groups[1].Value : null;

    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?github\.com/([\w.-]+/[\w.-]+)/pull/(\d{1,9})(?:[/?#].*)?$")]
    private static partial Regex WebAddress();

    [GeneratedRegex(@"^(?:\w+://)?(?:[^@/]+@)?github\.com[:/]([\w.-]+/[\w.-]+?)(?:\.git)?/?$")]
    private static partial Regex Remote();
}

public sealed record Author(string Login);

/// <summary>An entry of the list of open pull requests.</summary>
public sealed record OpenPullRequest(int Number, string Title, Author? Author, bool IsDraft);

/// <param name="Status">A word of GitHub, such as "added" or "renamed".</param>
public sealed record ChangedFile(string Path, string? OldPath, string Status, int Additions, int Deletions);

/// <param name="ChangedFiles">The real number of files. GitHub lists the first 3000 only.</param>
public sealed record PullRequest(string Title, Author? Author, string State, bool IsDraft, string Body, string BaseRefName, string HeadRefName, string BaseRefOid, string HeadRefOid, int ChangedFiles)
{
    public IReadOnlyList<ChangedFile> Files { get; init; } = [];

    /// <summary>The commit that the changes started from. The base branch may have moved on since.</summary>
    public string StartOid { get; init; } = "";
}

[JsonSerializable(typeof(PullRequest))]
[JsonSerializable(typeof(ChangedFile))]
[JsonSerializable(typeof(OpenPullRequest[]))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
sealed partial class PullRequestJson : JsonSerializerContext;
