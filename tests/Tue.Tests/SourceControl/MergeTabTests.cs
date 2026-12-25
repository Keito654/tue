using Tue.Editing;

namespace Tue.Tests.SourceControl;

[TestClass]
public class MergeTabTests
{
    const string Base = "1\n二\n3\n4\n5\n6\n7\n八\n9\n";
    const string Current = "1\n二 ours\n3\n4\n5\n6\n7\n八 ours\n9\n";
    const string Incoming = "zero\n1\n二 theirs\n3\n4\n5\n6\n7\n八 theirs\n9\n";

    static void Finish(TestApp app)
    {
        app.ClickOn("完了");
        app.WaitFor(() => app.IsResolved() && app.Workbench.ActiveTab is null, "the end of the merge");
    }

    [TestMethod]
    [DataRow("merge")]
    [DataRow("rebase")]
    [DataRow("cherry-pick")]
    public void Choices_and_typed_text_are_saved_and_staged(string operation)
    {
        using var app = Repo.Conflict("メモ.txt", Base, Current, Incoming, operation);
        app.OpenConflict("メモ.txt");
        StringAssert.Contains(app.Screen, "結果 0/2 確認済み");
        StringAssert.Contains(app.Screen, "zero", "Changes without a conflict are merged.");
        app.Press("space", "f7", "f6");
        app.Type(" ");
        StringAssert.Contains(app.Screen, "結果 2/2 確認済み");
        app.Press("f6", "end");
        app.Type("日本ﾊﾞ");
        var (x, y) = app.Find("ﾊﾞ");
        Assert.AreEqual((x + 2, y), app.Cursor);
        Finish(app);
        Assert.AreEqual("zero\n1\n二 theirs\n3\n4\n5\n6\n7\n八 ours日本ﾊﾞ\n9\n", app.Read("メモ.txt"));
        Assert.AreEqual(app.Read("メモ.txt"), app.Git("show", ":メモ.txt"));
        StringAssert.Contains(app.Screen, "ステージしました");
    }

    [TestMethod]
    public void Clicking_a_heading_takes_that_side_and_both_are_put_in_order()
    {
        using var app = Repo.Conflict("a.txt", Base, Current, Incoming);
        app.OpenConflict("a.txt");
        var (x, y) = app.Find("☐ 競合 1/2");
        app.Driver.Click(x, y);
        app.Driver.Click(x + 50, y);
        app.Tick();
        StringAssert.Contains(app.Row("(先)"), "(後)");
        StringAssert.Contains(string.Join('\n', app.Workbench.ActiveTab!.Document!.Buffer.Lines), "\n二 theirs\n二 ours\n3");
        app.Workbench.Commands["merge.swap"].Run();
        StringAssert.Contains(string.Join('\n', app.Workbench.ActiveTab!.Document!.Buffer.Lines), "\n二 ours\n二 theirs\n3");
        app.Press("ctrl+z", "ctrl+z", "ctrl+z");
        StringAssert.Contains(app.Screen, "結果 0/2 確認済み", "Undo works from the read-only panes too.");
        Assert.IsFalse(app.Workbench.ActiveTab!.IsDirty);
    }

    [TestMethod]
    public void A_block_selection_goes_on_after_undo_takes_a_conflict_away()
    {
        const string path = "a.txt";
        using var app = Repo.Conflict(path, Base, Current, Incoming);
        // One of the two conflicts is resolved already, so there is a row less until the merge starts again.
        app.Write(path, app.Read(path).Replace("<<<<<<< HEAD\n二 ours\n=======\n二 theirs\n>>>>>>> topic\n", "二\n"));
        app.OpenConflict(path);
        StringAssert.Contains(app.Screen, "0/1 確認済み");
        app.Workbench.Commands["merge.reset"].Run();
        app.Tick();
        StringAssert.Contains(app.Screen, "0/2 確認済み");
        foreach (var side in app.Workbench.ActiveTab!.Panes.OfType<EditorView>())
        {
            app.Workbench.Focus(side);
            app.Press("ctrl+end", "ctrl+shift+alt+up", "ctrl+z", "ctrl+shift+alt+right");
            StringAssert.Contains(app.Screen, "0/1 確認済み");
            app.Press("ctrl+y");
        }
    }

    [TestMethod]
    public void Finishing_asks_about_conflicts_nobody_looked_at()
    {
        using var app = Repo.Conflict("a.txt", Base, Current, Incoming);
        app.OpenConflict("a.txt");
        app.Press("space");
        app.ClickOn("完了");
        StringAssert.Contains(app.Screen, "確認していない競合が 1 件");
        app.Press("escape");
        Assert.IsFalse(app.IsResolved());
        app.ClickOn("完了");
        app.ClickOn("今の内容で確定して完了");
        app.WaitFor(app.IsResolved, "the end of the merge");
        StringAssert.Contains(app.Read("a.txt"), "八 ours");
    }

    [TestMethod]
    public void Saving_halfway_keeps_the_open_conflicts_for_later()
    {
        using var app = Repo.Conflict("a.txt", Base, Current, Incoming);
        app.OpenConflict("a.txt");
        app.Press("space", "f6", "f6");
        app.Press("up");
        app.Type("メモ");
        app.Press("ctrl+s");
        var saved = app.Read("a.txt");
        StringAssert.Contains(saved, "二 theirs\n3");
        StringAssert.Contains(saved, "<<<<<<< HEAD\n八 ours\n=======\n八 theirs\n>>>>>>> topic\n9\n");
        Assert.IsFalse(app.IsResolved());
        app.Press("ctrl+w");
        app.OpenConflict("a.txt");
        StringAssert.Contains(app.Screen, "結果 0/1 確認済み", "Only the open conflict is left.");
        StringAssert.Contains(app.Screen, "メモ");
        app.Press("space");
        Finish(app);
        Assert.AreEqual("zero\nメモ1\n二 theirs\n3\n4\n5\n6\n7\n八 theirs\n9\n", app.Read("a.txt"));
    }

    [TestMethod]
    public void Hand_written_text_is_only_replaced_after_a_question()
    {
        using var app = Repo.Conflict("a.txt", Base, Current, Incoming);
        app.OpenConflict("a.txt");
        app.Press("f6", "f6", "end");
        app.Type(" と手直し");
        app.Press("shift+f6", "shift+f6", "space");
        StringAssert.Contains(app.Screen, "手で直した内容を置き換えますか");
        app.Press("escape");
        StringAssert.Contains(app.Screen, "二 ours と手直し");
    }

    [TestMethod]
    [DataRow("\r\n", "")]
    [DataRow("\n", "\uFEFF")]
    [DataRow("\r\n", "\uFEFF")]
    public void Line_breaks_and_byte_order_mark_stay(string newLine, string mark)
    {
        string As(string text) => mark + text.Replace("\n", newLine);
        using var app = Repo.Conflict("a.txt", As(Base), As(Current), As(Incoming));
        app.OpenConflict("a.txt");
        app.ClickOn("すべて採用");
        Finish(app);
        CollectionAssert.AreEqual(System.Text.Encoding.UTF8.GetBytes(As(Incoming)), File.ReadAllBytes(app.PathOf("a.txt")));
    }

    [TestMethod]
    public void Both_adding_a_file_is_merged_line_by_line()
    {
        using var app = Repo.Conflict("a.txt", null, "同じ\nours\n", "同じ\ntheirs\n");
        app.OpenConflict("a.txt");
        StringAssert.Contains(app.Screen, "結果 0/1 確認済み");
        app.Press("space");
        Finish(app);
        Assert.AreEqual("同じ\ntheirs\n", app.Read("a.txt"));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void A_file_that_one_side_deleted_is_kept_or_deleted(bool keep)
    {
        using var app = Repo.Conflict("メモ.txt", "a\nb\n", null, "a\nchanged\n");
        app.OpenConflict("メモ.txt");
        StringAssert.Contains(app.Screen, "Current で削除、Incoming で変更");
        StringAssert.Contains(app.Screen, "changed");
        app.ClickOn(keep ? "Incoming を使う" : "削除する");
        app.WaitFor(app.IsResolved, "the choice");
        Assert.AreEqual(keep, File.Exists(app.PathOf("メモ.txt")));
        app.WaitFor(() => app.Workbench.ActiveTab is null, "the tab to close");
    }

    [TestMethod]
    public void Binary_files_are_taken_from_one_side_but_never_over_other_work()
    {
        using var app = Repo.Conflict("a.dat", "\0base", "\0ours", "\0theirs");
        app.Write("a.dat", "\0my own");
        app.OpenConflict("a.dat");
        app.ClickOn("Incoming を使う");
        StringAssert.Contains(app.Screen, "どちらの版とも違う内容");
        app.Press("escape");
        Assert.AreEqual("\0my own", app.Read("a.dat"));
        app.ClickOn("Incoming を使う");
        app.ClickOn("捨てて続ける");
        app.WaitFor(app.IsResolved, "the choice");
        Assert.AreEqual("\0theirs", app.Read("a.dat"));
    }

    [TestMethod]
    public void A_conflict_resolved_elsewhere_closes_unless_there_is_unsaved_work()
    {
        using var app = Repo.Conflict("a.txt", Base, Current, Incoming);
        app.OpenConflict("a.txt");
        app.Press("space");
        app.Git("checkout", "--ours", "--", "a.txt");
        app.Git("add", "a.txt");
        app.Workbench.NotifyFilesChanged();
        Thread.Sleep(200);
        app.Tick();
        Assert.IsNotNull(app.Workbench.ActiveTab);
        app.ClickOn("すべて採用");
        app.ClickOn("完了");
        app.WaitFor(() => app.Screen.Contains("ほかで変わりました"), "the warning");
        Assert.AreEqual(Current, app.Read("a.txt"));
        while (app.Workbench.ActiveTab!.IsDirty) app.Press("ctrl+z");
        app.Workbench.NotifyFilesChanged();
        app.WaitFor(() => app.Workbench.ActiveTab is null, "the tab to close");
    }

    [TestMethod]
    public void Unsaved_text_of_the_file_is_not_passed_over()
    {
        using var app = Repo.Conflict("a.txt", Base, Current, Incoming);
        app.Open("a.txt");
        app.Type("私の行\r");
        Tue.SourceControl.Comparisons.OpenConflict(app.Workbench, new(app.Root), "a.txt");
        app.Tick();
        app.ClickOn("保存して開く");
        app.WaitFor(() => app.Screen.Contains("結果 0/2"), "the conflict");
        StringAssert.Contains(string.Join('\n', app.Workbench.ActiveTab!.Document!.Buffer.Lines), "私の行\n");
    }

    [TestMethod]
    public void Random_work_ends_in_the_file_as_shown()
    {
        for (var seed = 0; seed < 4; seed++)
        {
            var random = new Random(seed);
            using var app = Repo.Conflict("a.txt", Base + Base, Current + Current, Incoming + Current.Replace("ours", "その他"));
            var tab = app.OpenConflict("a.txt");
            app.Press("ctrl+b");
            string[] keys = ["space", "f6", "f7", "shift+f7", "up", "down", "left", "right", "home", "end", "enter", "backspace", "delete", "ctrl+z", "ctrl+y", "pagedown", "pageup", "escape"];
            for (var step = 0; step < 150; step++)
            {
                if (random.Next(4) == 0) app.Type(((string[])["a", "日本", "ﾊﾞ"])[random.Next(3)]);
                else app.Press(keys[random.Next(keys.Length)]);
                if (app.Workbench.Focused is not EditorView) app.Press("escape");
                var (editor, line) = (app.Editor, app.Editor.Document.Buffer[app.Editor.Caret.Line]);
                if (app.Cursor is not var (x, y)) { Assert.Fail($"seed {seed} step {step}: no cursor\n{app.Screen}"); return; }
                if (editor.Caret.Column < line.Length) Assert.AreEqual(line[editor.Caret.Column..][..1], app.Driver.Screen[x, y].Text[..1], $"seed {seed} step {step}\n{app.Screen}");
            }
            var shown = string.Join('\n', tab.Document!.Buffer.Lines);
            app.ClickOn("完了");
            if (app.Screen.Contains("確認していない競合")) app.ClickOn("今の内容で確定して完了");
            app.WaitFor(app.IsResolved, "the end of the merge");
            Assert.AreEqual(shown, app.Read("a.txt"));
        }
    }
}
