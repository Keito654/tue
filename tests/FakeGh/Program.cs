using System.Text;

var root = Environment.GetEnvironmentVariable("FAKE_GITHUB") ?? "";
if (root.Length > 0 && Directory.Exists(root)) Log(Path.Combine(root, "log"), string.Join(' ', args));
if (File.Exists(Path.Combine(root, "logged-out"))) return Fail("To get started with GitHub CLI, please run:  gh auth login", 4);

string? answer = null;
if (args is ["pr", "list", ..]) answer = "list.json";
else if (args is ["pr", "view", var url, ..])
{
    var number = url[(url.LastIndexOf('/') + 1)..];
    answer = $"view-{number}.json";
    if (!File.Exists(Path.Combine(root, answer)))
        return Fail($"GraphQL: Could not resolve to a PullRequest with the number of {number}. (repository.pullRequest)", 1);
}
else
{
    foreach (var argument in args)
    {
        if (argument.StartsWith("repos/octo/app/pulls/", StringComparison.Ordinal) && argument.Contains("/files", StringComparison.Ordinal))
            answer = "files.jsonl";
        else if (argument.StartsWith("repos/octo/app/compare/", StringComparison.Ordinal))
            answer = "start";
        else if (argument.StartsWith("repos/octo/app/contents/", StringComparison.Ordinal))
        {
            var rest = argument["repos/octo/app/contents/".Length..];
            if (rest.IndexOf("?ref=", StringComparison.Ordinal) is >= 0 and var at)
                answer = $"{rest[(at + 5)..]}/{rest[..at]}";
        }
    }
}

var file = answer is null ? null : Path.Combine(root, answer);
if (file is null || !File.Exists(file)) return Fail("gh: Not Found (HTTP 404)", 1);
using var stdout = Console.OpenStandardOutput();
using var input = File.OpenRead(file);
input.CopyTo(stdout);
return 0;

static int Fail(string message, int code)
{
    using var stderr = Console.OpenStandardError();
    stderr.Write(Encoding.UTF8.GetBytes(message + "\n"));
    return code;
}

static void Log(string path, string line)
{
    var bytes = Encoding.UTF8.GetBytes(line + "\n");
    for (var i = 0; i < 20; i++)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            stream.Write(bytes);
            return;
        }
        catch (IOException) { Thread.Sleep(10); }
    }
}
