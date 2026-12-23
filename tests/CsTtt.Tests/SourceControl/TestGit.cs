using CsTtt.Git;

namespace CsTtt.Tests.SourceControl;

/// <summary>Real git for tests, cut off from the settings of the person who runs them.</summary>
static class TestGit
{
    static TestGit()
    {
        void Set(string name, string value) => Environment.SetEnvironmentVariable(name, value);
        Set("GIT_CONFIG_GLOBAL", OperatingSystem.IsWindows() ? "NUL" : "/dev/null");
        Set("GIT_CONFIG_NOSYSTEM", "1");
        foreach (var role in (string[])["AUTHOR", "COMMITTER"])
        {
            Set($"GIT_{role}_NAME", "山田 太郎");
            Set($"GIT_{role}_EMAIL", "taro@example.com");
        }
    }

    public static string Run(string folder, params string[] args)
    {
        var result = Cli.RunAsync("git", folder, args).GetAwaiter().GetResult();
        return result.Ok ? result.Text : throw new AssertFailedException($"git {string.Join(' ', args)}: {result.Message}\n{result.Text}");
    }

    public static string Git(this TestApp app, params string[] args) => Run(app.Root, args);

    /// <summary>An app whose folder is a repository with these files committed.</summary>
    public static TestApp AppWithCommit(params (string Path, string Text)[] files)
    {
        var app = new TestApp(files);
        app.Git("init", "--initial-branch=main");
        app.Git("add", "--all");
        app.Git("commit", "--allow-empty", "--message=最初");
        app.Workbench.NotifyFilesChanged();
        return app;
    }

    /// <summary>Opens the changes panel and waits for the text to appear in it.</summary>
    public static void OpenChanges(this TestApp app, string waitFor)
    {
        app.Press("ctrl+k c");
        app.WaitForText(waitFor);
    }

    public static void WaitForText(this TestApp app, string text) => app.WaitFor(() => app.Screen.Contains(text), $"\"{text}\"");
    public static void WaitForStatus(this TestApp app, string porcelain) => app.WaitFor(() => app.Git("status", "--porcelain").TrimEnd('\n') == porcelain, $"git status to be \"{porcelain}\"");
}
