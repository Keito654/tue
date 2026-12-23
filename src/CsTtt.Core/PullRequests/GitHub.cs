using System.Text.Json;
using CsTtt.Git;

namespace CsTtt.PullRequests;

/// <summary>Reads pull requests with the "gh" command, which also takes care of signing in. Nothing here writes to GitHub.</summary>
/// <remarks>Failures are <see cref="IOException"/>s whose messages tell the user what to do.</remarks>
public static class GitHub
{
    public static async Task<PullRequest> ReadAsync(PullRequestAddress address)
    {
        var viewing = RunAsync("pr", "view", address.Url, "--json", "title,author,state,isDraft,body,baseRefName,headRefName,baseRefOid,headRefOid,changedFiles");
        var listing = RunAsync("api", "--paginate", $"repos/{address.Repository}/pulls/{address.Number}/files?per_page=100",
            "--jq", ".[] | {path: .filename, oldPath: .previous_filename, status, additions, deletions}");
        var request = JsonSerializer.Deserialize(Check(await viewing.ConfigureAwait(false)).Output, PullRequestJson.Default.PullRequest)!;
        var files = Check(await listing.ConfigureAwait(false)).Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonSerializer.Deserialize(line, PullRequestJson.Default.ChangedFile)!);
        // The second page leaves out the files, which are not needed here.
        var start = await RunAsync("api", $"repos/{address.Repository}/compare/{request.BaseRefOid}...{request.HeadRefOid}?per_page=1&page=2", "--jq", ".merge_base_commit.sha").ConfigureAwait(false);
        return request with
        {
            Files = [.. files],
            // Branches without a common commit are compared directly.
            StartOid = IsMissing(start) ? request.BaseRefOid : Check(start).Text.Trim(),
        };
    }

    public static async Task<IReadOnlyList<OpenPullRequest>> ListOpenAsync(string repository)
        => JsonSerializer.Deserialize(Check(await RunAsync("pr", "list", "--repo", repository, "--limit", "200", "--json", "number,title,author,isDraft").ConfigureAwait(false)).Output, PullRequestJson.Default.OpenPullRequestArray)!;

    public static async Task<byte[]> ReadFileAsync(string repository, string commit, string path)
        => Check(await RunAsync("api", $"repos/{repository}/contents/{string.Join('/', path.Split('/').Select(Uri.EscapeDataString))}?ref={commit}", "-H", "Accept: application/vnd.github.raw+json").ConfigureAwait(false)).Output;

    static async Task<CliResult> RunAsync(params string[] args)
    {
        // Every call names its repository, so any folder will do.
        try { return await Cli.RunAsync("gh", Path.GetTempPath(), args).ConfigureAwait(false); }
        catch (IOException e) { throw new IOException("GitHub の CLI (gh) を実行できません。https://cli.github.com からインストールし、端末で gh auth login を実行してください。", e); }
    }

    static bool IsMissing(CliResult result) => !result.Ok && (result.Message.Contains("HTTP 404") || result.Message.Contains("Could not resolve to a"));

    static CliResult Check(CliResult result)
    {
        if (result.Ok) return result;
        bool Says(string text) => result.Message.Contains(text);
        throw new IOException(
            result.ExitCode == 4 || Says("HTTP 401") ? "GitHub にログインしていないか、ログインの期限が切れています。端末で gh auth login を実行してください。"
            : IsMissing(result) ? "見つからないか、見る権限がありません。番号や URL を確かめてください。非公開のリポジトリなら、端末で gh auth status を実行し、使っているアカウントを確かめてください。"
            : Says("dial tcp") || Says("error connecting to") ? "GitHub に接続できません。ネットワークを確かめてください。"
            : $"gh が失敗しました: {result.Message}");
    }
}
