using Tue.App;
using Tue.Files;
using Tue.Git;
using XenoAtom.Terminal.UI;

namespace Tue.Tests.Explorer;

[TestClass]
public class GitStatusTests
{
    static T Wait<T>(Func<Task<T>> work) => Task.Run(work).GetAwaiter().GetResult();

    static GitStatus Status(TestApp app, string folder = "") => Wait(() => GitStatus.ReadAsync(app.PathOf(folder)));

    static CliResult Git(TestApp app, params string[] args)
        => Wait(() => Cli.RunAsync("git", app.Root, ["-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false", "-c", "init.defaultBranch=main", .. args]));

    static TestApp Repository()
    {
        var app = new TestApp((".gitignore", "out/\n*.log\n"), ("src/変更.cs", "1"), ("src/same.cs", "1"), ("gone/old.cs", "1"), ("名前.txt", "1"));
        Git(app, "init", "-q");
        Git(app, "add", "-A");
        Git(app, "commit", "-qm", "first");
        app.Write("src/変更.cs", "2");
        app.Write("new/か\u3099.txt", "1");
        app.Write("out/deep/x.txt", "1");
        app.Write("a.log", "1");
        File.Delete(app.PathOf("gone/old.cs"));
        Git(app, "mv", "名前.txt", "改名.txt");
        app.Write("staged.txt", "new");
        Git(app, "add", "staged.txt");
        app.Write("staged.txt", "2");
        return app;
    }

    [TestMethod]
    public void Files_and_the_folders_above_them_get_a_state()
    {
        using var app = Repository();
        var status = Status(app);
        Assert.AreEqual(FileState.Modified, status.Of("src/変更.cs"));
        Assert.AreEqual(FileState.Modified, status.Of("src"));
        Assert.AreEqual(FileState.Deleted, status.Of("gone"));
        Assert.AreEqual(FileState.StagedAdded, status.Of("改名.txt"));
        Assert.AreEqual(FileState.Added, status.Of("staged.txt"));
        Assert.AreEqual(FileState.Unchanged, status.Of("src/same.cs"));
        Assert.AreEqual(FileState.Added, status.Of("new/か\u3099.txt"));
        Assert.AreEqual(FileState.Added, status.Of("new"));
        Assert.AreEqual(FileState.Ignored, status.Of("out/deep/x.txt"));
        Assert.AreEqual(FileState.Ignored, status.Of("a.log"));
    }

    [TestMethod]
    public void A_folder_inside_the_repository_gets_the_same_states()
    {
        using var app = Repository();
        Assert.AreEqual(FileState.Modified, Status(app, "src").Of("変更.cs"));
        Assert.AreEqual(FileState.Added, Status(app, "new").Of("が.txt"));
        Assert.AreEqual(FileState.Ignored, Status(app, "out/deep").Of("x.txt"));
    }

    [TestMethod]
    public void Conflicts_are_told_apart_from_changes()
    {
        using var app = Repository();
        Git(app, "commit", "-qam", "ours");
        Git(app, "checkout", "-qb", "other", "HEAD~1");
        app.Write("src/変更.cs", "3");
        Git(app, "commit", "-qam", "theirs");
        Git(app, "merge", "main");
        var status = Status(app);
        Assert.AreEqual(FileState.Conflicted, status.Of("src/変更.cs"));
        Assert.AreEqual(FileState.Conflicted, status.Of("src"));
    }

    [TestMethod]
    public void Without_a_repository_nothing_has_a_state()
    {
        using var app = new TestApp(("a.txt", ""));
        Assert.AreEqual(FileState.Unchanged, Status(app).Of("a.txt"));
    }

    [TestMethod]
    public void The_explorer_colors_changes_and_can_hide_ignored_files()
    {
        using var app = Repository();
        Color ColorOf(string name) { var (x, y) = app.Find(name); return app.Driver.Screen[x, y].Style.TryGetForeground(out var color) ? color : default; }
        app.Workbench.NotifyFilesChanged();
        app.WaitFor(() => ColorOf("src") == Palette.Warning, "the colors");
        Assert.AreEqual(Palette.Success, ColorOf("new"));
        Assert.AreEqual(Palette.Muted, ColorOf("a.log"));
        Assert.AreEqual(Palette.Danger, ColorOf("gone"));
        Assert.AreEqual(Palette.Success, ColorOf("改名.txt"));
        app.Workbench.ChangeSettings(("explorer.dimStagedGitColors", true));
        app.Tick();
        Assert.AreEqual(Palette.StagedSuccess, ColorOf("改名.txt"));
        Assert.AreEqual(Palette.Success, ColorOf("staged.txt"), "It has changes that are not staged too.");
        Git(app, "checkout", "-q", "src");
        app.WaitFor(() => ColorOf("src") == Palette.Text, "the colors after git changed files");

        app.Write(".settings/settings.json", """{ "explorer": { "showGitIgnored": false } }""");
        app.Workbench.OpenSettings();
        app.Press("ctrl+s");
        app.WaitFor(() => !app.Screen.Contains("a.log"), "ignored files to go");
        StringAssert.Contains(app.Screen, "new");
    }

    [TestMethod]
    public void The_explorer_notices_a_file_that_changes_while_git_reads_the_others()
    {
        using var app = new TestApp((".gitattributes", "b.txt filter=slow\n"), ("a.txt", "1"), ("b.txt", "1"), ("new.txt", ""));
        Color ColorOf(string name) { var (x, y) = app.Find(name); return app.Driver.Screen[x, y].Style.TryGetForeground(out var color) ? color : default; }
        Git(app, "init", "-q");
        Git(app, "add", ".gitattributes", "a.txt", "b.txt");
        Git(app, "commit", "-qm", "first");
        app.Workbench.NotifyFilesChanged();
        app.WaitFor(() => ColorOf("new.txt") == Palette.Success, "the first colors");

        // Git reads the files by name. The filter holds it at the second one, after it is done with the first.
        Git(app, "config", "filter.slow.clean", "touch .git/reached; while [ ! -e .git/go ]; do sleep 0.05; done; cat");
        app.Write("b.txt", "2");
        app.WaitFor(() => File.Exists(app.PathOf(".git/reached")), "git to reach b.txt");
        app.Write("a.txt", "2");
        app.Write(".git/go", "");

        app.WaitFor(() => ColorOf("b.txt") == Palette.Warning, "the color of b.txt");
        app.WaitFor(() => ColorOf("a.txt") == Palette.Warning, "the color of a.txt");
    }
}
