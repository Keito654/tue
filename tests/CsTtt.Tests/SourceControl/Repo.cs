using CsTtt.App;
using CsTtt.Git;
using CsTtt.SourceControl;

namespace CsTtt.Tests.SourceControl;

/// <summary>The app in a folder that is a git repository.</summary>
static class Repo
{
    /// <summary>A repository whose files are all committed.</summary>
    public static TestApp Create(params (string Path, string Text)[] files) => Create(100, 30, files);

    public static TestApp Create(int columns, int rows, params (string Path, string Text)[] files)
    {
        var app = new TestApp(columns, rows, files);
        app.Git("init", "-q", "-b", "main");
        if (files.Length == 0) return app;
        app.Git("add", "--", ".", ":!.settings");
        app.Git("commit", "-qm", "init");
        return app;
    }

    public static string Git(this TestApp app, params string[] args)
    {
        var result = app.TryGit(args);
        return result.Ok ? result.Text : throw new AssertFailedException($"git {string.Join(' ', args)}: {result.Message}");
    }

    public static CliResult TryGit(this TestApp app, params string[] args)
        => Cli.RunAsync("git", app.Root, ["-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false", "-c", "core.autocrlf=false", .. args]).Result;

    static readonly string Loading = "読み込んでいます";

    public static DiffTab Unstaged(this TestApp app, string path) => Open(app, () => Comparisons.OpenUnstaged(app.Workbench, new GitRepository(app.Root), path));
    public static DiffTab Staged(this TestApp app, string path) => Open(app, () => Comparisons.OpenStaged(app.Workbench, new GitRepository(app.Root), path));

    static DiffTab Open(TestApp app, Action open)
    {
        open();
        app.Tick();
        app.WaitFor(() => !app.Screen.Contains(Loading), "the diff");
        return (DiffTab)app.Workbench.ActiveTab!;
    }

    /// <summary>The rows of the screen below the tabs, without the blanks at their ends.</summary>
    public static string[] Rows(this TestApp app) => [.. app.Screen.Split('\n').Skip(2).Select(row => row.TrimEnd())];
    public static string Row(this TestApp app, string text) => app.Rows().First(row => row.Contains(text));
}
