using Tue.Editing;
using Tue.Files;

namespace Tue.Tests.SourceControl;

[TestClass]
public class ChangeMarksTests
{
    static string Marks(TestApp app) => string.Concat(app.Editor.Document.Marks.Select(m => m switch { LineMark.Added => '+', LineMark.Modified => '~', LineMark.RemovedAbove => '^', _ => '.' }));
    static void WaitForMarks(TestApp app, string marks) => app.WaitFor(() => Marks(app) == marks, $"marks {marks}, not {Marks(app)}");

    [TestMethod]
    public void Unstaged_lines_are_marked_while_typing_and_cleared_by_staging()
    {
        using var app = TestGit.AppWithCommit(("日本語.txt", "1\n2\n3\n4\n5\n"));
        app.Open("日本語.txt");
        app.Press("ctrl+k k", "down", "end");
        app.Type("変更");
        app.Press("ctrl+end");
        app.Type("追加");
        app.Press("enter");
        WaitForMarks(app, "^~..+.");
        app.Press("ctrl+s");
        app.Git("add", "--all");
        app.Workbench.NotifyFilesChanged();
        WaitForMarks(app, "......");
    }

    [TestMethod]
    public void Untracked_files_have_no_marks_until_they_are_staged()
    {
        using var app = TestGit.AppWithCommit(("other.txt", "1\n"));
        app.Write("new.txt", "1\n");
        app.Open("new.txt");
        app.Type("x");
        app.Press("ctrl+s");
        app.OpenChanges("変更 (1)");
        Assert.AreEqual("", Marks(app));
        app.Press("a");
        app.WaitForText("ステージ済み (1)");
        app.Press("f6");
        app.Type("y");
        WaitForMarks(app, "~.");
    }

    [TestMethod]
    public void Keys_jump_between_changes()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n2\n3\n4\n5\n6\n"));
        app.Write("a.txt", "1\nx\ny\n3\n4\n6\n");
        app.Open("a.txt");
        WaitForMarks(app, ".~~..^.");
        int Next() { app.Workbench.Commands["changes.nextHunk"].Run(); return app.Editor.Caret.Line; }
        int Previous() { app.Workbench.Commands["changes.prevHunk"].Run(); return app.Editor.Caret.Line; }
        CollectionAssert.AreEqual(new[] { 1, 5, 5 }, new[] { Next(), Next(), Next() });
        app.Tick();
        StringAssert.Contains(app.Screen, "これより下に変更はありません");
        Assert.AreEqual(1, Previous());
    }

    [TestMethod]
    public void The_status_bar_names_the_author_of_the_line()
    {
        using var app = TestGit.AppWithCommit(("a.txt", "1\n2\n"));
        app.Open("a.txt");
        app.WaitForText("山田 太郎, たった今, 最初");
        app.Press("down");
        app.Type("x");
        app.WaitForText("未コミット");
        app.Press("up");
        app.WaitForText("山田 太郎, たった今, 最初");
        app.Press("down", "ctrl+s");
        app.Workbench.Info("");
        app.Git("commit", "--all", "--message=二つ目");
        app.Workbench.NotifyFilesChanged();
        app.WaitForText("山田 太郎, たった今, 二つ目");
    }

    [TestMethod]
    public void A_file_that_git_stores_in_another_form_has_no_marks_until_it_changes()
    {
        if (OperatingSystem.IsWindows()) return;
        using var app = new TestApp(100, 30, root =>
        {
            File.CreateSymbolicLink(Path.Combine(root, "link.txt"), "real.txt");
            TestGit.Run(root, "init", "-q", "-b", "main");
            TestGit.Run(root, "config", "filter.case.clean", "tr A-Z a-z");
            TestGit.Run(root, "config", "filter.case.smudge", "tr a-z A-Z");
            TestGit.Run(root, "add", ".");
            TestGit.Run(root, "commit", "-qm", "x");
        }, ("real.txt", "a\nb\n"), ("upper.txt", "A\nB\n"), (".gitattributes", "upper.txt filter=case\n"));
        foreach (var file in (string[])["link.txt", "upper.txt"])
        {
            app.Open(file);
            app.Press("down");
            app.Type("x");
            WaitForMarks(app, ".~.");
        }
    }

    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows)]
    public void Marks_and_blame_resolve_when_disk_casing_differs_from_the_index()
    {
        using var app = new TestApp(100, 30, root =>
        {
            TestGit.Run(root, "init", "--initial-branch=main");
            TestGit.Run(root, "add", "--all");
            TestGit.Run(root, "commit", "--message=最初");
            var temp = Path.Combine(root, "readme.tmp");
            File.Move(Path.Combine(root, "ReadMe.md"), temp);
            File.Move(temp, Path.Combine(root, "readme.md"));
        }, ("ReadMe.md", "1\n2\n3\n"));

        Assert.AreEqual("ReadMe.md", app.Git("ls-files").Trim());
        Assert.AreEqual("readme.md", new DirectoryInfo(app.Root).GetFiles("*.md").Single().Name);

        app.Open("readme.md");
        app.WaitForText("山田 太郎, たった今, 最初");
        app.Press("down");
        app.Type("x");
        WaitForMarks(app, ".~..");
    }

    [TestMethod]
    public void Linked_worktree_tracks_edits_restores_author_on_undo_and_clears_marks_on_stage()
    {
        var mainRepo = FileNames.Real((OperatingSystem.IsWindows()
            ? Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"tue-{Path.GetRandomFileName()[..6]}"))
            : Directory.CreateTempSubdirectory("tue-")).FullName);
        try
        {
            File.WriteAllText(Path.Combine(mainRepo, "a.txt"), "1\n2\n3\n4\n5\n");
            TestGit.Run(mainRepo, "init", "--initial-branch=main");
            TestGit.Run(mainRepo, "add", "--all");
            TestGit.Run(mainRepo, "commit", "--message=最初");
            File.WriteAllText(Path.Combine(mainRepo, "a.txt"), "1\n二\n3\n4\n5\n");
            TestGit.Run(mainRepo, "commit", "--all", "--message=二つ目");

            using var app = new TestApp(100, 30, root =>
            {
                Directory.Delete(root);
                TestGit.Run(mainRepo, "worktree", "add", root, "-b", "other");
            });
            Assert.IsTrue(File.Exists(app.PathOf(".git")));

            app.Open("a.txt");
            app.WaitForText("山田 太郎, たった今, 最初");
            WaitForMarks(app, "......");

            app.Press("down");
            app.WaitForText("山田 太郎, たった今, 二つ目");

            app.Press("end");
            app.Type("甲");
            app.WaitForText("未コミット");
            WaitForMarks(app, ".~....");

            app.Press("delete");
            WaitForMarks(app, ".~...");
            StringAssert.Contains(app.Screen, "未コミット");

            app.Press("ctrl+z");
            WaitForMarks(app, ".~....");
            app.Press("ctrl+z");
            WaitForMarks(app, "......");
            app.WaitForText("山田 太郎, たった今, 二つ目");

            app.Type("改");
            app.WaitForText("未コミット");
            WaitForMarks(app, ".~....");

            app.Press("ctrl+s");
            app.Write("b.txt", "1\n");
            app.Git("add", "--all");
            app.Press("down", "end");
            app.Type("追");
            WaitForMarks(app, "..~...");

            app.Press("ctrl+s");
            app.Git("add", "--all");
            app.Workbench.NotifyFilesChanged();
            WaitForMarks(app, "......");
        }
        finally
        {
            try { if (Directory.Exists(mainRepo)) FileOperations.Delete(mainRepo); }
            catch (IOException) { }
        }
    }
}
