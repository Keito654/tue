using Tue.Git;
using Tue.SourceControl;

namespace Tue.Tests.SourceControl;

[TestClass]
public class ChangesPanelTests
{
    [TestMethod]
    public void Files_are_staged_and_committed_with_a_Japanese_message()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"), ("日本語 名.txt", "1\n"));
        app.Write("日本語 名.txt", "2\n");
        app.Write("a.txt", "2\n");
        app.OpenChanges("変更 (2)");
        app.ClickOn("日本語 名.txt");
        app.Type(" ");
        app.WaitForText("ステージ済み (1)");
        app.ClickOn("(main) に");
        app.Type("修正: 𠮟る「が」を直す #1");
        app.Press("enter");
        app.WaitForText("コミットしました");
        Assert.AreEqual("修正: 𠮟る「が」を直す #1\n", app.Git("log", "-1", "--format=%B").Replace("\n\n", "\n"));
        Assert.AreEqual("日本語 名.txt", app.Git("-c", "core.quotepath=false", "show", "--format=", "--name-only").Trim());
        app.WaitForText("(main) に");
        app.WaitForText("› ● 修正");
    }

    [TestMethod]
    public void Space_stages_one_file_after_the_other_and_takes_the_last_one_back()
    {
        using var app = TestGit.AppWithCommit();
        foreach (var name in (string[])["a.txt", "b.txt", "c.txt"]) app.Write(name, "1\n");
        app.OpenChanges("変更 (3)");
        app.Press("down");
        app.Type(" ");
        app.WaitForStatus("A  a.txt\n?? b.txt\n?? c.txt");
        app.WaitForText("変更 (2)");
        app.Type(" ");
        app.WaitForText("変更 (1)");
        app.Type(" ");
        app.WaitForText("ステージ済み (3)");
        app.Type(" ");
        app.WaitForStatus("A  a.txt\nA  b.txt\n?? c.txt");
    }

    [TestMethod]
    public void Everything_is_staged_and_unstaged_at_once()
    {
        using var app = TestGit.AppWithCommit(("gone.txt", "消える\n"));
        for (var i = 0; i < 300; i++) app.Write($"多い/ファイル {i}.txt", "1\n");
        File.Delete(app.PathOf("gone.txt"));
        app.OpenChanges("変更 (301)");
        app.Press("a");
        app.WaitForText("ステージ済み (301)");
        app.Press("u");
        app.WaitForText("変更 (301)");
    }

    [TestMethod]
    public void Committing_with_nothing_staged_offers_to_take_all_changes()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"));
        app.Write("a.txt", "2\n");
        app.Write("b.txt", "1\n");
        app.OpenChanges("変更 (2)");
        app.ClickOn("(main) に");
        app.Type("全部");
        app.Press("enter");
        app.WaitForText("すべてステージして");
        Assert.AreEqual("最初", app.Git("log", "-1", "--format=%s").Trim());
        app.Type("m");
        app.WaitForText("変更はありません");
        Assert.AreEqual("全部", app.Git("log", "-1", "--format=%s").Trim());
    }

    [TestMethod]
    public void A_failed_commit_keeps_the_message_and_shows_what_git_said()
    {
        using var app = TestGit.AppWithCommit();
        if (OperatingSystem.IsWindows()) return;
        app.Write(".git/hooks/pre-commit", "#!/bin/sh\necho 一行目\necho 検査に落ちました\nexit 1\n");
        File.SetUnixFileMode(app.PathOf(".git/hooks/pre-commit"), (UnixFileMode)0b111_101_101);
        app.Write("a.txt", "1\n");
        app.OpenChanges("変更 (1)");
        app.Press("a");
        app.WaitForText("ステージ済み (1)");
        app.ClickOn("(main) に");
        app.Type("だめ");
        app.Press("enter");
        app.WaitForText("検査に落ちました");
        app.Press("enter");
        Assert.IsFalse(app.Screen.Contains("検査に落ちました"));
        StringAssert.Contains(app.Screen, "だめ");
        Assert.AreEqual("A  a.txt\n", app.Git("status", "--porcelain"));
    }

    [TestMethod]
    public void A_slow_commit_shows_that_it_is_running_and_is_not_started_twice()
    {
        using var app = TestGit.AppWithCommit();
        if (OperatingSystem.IsWindows()) return;
        app.Write(".git/hooks/pre-commit", "#!/bin/sh\nsleep 1.5\n");
        File.SetUnixFileMode(app.PathOf(".git/hooks/pre-commit"), (UnixFileMode)0b111_101_101);
        app.Write("a.txt", "1\n");
        app.Git("add", "a.txt");
        app.OpenChanges("ステージ済み (1)");
        app.ClickOn("(main) に");
        app.Type("遅い");
        app.Press("enter");
        app.WaitForText("コミットを実行中…");
        app.Press("enter");
        app.WaitForText("コミットは実行中です");
        app.WaitForText("コミットしました: 遅い");
        Assert.IsFalse(app.Screen.Contains("実行中…"));
        Assert.AreEqual("遅い\n最初\n", app.Git("log", "--format=%s"));
    }

    [TestMethod]
    public void Nothing_is_deleted_when_the_file_was_committed_while_the_question_was_open()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"));
        app.Write("new.txt", "1\n");
        app.OpenChanges("U new.txt");
        app.Press("down", "d");
        app.WaitForText("元に戻せません");
        app.Git("add", "--all");
        app.Git("commit", "--message=外で");
        app.Type("d");
        app.WaitForText("破棄していません");
        Assert.AreEqual("1\n", app.Read("new.txt"));
    }

    [TestMethod]
    public void Discarding_asks_first()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"));
        app.Open("a.txt");
        app.Write("a.txt", "2\n");
        app.OpenChanges("M a.txt");
        app.Press("down", "d");
        app.WaitForText("元に戻せません");
        app.Press("escape");
        Assert.AreEqual("2\n", app.Read("a.txt"));
        app.Press("d", "enter");
        Assert.AreEqual("2\n", app.Read("a.txt"));
        app.Press("d", "right", "enter");
        app.WaitForText("変更はありません");
        Assert.AreEqual("1\n", app.Read("a.txt"));
        app.WaitFor(() => app.Text == "1\n", "the open file to follow");
    }

    [TestMethod]
    public void Discarding_all_says_that_untracked_files_are_deleted_and_keeps_staged_changes()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"), ("staged.txt", "1\n"));
        app.Write("a.txt", "2\n");
        app.Write("staged.txt", "2\n");
        app.Git("add", "staged.txt");
        app.Write("新規.txt", "x\n");
        app.Open("新規.txt");
        app.OpenChanges("U 新規.txt");
        app.WaitForText("ステージ済み (1)");
        app.Type("D");
        app.WaitForText("件はファイルが削除されます");
        app.Type("d");
        app.WaitForStatus("M  staged.txt");
        app.WaitFor(() => app.Workbench.ActiveTab is null, "the tab of the deleted file to close");
    }

    [TestMethod]
    public void Discarding_never_deletes_a_repository_inside_the_folder()
    {
        using var app = TestGit.AppWithCommit();
        app.Write("inner/x.txt", "x\n");
        TestGit.Run(app.PathOf("inner"), "init");
        app.OpenChanges("U inner/ ");
        app.Type("D");
        app.WaitForText("別のリポジトリ");
        Assert.AreEqual("x\n", app.Read("inner/x.txt"));
    }

    [TestMethod]
    public void A_conflict_is_listed_and_staged_only_after_a_warning()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"));
        app.Git("checkout", "-b", "other");
        app.Write("a.txt", "other\n");
        app.Git("commit", "--all", "--message=other");
        app.Git("checkout", "main");
        app.Write("a.txt", "main\n");
        app.Git("commit", "--all", "--message=main");
        try { app.Git("merge", "other"); } catch (AssertFailedException) { }
        app.OpenChanges("競合 (1)");
        app.Press("down");
        app.Type(" ");
        app.WaitForText("競合の印");
        app.Press("escape");
        Assert.AreEqual("UU a.txt\n", app.Git("status", "--porcelain"));
        app.Write("a.txt", "both\n");
        app.Type(" ");
        app.WaitForText("ステージ済み (1)");
    }

    [TestMethod]
    public void A_dot_in_the_header_tells_of_changes()
    {
        using var app = Repo.Create(("a.txt", "1\n"));
        app.Open("a.txt");
        app.WaitForText("init");
        Assert.DoesNotContain("● 変更", app.Screen);
        app.Type("x");
        app.Press("ctrl+s");
        app.WaitForText("● 変更");
        app.Workbench.ChangeSettings(("sidebar.width", 14));
        app.WaitFor(() => !app.Screen.Contains("● 変更"), "the short header");
        app.ClickOn("»");
        Assert.Contains("● 変更", app.Screen);
    }

    [TestMethod]
    public void A_folder_outside_of_git_can_become_a_repository()
    {
        using var app = new TestApp(("a.txt", "1\n"));
        app.OpenChanges("git init");
        app.Press("enter");
        app.WaitForText("まだコミットがありません");
        app.WaitForText("変更 (1)");
        Assert.IsTrue(Directory.Exists(app.PathOf(".git")));
    }

    [TestMethod]
    public void The_history_opens_to_files_and_patches()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"));
        app.Write("a.txt", "二\n");
        app.Write("b.txt", "1\n2\n");
        app.Git("add", "--all");
        app.Git("commit", "--message=二つ目\n\n- 本文\ndiff --git a/偽 b/偽\n");
        app.OpenChanges("二つ目");
        app.ClickOn("二つ目");
        app.WaitForText("コミット ");
        // The heading of ttt. The message may look like a patch.
        Assert.StartsWith("コミットメッセージ\n山田 太郎 が ", app.Text);
        Assert.Contains(" に作成\n\n2 個のファイル · +3 −1\n\n二つ目\n\n- 本文\ndiff --git a/偽 b/偽\n\ndiff --git a/a.txt b/a.txt\n", app.Text);
        app.ClickOn("› ● 二つ目");
        app.WaitForText("M a.txt");
        app.ClickOn("M a.txt");
        app.WaitForText("a.txt @");
        app.WaitForText("+二");
        Assert.IsTrue(app.Editor.Document.IsReadOnly);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void A_click_moves_to_the_editor_only_when_the_setting_says_so(bool focusOnOpen)
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"), ("b.txt", "1\n"), (".settings/settings.json", $$"""{ "editor": { "focusOnOpen": {{(focusOnOpen ? "true" : "false")}} } }"""));
        app.Write("a.txt", "2\n");
        app.Write("b.txt", "2\n");
        app.Write("c.txt", "2\n");
        app.OpenChanges("変更 (3)");
        foreach (var (row, shown) in (ReadOnlySpan<(string, string)>)[("M a.txt", "変更 1/1"), ("U c.txt", " c.txt ✕"), ("● 最初", "山田 太郎 が ")])
        {
            app.ClickOn(row);
            app.WaitForText(shown);
            Assert.AreEqual(focusOnOpen, app.Workbench.Editors.Active.HasFocusWithin, row);
        }
    }

    [TestMethod]
    public void Enter_and_a_double_click_move_to_the_editor()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"));
        app.Write("a.txt", "2\n");
        app.OpenChanges("M a.txt");
        var (x, y) = app.Find("M a.txt");
        app.ClickLikeATerminal(x, y);
        app.ClickLikeATerminal(x, y);
        app.WaitFor(() => app.Workbench.Editors.Active.HasFocusWithin, "the diff to have the focus");
        app.OpenChanges("● 最初");
        app.Press("end", "down", "down", "enter");
        app.WaitFor(() => app.Workbench.ActiveTab is PatchTab && app.Workbench.Editors.Active.HasFocusWithin, "the commit to have the focus");
    }

    [TestMethod]
    public void Keys_walk_from_the_files_over_the_message_to_the_commits_and_back()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"));
        app.Write("b.txt", "1\n");
        app.OpenChanges("U b.txt");
        app.WaitForText("› ● 最初");
        app.Press("down", "down");
        app.Type("伝言");
        app.WaitForText("❯ 伝言");
        app.Press("down", "right");
        app.WaitForText("A a.txt");
        app.Press("down", "left", "left");
        Assert.DoesNotContain("A a.txt", app.Screen);
        app.Press("up");
        app.Type("!");
        Assert.Contains("❯ 伝言!", app.Screen);
        app.Press("up");
        app.Type(" ");
        app.WaitForText("ステージ済み (1)");
    }

    [TestMethod]
    public void The_tree_joins_folders_and_a_whole_folder_can_be_staged()
    {
        using var app = TestGit.AppWithCommit((".settings/settings.json", """{ "git": { "fileView": "tree" } }"""));
        foreach (var path in (string[])["src/app/a.txt", "src/app/b.txt", "src/app/sub/deep/c.txt", "top.txt"]) app.Write(path, "1\n");
        app.OpenChanges("変更 (4)");
        string[] rows = [.. app.RowsOf(app.Workbench.Sidebar.Current!.View).SkipWhile(row => !row.Contains("変更 (4)")).Skip(1).Take(6).Select(row => row[..20].TrimEnd())];
        CollectionAssert.AreEqual((string[])[" ⌄ src/app", "  ⌄ sub/deep", "   U c.txt", "  U a.txt", "  U b.txt", " U top.txt"], rows);
        app.ClickOn("src/app");
        Assert.DoesNotContain("a.txt", app.Screen);
        app.Type(" ");
        app.WaitForText("ステージ済み (3)");
        app.WaitForStatus("A  src/app/a.txt\nA  src/app/b.txt\nA  src/app/sub/deep/c.txt\n?? top.txt");
        app.WaitForText("変更 (1)");
    }

    [TestMethod]
    public void A_sidebar_that_was_hidden_comes_back_up_to_date()
    {
        using var app = TestGit.AppWithCommit();
        app.OpenChanges("変更はありません");
        app.Press("ctrl+b");
        app.Write("a.txt", "1\n");
        app.Git("add", "a.txt");
        app.Git("checkout", "-b", "seen-while-hidden");
        app.WaitForText("seen-while-hidden");
        app.Press("ctrl+b");
        app.WaitForText("ステージ済み (1)");
    }

    [TestMethod]
    public void Sections_fold()
    {
        using var app = TestGit.AppWithCommit();
        app.Write("a.txt", "1\n");
        app.OpenChanges("U a.txt");
        app.Press("home", "enter");
        Assert.IsFalse(app.Screen.Contains("U a.txt"));
        StringAssert.Contains(app.Screen, "変更 (1)");
        app.Press("enter");
        StringAssert.Contains(app.Screen, "U a.txt");
    }

    [TestMethod]
    public void Push_publishes_the_branch_and_pull_brings_back_what_others_pushed()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"));
        var (remote, other) = (app.PathOf(".git/遠い.git"), app.PathOf(".git/other"));
        app.Git("init", "--bare", "--initial-branch=main", remote);
        app.Git("remote", "add", "origin", remote);
        app.WaitForText("main");
        void Run(string id, string done)
        {
            app.Workbench.Commands[id].Run();
            app.WaitForText(done);
        }
        app.Write("a.txt", "2\n");
        app.Git("commit", "--all", "--message=2");
        Run("git.push", "push しました");
        Assert.AreEqual("2", TestGit.Run(remote, "log", "-1", "--format=%s", "main").Trim());

        app.Git("clone", remote, other);
        File.WriteAllText(Path.Combine(other, "a.txt"), "3\n");
        TestGit.Run(other, "commit", "--all", "--message=3");
        TestGit.Run(other, "push");
        app.Open("a.txt");
        Run("git.fetch", "main ↓1");
        Run("git.sync", "pull と push をしました");
        Assert.AreEqual("3\n", app.Read("a.txt"));
        app.WaitFor(() => app.Text == "3\n", "the open file to follow");
        app.Write("a.txt", "4\n");
        app.Git("commit", "--all", "--message=4");
        app.Workbench.NotifyFilesChanged();
        app.WaitForText("main ↑1");
    }

    [TestMethod]
    public void A_rejected_push_tells_why()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"));
        app.Git("remote", "add", "origin", app.PathOf("無い場所"));
        app.WaitForText("main");
        app.Workbench.Commands["git.push"].Run();
        app.WaitForText("push");
        StringAssert.Contains(app.Screen, "無い場所");
    }

    [TestMethod]
    public void A_new_branch_is_checked_out()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"));
        app.WaitForText("main");
        app.Workbench.Commands["git.newBranch"].Run();
        app.Tick();
        app.Type("機能/日本語");
        app.Press("enter");
        app.WaitForText("に切り替えました");
        Assert.AreEqual("機能/日本語", app.Git("branch", "--show-current").Trim());
    }

    [TestMethod]
    public void Work_done_in_a_terminal_shows_up_by_itself()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"));
        app.WaitForText("main");
        app.Git("checkout", "-b", "from-terminal");
        app.WaitForText("from-terminal");
    }

    [TestMethod]
    public void Another_folder_shows_its_own_repository()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n"), ("sub/b.txt", "1\n"));
        app.OpenChanges("最初");
        app.Write("sub/b.txt", "2\n");
        app.Workbench.OpenFolder("sub");
        app.WaitForText("M sub/b.txt");
        var other = Directory.CreateDirectory(app.PathOf(".git/other")).FullName;
        TestGit.Run(other, "init", "--initial-branch=別");
        app.Workbench.OpenFolder(other);
        app.WaitForText("まだコミットがありません");
        app.WaitForText("変更はありません");
    }

    [TestMethod]
    [DataRow("a", "a/notes.txt", DisplayName = "a file became a folder")]
    [DataRow("a/x.txt", "a", DisplayName = "a folder became a file")]
    public void Discarding_a_deletion_never_removes_what_took_its_place(string tracked, string untracked)
    {
        using var app = TestGit.AppWithCommit((tracked, "tracked\n"));
        if (tracked == "a") File.Delete(app.PathOf("a")); else Directory.Delete(app.PathOf("a"), true);
        app.Write(untracked, "日本語のメモ\n");
        app.OpenChanges("変更 (2)");
        app.Press("down", "d");
        app.WaitForText("元に戻せません");
        app.Type("d");
        app.WaitForText("破棄に失敗しました");
        Assert.AreEqual("日本語のメモ\n", app.Read(untracked));
    }

    [TestMethod]
    public void A_merge_that_changed_nothing_is_committed_without_other_files()
    {
        using var app = Repo.Conflict("a.txt", "base\n", "ours\n", "theirs\n");
        app.Write("a.txt", "ours\n");
        app.Git("add", "a.txt");
        app.Write("メモ.txt", "private\n");
        app.OpenChanges("メモ.txt");
        app.ClickOn("(main) に");
        app.Type("取り込み");
        app.Press("enter");
        app.WaitForText("コミットしました");
        Assert.AreEqual("取り込み", app.Git("log", "-1", "--format=%s").Trim());
        app.WaitForStatus("?? " + "\"\\343\\203\\241\\343\\203\\242.txt\"");
    }

    [TestMethod]
    public void A_hook_that_leaves_a_program_running_does_not_hold_the_commit()
    {
        if (OperatingSystem.IsWindows()) return;
        using var app = TestGit.AppWithCommit();
        app.Write(".git/hooks/post-commit", "#!/bin/sh\nsleep 25 &\n");
        File.SetUnixFileMode(app.PathOf(".git/hooks/post-commit"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        app.Write("a.txt", "1\n");
        app.Git("add", "a.txt");
        app.OpenChanges("ステージ済み (1)");
        app.ClickOn("(main) に");
        app.Type("終わる");
        app.Press("enter");
        app.WaitForText("コミットしました");
    }
}
