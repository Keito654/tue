using CsTtt.App;
using CsTtt.Editing;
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

    /// <summary>A repository in the middle of a merge. Null stands for a side that deleted the file, or a base without it.</summary>
    public static TestApp Conflict(string path, string? @base, string? current, string? incoming, string operation = "merge")
    {
        var app = Create(("other.txt", "other\n"));
        void Commit(string? text)
        {
            if (text is null) File.Delete(app.PathOf(path)); else app.Write(path, text);
            app.Git("add", "-A", "--", ".", ":!.settings");
            app.Git("commit", "-qm", "change", "--allow-empty");
        }
        if (@base is not null) Commit(@base);
        app.Git("switch", "-qc", "topic");
        Commit(incoming);
        app.Git("switch", "-q", "main");
        Commit(current);
        // The side that is being replayed on the other one is the incoming one.
        if (operation == "rebase") { app.Git("switch", "-q", "topic"); app.TryGit("rebase", "main"); }
        else app.TryGit(operation, "topic");
        Assert.AreNotEqual("", app.Git("ls-files", "-u"), "Git resolved everything itself.");
        return app;
    }

    public static Tab OpenConflict(this TestApp app, string path)
    {
        Comparisons.OpenConflict(app.Workbench, new GitRepository(app.Root), path);
        app.WaitFor(() => app.Workbench.ActiveTab?.Key.StartsWith("conflict:") == true && !app.Screen.Contains(Loading), "the conflict");
        return app.Workbench.ActiveTab!;
    }

    public static bool IsResolved(this TestApp app) => app.Git("ls-files", "-u") == "";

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
