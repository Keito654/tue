using System.Text;
using Tue.App;
using Tue.Editing;
using Tue.Git;
using Tue.SourceControl;

namespace Tue.Tests.SourceControl;

static class Repo
{
    public static TestApp Create(params (string Path, string Text)[] files) => Create(100, 30, files);

    public static TestApp Create(int columns, int rows, params (string Path, string Text)[] files) => new(columns, rows, root =>
    {
        TestGit.Run(root, "init", "-q", "-b", "main");
        if (files.Length == 0) return;
        TestGit.Run(root, "add", "--", ".", ":!.settings");
        TestGit.Run(root, "commit", "-qm", "init");
    }, files);

    public static CliResult TryGit(this TestApp app, params string[] args) => Cli.RunAsync("git", app.Root, args).Result;

    static readonly string Loading = "読み込んでいます";

    public static DiffTab Unstaged(this TestApp app, string path) => Open(app, () => Comparisons.OpenUnstaged(app.Workbench, new GitRepository(app.Root), path));
    public static DiffTab Staged(this TestApp app, string path) => Open(app, () => Comparisons.OpenStaged(app.Workbench, new GitRepository(app.Root), path));

    public static TestApp Conflict(string path, string? @base, string? current, string? incoming, string operation = "merge")
    {
        static byte[]? Bytes(string? text) => text is null ? null : Encoding.UTF8.GetBytes(text);
        return Conflict(path, Bytes(@base), Bytes(current), Bytes(incoming), operation);
    }

    public static TestApp Conflict(string path, byte[]? @base, byte[]? current, byte[]? incoming, string operation = "merge", string branch = "topic") => new(100, 30, root =>
    {
        var full = Path.Combine(root, path);
        void Write(byte[]? bytes)
        {
            if (bytes is null) File.Delete(full);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllBytes(full, bytes);
            }
        }
        void Commit(byte[]? bytes, string message = "変更")
        {
            Write(bytes);
            TestGit.Run(root, "add", "-A", "--", ".", ":!.settings");
            TestGit.Run(root, "commit", "-qm", message, "--allow-empty");
        }
        TestGit.Run(root, "init", "-q", "-b", "main");
        if (@base is not null) Write(@base);
        TestGit.Run(root, "add", "-A", "--", ".", ":!.settings");
        TestGit.Run(root, "commit", "-qm", "init");
        TestGit.Run(root, "switch", "-qc", branch);
        Commit(incoming);
        TestGit.Run(root, "switch", "-q", "main");
        Commit(current);
        if (operation == "rebase") { TestGit.Run(root, "switch", "-q", branch); Cli.RunAsync("git", root, ["rebase", "main"]).GetAwaiter().GetResult(); }
        else Cli.RunAsync("git", root, [operation, branch]).GetAwaiter().GetResult();
        Assert.AreNotEqual("", TestGit.Run(root, "ls-files", "-u"), "Git resolved everything itself.");
    }, ("other.txt", "other\n"));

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

    public static string[] Rows(this TestApp app) => [.. app.Screen.Split('\n').Skip(2).Select(row => row.TrimEnd())];
    public static string Row(this TestApp app, string text) => app.Rows().First(row => row.Contains(text));
}
