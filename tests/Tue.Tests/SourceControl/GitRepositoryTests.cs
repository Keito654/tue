using Tue.Files;
using Tue.Git;

namespace Tue.Tests.SourceControl;

[TestClass]
public class GitRepositoryTests
{
    string _root = "";

    [TestInitialize]
    public void CreateRepository()
    {
        _root = Directory.CreateTempSubdirectory("tue-git-").FullName;
        TestGit.Run(_root, "init", "--initial-branch=main");
    }

    [TestCleanup]
    public void Delete()
    {
        if (Directory.Exists(_root)) FileOperations.Delete(_root);
    }

    void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_root, path))!);
        File.WriteAllText(Path.Combine(_root, path), text);
    }

    void CommitAll(string message = "x")
    {
        TestGit.Run(_root, "add", "--all");
        TestGit.Run(_root, "commit", $"--message={message}");
    }

    async Task<GitRepository> Find(string folder = "") => await GitRepository.FindAsync(Path.Combine(_root, folder)) ?? throw new AssertFailedException("No repository found.");

    static string Describe(IEnumerable<Change> changes) => string.Join(" | ", changes.Select(c => $"{c.Kind} {(c.OldPath is null ? "" : c.OldPath + " > ")}{c.Path}"));

    [TestMethod]
    public async Task Status_sorts_changes_by_what_can_be_done_with_them()
    {
        foreach (var name in (string[])["both.txt", "消す.txt", "古い 名前.txt", "日本 語/深い.txt"]) Write(name, $"{name}\n1\n2\n3\n");
        CommitAll();
        Write("both.txt", "staged\n");
        TestGit.Run(_root, "add", "both.txt");
        Write("both.txt", "and more\n");
        File.Delete(Path.Combine(_root, "消す.txt"));
        TestGit.Run(_root, "mv", "古い 名前.txt", "新しい 名前.txt");
        Write("日本 語/深い.txt", "changed\n");
        Write("-dash.txt", "new\n");

        var status = await (await Find()).StatusAsync();

        Assert.AreEqual("Modified both.txt | Renamed 古い 名前.txt > 新しい 名前.txt", Describe(status.Staged));
        Assert.AreEqual("Modified both.txt | Modified 日本 語/深い.txt | Deleted 消す.txt | Untracked -dash.txt", Describe(status.Unstaged));
        Assert.AreEqual("main", status.Branch);
    }

    [TestMethod]
    public async Task Works_before_the_first_commit_and_without_a_branch()
    {
        Write("a.txt", "a\n");
        var repository = await Find();
        var status = await repository.StatusAsync();
        Assert.AreEqual(("main", null), (status.Branch, status.Head));
        await repository.StageAsync(status.Unstaged);
        status = await repository.StatusAsync();
        Assert.AreEqual("Added a.txt", Describe(status.Staged));
        await repository.UnstageAsync(status.Staged);
        Assert.AreEqual("Untracked a.txt", Describe((await repository.StatusAsync()).Unstaged));

        CommitAll();
        TestGit.Run(_root, "checkout", "--detach");
        status = await repository.StatusAsync();
        Assert.IsNull(status.Branch);
        Assert.AreEqual(TestGit.Run(_root, "rev-parse", "HEAD").Trim(), status.Head);
    }

    [TestMethod]
    [DataRow("-dash.txt")]
    [DataRow("a*.txt")]
    [DataRow(":(top)x.txt")]
    [DataRow("空白 と 日本語.txt")]
    [DataRow("か\u3099.txt")]
    public async Task Names_that_look_like_options_or_patterns_mean_only_themselves(string name)
    {
        if (OperatingSystem.IsWindows() && name.AsSpan().ContainsAny('*', ':')) return;
        Write("abc.txt", "1\n");
        Write("x.txt", "1\n");
        Write(name, "1\n");
        var repository = await Find();
        // macOS may report a decomposed name in its composed form.
        var target = (await repository.StatusAsync()).Unstaged.Single(c => c.Path is not ("abc.txt" or "x.txt"));

        await repository.StageAsync([target]);
        Assert.AreEqual($"Added {target.Path}", Describe((await repository.StatusAsync()).Staged));
        TestGit.Run(_root, "commit", "--message=x");
        Write(name, "2\n");
        await repository.DiscardAsync([.. (await repository.StatusAsync()).Unstaged.Where(c => c.Kind == ChangeKind.Modified)]);
        Assert.AreEqual("1\n", File.ReadAllText(Path.Combine(_root, name)));
    }

    [TestMethod]
    public async Task Unstaging_a_rename_also_restores_the_old_name()
    {
        Write("old.txt", "1\n2\n3\n");
        CommitAll();
        TestGit.Run(_root, "mv", "old.txt", "new.txt");
        var repository = await Find();
        await repository.UnstageAsync((await repository.StatusAsync()).Staged);
        var status = await repository.StatusAsync();
        Assert.AreEqual("", Describe(status.Staged));
        Assert.AreEqual("Deleted old.txt | Untracked new.txt", Describe(status.Unstaged));
    }

    [TestMethod]
    public async Task Discarding_an_intended_addition_never_leaves_an_emptied_file()
    {
        Write("old.txt", "1\n2\n3\n");
        CommitAll();
        File.Move(Path.Combine(_root, "old.txt"), Path.Combine(_root, "new.txt"));
        Write("added.txt", "a\n");
        TestGit.Run(_root, "add", "--intent-to-add", "new.txt", "added.txt");
        var repository = await Find();
        var status = await repository.StatusAsync();
        Assert.AreEqual("Added added.txt | Deleted old.txt | Added new.txt", Describe(status.Unstaged));
        Assert.IsTrue(status.Unstaged.Single(c => c.Path == "added.txt").IsOnlyOnDisk);

        await repository.DiscardAsync(status.Unstaged);
        Assert.AreEqual("", TestGit.Run(_root, "status", "--porcelain"));
        Assert.AreEqual("1\n2\n3\n", File.ReadAllText(Path.Combine(_root, "old.txt")));
        Assert.IsFalse(File.Exists(Path.Combine(_root, "new.txt")) || File.Exists(Path.Combine(_root, "added.txt")));
    }

    [TestMethod]
    public async Task Files_keep_the_path_the_folder_was_opened_with()
    {
        Write("sub/a.txt", "a\n");
        var link = _root + "-link";
        Directory.CreateSymbolicLink(link, _root);
        try
        {
            foreach (var folder in (string[])[link, link + "/sub", link + "/sub/"])
                Assert.AreEqual(Path.Combine(link, "sub", "a.txt"), (await GitRepository.FindAsync(folder))!.Absolute("sub/a.txt"));
        }
        finally { FileOperations.Delete(link); }
    }

    [TestMethod]
    public async Task A_folder_outside_of_git_has_no_repository()
    {
        var folder = Directory.CreateTempSubdirectory("tue-none-").FullName;
        try { Assert.IsNull(await GitRepository.FindAsync(folder)); }
        finally { FileOperations.Delete(folder); }
    }

    [TestMethod]
    public async Task The_stamp_changes_when_another_program_stages_or_commits()
    {
        Write("a.txt", "a\n");
        CommitAll();
        var worktree = _root + "-worktree";
        TestGit.Run(_root, "worktree", "add", worktree, "-b", "other");
        try
        {
            var repository = (await GitRepository.FindAsync(worktree))!;
            Assert.AreEqual("other", (await repository.StatusAsync()).Branch);
            var before = repository.LocalStamp();
            await repository.StatusAsync();
            Assert.AreEqual(before, repository.LocalStamp());
            File.WriteAllText(Path.Combine(worktree, "b.txt"), "b\n");
            TestGit.Run(worktree, "add", "b.txt");
            var staged = repository.LocalStamp();
            Assert.AreNotEqual(before, staged);
            TestGit.Run(worktree, "commit", "--message=b");
            Assert.AreNotEqual(staged, repository.LocalStamp());
        }
        finally { FileOperations.Delete(worktree); }
    }

    [TestMethod]
    public async Task History_lists_commits_and_the_files_they_changed()
    {
        Write("古い.txt", "1\n2\n3\n");
        CommitAll("最初");
        TestGit.Run(_root, "mv", "古い.txt", "新しい.txt");
        Write("a.txt", "a\n");
        CommitAll("名前を変更\n\n本文");
        var repository = await Find();
        var head = (await repository.StatusAsync()).Head!;

        var commits = await repository.LogAsync(head, 10);
        CollectionAssert.AreEqual(new[] { "名前を変更", "最初" }, commits.Select(c => c.Subject).ToArray());
        Assert.AreEqual("山田 太郎", commits[0].Author);
        var files = await repository.FilesOfAsync(commits[0]);
        Assert.AreEqual("Added a.txt | Renamed 古い.txt > 新しい.txt", Describe(files));
        StringAssert.Contains((await repository.PatchAsync(commits[0], files[1])).Patch, "rename from 古い.txt");
        Assert.AreEqual("名前を変更\n\n本文", (await repository.PatchAsync(commits[0], null)).Message);
        Assert.AreEqual("Added 古い.txt", Describe(await repository.FilesOfAsync(commits[1])));
    }

    [TestMethod]
    [DataRow(30, "たった今")]
    [DataRow(60 * 59, "59 分前")]
    [DataRow(3600 * 23, "23 時間前")]
    [DataRow(86400 * 29, "29 日前")]
    [DataRow(86400 * 60, "2 か月前")]
    [DataRow(86400 * 364, "12 か月前")]
    [DataRow(86400 * 800, "2 年前")]
    public void Ages_read_naturally(int seconds, string expected)
        => Assert.AreEqual(expected, RelativeTime.Describe(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddSeconds(seconds)));

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public async Task Discarding_another_spelling_of_a_tracked_file_keeps_it()
    {
        const string tracked = "か\u3099.txt";
        Write("x", "committed\n");
        var id = TestGit.Run(_root, "hash-object", "-w", "x").Trim();
        TestGit.Run(_root, "-c", "core.precomposeunicode=false", "update-index", "--add", "--cacheinfo", $"100644,{id},{tracked}");
        TestGit.Run(_root, "commit", "--message=x");
        File.Delete(Path.Combine(_root, "x"));
        Write(tracked, "my work\n");
        var repository = new GitRepository(_root);
        var unstaged = (await repository.StatusAsync()).Unstaged;
        Assert.HasCount(2, unstaged);

        var refused = await Assert.ThrowsExactlyAsync<IOException>(() => repository.DiscardAsync([.. unstaged.Where(c => c.Kind == ChangeKind.Untracked)]));
        Assert.Contains("同じファイル", refused.Message);
        Assert.AreEqual("my work\n", File.ReadAllText(Path.Combine(_root, tracked)));

        await repository.DiscardAsync(unstaged);
        Assert.AreEqual("committed\n", File.ReadAllText(Path.Combine(_root, tracked)));
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public async Task Discarding_does_not_remove_a_link_in_place_of_a_folder()
    {
        Write("d/a.txt", "a");
        CommitAll();
        Directory.Move(Path.Combine(_root, "d"), Path.Combine(_root, "e"));
        Directory.CreateSymbolicLink(Path.Combine(_root, "d"), "e");
        var repository = new GitRepository(_root);
        var deleted = (await repository.StatusAsync()).Unstaged.Where(c => c.Kind == ChangeKind.Deleted).ToArray();
        Assert.HasCount(1, deleted);
        await Assert.ThrowsExactlyAsync<IOException>(() => repository.DiscardAsync(deleted));
        Assert.AreEqual("e", new DirectoryInfo(Path.Combine(_root, "d")).LinkTarget);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(65_535)]
    [DataRow(65_536)]
    [DataRow(65_537)]
    [DataRow(1_000_000)]
    public async Task Output_of_any_length_arrives_whole(int length)
    {
        var content = new byte[length];
        new Random(1).NextBytes(content);
        File.WriteAllBytes(Path.Combine(_root, "x"), content);
        var id = TestGit.Run(_root, "hash-object", "-w", "x").Trim();
        CollectionAssert.AreEqual(content, (await Cli.RunAsync("git", _root, ["cat-file", "blob", id])).Output);
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public async Task The_end_of_a_program_counts_even_when_a_process_it_left_holds_the_input()
    {
        var run = Cli.RunAsync("/bin/sh", _root, ["-c", "sleep 15 <&0 >/dev/null 2>&1 & echo reason >&2; exit 3"], new byte[1_000_000]);
        var result = await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual((3, "reason"), (result.ExitCode, result.Message));
    }

    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows)]
    public async Task Discarding_removes_read_only_untracked_files()
    {
        Write("a.txt", "a\n");
        CommitAll();
        Write("ro.txt", "locked\n");
        var path = Path.Combine(_root, "ro.txt");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        var repository = await Find();
        var unstaged = (await repository.StatusAsync()).Unstaged;
        Assert.AreEqual("Untracked ro.txt", Describe(unstaged));

        await repository.DiscardAsync(unstaged);

        Assert.IsFalse(File.Exists(path));
    }
}
