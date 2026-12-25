using Tue.App;
using Tue.Editing;
using Tue.Text;
using XenoAtom.Terminal.UI;

namespace Tue.Tests.SourceControl;

[TestClass]
public class DiffTabTests
{
    static string Numbers(int from, int to, params (int Line, string Text)[] changed)
        => string.Concat(Enumerable.Range(from, to - from + 1).Select(i => changed.FirstOrDefault(c => c.Line == i).Text is { } text ? text : $"line {i}\n"));

    static TestApp Changed(params (int Line, string Text)[] changed)
    {
        var app = Repo.Create(("a.txt", Numbers(1, 60)));
        app.Write("a.txt", Numbers(1, 60, changed));
        return app;
    }

    static Color? Background(TestApp app, string text)
    {
        var (x, y) = app.Find(text);
        return app.Driver.Screen[x, y].Style.TryGetBackground(out var color) ? color : null;
    }

    [TestMethod]
    public void Shows_both_versions_level_and_hides_what_is_equal()
    {
        using var app = Changed((20, "line 20 new\n"), (30, ""), (40, "line 40\nadded A\nadded B\n"));
        app.Unstaged("a.txt");
        StringAssert.Contains(app.Screen, "a.txt (差分)");
        StringAssert.Contains(app.Screen, "変更 1/3");
        StringAssert.Contains(app.Row("line 20 new"), "line 20 ");
        Assert.HasCount(2, app.Row("line 23").Split("line 23")[1..], "Lines below a change are level again.");
        Assert.HasCount(2, app.Row("line 31").Split("line 31")[1..]);
        Assert.HasCount(2, app.Row("line 41").Split("line 41")[1..]);
        Assert.HasCount(2, app.Row("⋯ 16 行 ⋯").Split("⋯ 16 行 ⋯")[1..]);
        Assert.IsFalse(app.Screen.Contains("line 10"));
        var gap = app.Find("› ⋯ 16 行 ⋯");
        app.ClickOn("⋯ 16 行 ⋯");
        Assert.AreEqual((gap.X + 1, gap.Y), app.Find("line 1"), "Opened lines start where the gap was.");
        Assert.HasCount(2, app.Row("line 10").Split("line 10")[1..]);
    }

    [TestMethod]
    public void Changed_words_stand_out_from_the_changed_line()
    {
        using var app = Repo.Create(("メモ.txt", "これは一行目の文章です。\n"));
        app.Write("メモ.txt", "これは最初の文章です。\n");
        app.Unstaged("メモ.txt");
        Assert.AreEqual((Color?)Palette.RemovedText, Background(app, "一行目"));
        Assert.AreEqual((Color?)Palette.AddedText, Background(app, "最初"));
        Assert.AreEqual((Color?)Palette.RemovedLine, Background(app, "これは一行目"));
        Assert.AreEqual((Color?)Palette.AddedLine, Background(app, "これは最初"));
    }

    [TestMethod]
    public void Typing_updates_the_diff_and_every_view_of_the_file()
    {
        using var app = Changed((20, "line 20 new\n"));
        var file = app.Open("a.txt");
        app.Unstaged("a.txt");
        app.Press("end");
        app.Type("日本語ﾊﾞ");
        var (x, y) = app.Find("ﾊﾞ");
        Assert.AreEqual((x + 2, y), app.Cursor);
        Assert.AreEqual("line 20 new日本語ﾊﾞ", file.Document.Buffer[19]);
        StringAssert.Contains(app.Screen, "● a.txt (差分)");
        app.Press("enter");
        app.Type("次");
        Assert.HasCount(2, app.Row("line 22").Split("line 22")[1..]);
        app.Press("ctrl+s");
        StringAssert.Contains(app.Read("a.txt"), "line 20 new日本語ﾊﾞ\n次\nline 21");
        app.Press("ctrl+z", "ctrl+z", "ctrl+z");
        Assert.AreEqual("line 20 new", app.Text.Split('\n')[19]);
    }

    [TestMethod]
    public void Text_stays_in_place_while_its_only_change_is_undone()
    {
        using var app = Changed((20, "line 20 new\n"));
        app.Unstaged("a.txt");
        app.Press("end", "backspace", "backspace", "backspace");
        var before = app.Cursor;
        app.Press("backspace");
        Assert.AreEqual((before!.Value.X - 1, before.Value.Y), app.Cursor);
        StringAssert.Contains(app.Screen, "違いはありません");
        app.Type("!");
        Assert.AreEqual(before, app.Cursor);
        Assert.AreEqual("line 20!", app.Text.Split('\n')[19]);
    }

    [TestMethod]
    public void Typing_on_a_hidden_part_opens_it_first()
    {
        using var app = Changed((20, "line 20 new\n"));
        app.Unstaged("a.txt");
        app.Press("up", "up", "up", "up");
        Assert.AreEqual(app.Find("⋯ 16 行 ⋯").Y, app.Find("line 17").Y - 1);
        app.Type("あ");
        Assert.AreEqual(app.Find("あline 1").Y, app.Cursor!.Value.Y);
        Assert.AreEqual("あline 1", app.Text.Split('\n')[0]);
        app.Press("ctrl+z");
        Assert.AreEqual("line 1", app.Text.Split('\n')[0]);
    }

    [TestMethod]
    public void Going_through_the_panes_opens_nothing()
    {
        using var app = Changed((20, "line 20 new\n"));
        app.Unstaged("a.txt");
        app.Press("pageup");
        var hidden = app.Rows().Count(row => row.Contains('⋯'));
        app.Press("shift+f6", "f6", "f6", "f6");
        Assert.AreEqual(hidden, app.Rows().Count(row => row.Contains('⋯')), app.Screen);
    }

    [TestMethod]
    public void The_end_of_the_file_is_reached_even_when_it_is_hidden()
    {
        using var app = Changed((20, "line 20 new\n"));
        app.Unstaged("a.txt");
        app.Press("ctrl+shift+end");
        Assert.AreEqual(app.Editor.Document.Buffer.End, app.Editor.Selection.Span.End);
        app.Press("ctrl+end");
        app.Type("終");
        StringAssert.EndsWith(app.Text, "line 60\n終");
        Assert.AreEqual(app.Find("終").Y, app.Cursor!.Value.Y);
    }

    [TestMethod]
    public void Search_finds_hidden_text_and_shows_it()
    {
        using var app = Changed((20, "line 20 new\n"));
        app.Unstaged("a.txt");
        app.Press("ctrl+f");
        app.Type("line 47");
        app.Press("enter", "escape");
        Assert.AreEqual(46, app.Editor.Caret.Line);
        Assert.HasCount(2, app.Row("line 47").Split("line 47")[1..]);
    }

    [TestMethod]
    public void Keys_walk_through_the_changes()
    {
        using var app = Changed((20, "line 20 new\n"), (30, ""), (40, "line 40 new\n"));
        app.Unstaged("a.txt");
        int Line() => app.Editor.Caret.Line + 1;
        Assert.AreEqual(20, Line());
        app.Press("f7");
        Assert.AreEqual("line 31", app.Text.Split('\n')[Line() - 1]);
        StringAssert.Contains(app.Screen, "変更 2/3");
        app.Press("alt+f5");
        Assert.AreEqual(39, Line());
        app.Press("f7");
        StringAssert.Contains(app.Screen, "これより下に変更はありません");
        app.Press("shift+f7", "shift+alt+f5");
        Assert.AreEqual(20, Line());
    }

    [TestMethod]
    public void Both_sides_scroll_together()
    {
        using var app = Changed((5, "line 5 new\n"));
        app.Unstaged("a.txt");
        app.ClickOn("全体");
        app.Press("pagedown");
        foreach (var line in new[] { "line 28", "line 36" }) Assert.HasCount(2, app.Row(line).Split(line)[1..]);
        app.Press("shift+f6", "pagedown");
        Assert.IsTrue(app.Editor.Document.IsReadOnly);
        Assert.HasCount(2, app.Row("line 55").Split("line 55")[1..]);
        app.Type("x");
        app.Press("backspace", "enter", "f6");
        Assert.IsFalse(app.Editor.Document.IsReadOnly || app.Editor.Document.IsDirty);
    }

    [TestMethod]
    public void One_column_shows_removed_lines_above_and_stays_editable()
    {
        using var app = Changed((20, "line 20 new\n"), (30, ""));
        app.Unstaged("a.txt");
        app.ClickOn("上下");
        Assert.AreEqual(app.Find("line 20 new").Y - 1, app.Find("line 20").Y);
        StringAssert.Contains(app.Screen, "line 30");
        app.Press("end");
        app.Type("日本");
        var (x, y) = app.Find("本");
        Assert.AreEqual((x + 2, y), app.Cursor);
        app.Press("down", "up", "up");
        Assert.AreEqual(18, app.Editor.Caret.Line, "The caret skips removed lines.");
        app.ClickOn("上下");
        StringAssert.Contains(app.Row("line 20 new日本"), "line 20 ");
    }

    [TestMethod]
    public void Settings_choose_the_first_look()
    {
        using var app = Changed((20, "line 20 new\n"));
        app.Write(".settings/settings.json", """{ "editor": { "diffMode": "unified", "diffContext": "full" } }""");
        app.Workbench.OpenSettings();
        app.Tick();
        app.Press("ctrl+s");
        app.Unstaged("a.txt");
        Assert.AreEqual(app.Find("line 20 new").Y - 1, app.Find("line 20").Y);
        Assert.IsFalse(app.Screen.Contains('⋯'));
    }

    [TestMethod]
    public void Git_operations_update_open_diffs_and_keep_the_caret()
    {
        using var app = Changed((20, "line 20 new\n"), (50, "line 50 new\n"));
        app.Unstaged("a.txt");
        app.Press("f7", "end", "left");
        var caret = app.Editor.Caret;
        app.Git("add", "a.txt");
        app.Workbench.NotifyFilesChanged();
        app.WaitFor(() => app.Screen.Contains("違いはありません"), "the staged text");
        Assert.AreEqual(caret, app.Editor.Caret);
        app.Git("reset", "-q");
        app.Workbench.NotifyFilesChanged();
        app.WaitFor(() => app.Screen.Contains("変更 2/2"), "the changes again");
        Assert.AreEqual(caret, app.Editor.Caret);
    }

    [TestMethod]
    public void Staged_text_is_compared_with_the_last_commit_and_cannot_be_edited()
    {
        using var app = Changed((20, "line 20 staged\n"));
        app.Git("add", "a.txt");
        app.Write("a.txt", Numbers(1, 60, (20, "line 20 later\n")));
        app.Staged("a.txt");
        StringAssert.Contains(app.Row("line 20 staged"), "line 20 ");
        Assert.IsFalse(app.Screen.Contains("later"));
        app.Type("x");
        Assert.IsFalse(app.Workbench.ActiveTab!.IsDirty);
        app.Git("commit", "-qm", "second");
        app.Workbench.NotifyFilesChanged();
        app.WaitFor(() => app.Screen.Contains("違いはありません"), "the new commit");
    }

    [TestMethod]
    public void Files_without_a_counterpart_are_shown()
    {
        using var app = Repo.Create(("old.txt", "gone\n"), ("moved.txt", Numbers(1, 9)), ("empty.txt", ""), ("crlf.txt", "a\nb\n"), ("binary.dat", "a\0b"));
        File.Delete(app.PathOf("old.txt"));
        app.Write("new.txt", "fresh\n");
        app.Write("empty.txt", "text\n");
        app.Write("crlf.txt", "a\r\nb\r\n");
        app.Write("binary.dat", "a\0bc");
        foreach (var (path, texts) in new[]
        {
            ("old.txt", new[] { "削除されたファイル", "gone" }), ("new.txt", ["新しいファイル", "fresh"]), ("empty.txt", ["変更 1/1", "text"]),
            ("crlf.txt", ["改行コード LF → CRLF"]), ("binary.dat", ["中身を表示できません", "3 バイト → 4 バイト"]),
        })
        {
            app.Unstaged(path);
            foreach (var text in texts) StringAssert.Contains(app.Screen, text, path);
        }
        app.Git("mv", "moved.txt", "日本.txt");
        app.Git("add", "old.txt", "new.txt", "crlf.txt", "binary.dat");
        app.Staged("日本.txt");
        StringAssert.Contains(app.Screen, "moved.txt から名前を変更");
        app.Staged("old.txt");
        StringAssert.Contains(app.Screen, "削除されたファイル");
        app.Staged("binary.dat");
        StringAssert.Contains(app.Screen, "中身を表示できません");
    }

    [TestMethod]
    public void Works_before_the_first_commit()
    {
        using var app = Repo.Create();
        app.Write("a.txt", "日本\n");
        app.Unstaged("a.txt");
        StringAssert.Contains(app.Screen, "新しいファイル");
        app.Git("add", "a.txt");
        app.Staged("a.txt");
        StringAssert.Contains(app.Screen, "新しいファイル");
        app.Write("a.txt", "日本語\n");
        app.Workbench.NotifyFilesChanged();
        app.Unstaged("a.txt");
        StringAssert.Contains(app.Screen, "変更 1/1");
    }

    [TestMethod]
    public void Unsaved_text_survives_when_the_file_disappears()
    {
        using var app = Changed((20, "line 20 new\n"));
        app.Unstaged("a.txt");
        app.Type("mine ");
        File.Delete(app.PathOf("a.txt"));
        app.Workbench.NotifyFilesChanged();
        Thread.Sleep(300);
        app.Tick();
        StringAssert.Contains(app.Screen, "mine line 20 new");
        app.Press("ctrl+w");
        StringAssert.Contains(app.Screen, "保存しますか");
    }

    [TestMethod]
    [DataRow("diff.toggleContext")]
    [DataRow("diff.toggleUnified")]
    public void A_block_selection_goes_on_after_the_rows_change(string command)
    {
        using var app = Changed((20, "new\n"), (50, "x\ny\nz\n"));
        var tab = app.Unstaged("a.txt");
        void Toggle() { app.Workbench.Commands[command].Run(); app.Workbench.Focus(tab.Editor!); app.Tick(); }
        string Selected() => string.Join(' ', app.Editor.Selections.Select(s => $"{s.Caret.Line}:{s.Anchor.Column}-{s.Caret.Column}"));

        app.Editor.GoTo(new(21, 2));
        app.Press("ctrl+shift+alt+up");
        Toggle();
        app.Press("ctrl+shift+alt+right");
        Assert.AreEqual("20:2-3 21:2-3", Selected());
        Toggle();
        app.Press("ctrl+shift+alt+down", "ctrl+shift+alt+down");
        Assert.AreEqual("21:2-3 22:2-3", Selected());

        if (command == "diff.toggleContext") Toggle();
        app.Press("ctrl+end", "ctrl+shift+alt+up");
        Toggle();
        app.Press("ctrl+shift+alt+right", "ctrl+shift+alt+left", "ctrl+shift+alt+up");
        Assert.IsTrue(app.Editor.Selections.All(s => s.Caret == app.Editor.Document.Buffer.Clamp(s.Caret)));
    }

    [TestMethod]
    public void Random_edits_keep_rows_and_cursor_right()
    {
        var random = new Random(7);
        using var app = Changed((3, "日本語の行\n"), (20, "line 20 new\n"), (33, ""), (47, "line 47\nx\n"));
        var tab = app.Unstaged("a.txt");
        string[] keys = ["up", "down", "left", "right", "home", "end", "enter", "backspace", "delete", "f7", "shift+f7", "pagedown", "pageup", "shift+down", "ctrl+z", "ctrl+y", "alt+up", "alt+down"];
        for (var step = 0; step < 400; step++)
        {
            if (random.Next(40) == 0) tab.ToggleUnified();
            else if (random.Next(40) == 0) tab.ToggleContext();
            else if (random.Next(4) == 0) app.Type(((string[])["a", "日本", "ﾊﾞ", "👍", " "])[random.Next(5)]);
            else app.Press(keys[random.Next(keys.Length)]);
            app.Tick();

            var (editor, buffer) = (app.Editor, app.Editor.Document.Buffer);
            Assert.IsFalse(editor.Document.IsReadOnly);
            if (app.Cursor is not var (x, y)) { Assert.Fail($"step {step}: no cursor\n{app.Screen}"); return; }
            var line = buffer[editor.Caret.Line];
            if (editor.Caret.Column < line.Length && !app.Screen.Split('\n')[y].Contains('⋯'))
            {
                var expected = CellText.Visible(line.AsSpan(editor.Caret.Column..CellText.Next(line, editor.Caret.Column))).ToString();
                Assert.AreEqual(expected[..1], app.Driver.Screen[x, y].Text[..1], $"step {step}\n{app.Screen}");
            }
        }
        while (app.Editor.Document.Buffer.CanUndo) app.Editor.Undo();
        Assert.AreEqual(app.Read("a.txt"), app.Text);
    }

    [TestMethod]
    public void The_text_is_compared_with_what_was_saved()
    {
        using var app = new TestApp(100, 30, ("メモ.txt", "一\n二\n三\n"));
        app.Workbench.ShowSidebar(false);
        app.Open("メモ.txt");
        app.Press("down");
        app.Type("新しい");
        app.Press("ctrl+k d");
        app.WaitForText("変更 1/1");
        Assert.Contains("メモ.txt (保存した内容と比較)", app.Screen);
        Assert.Contains("保存した内容 → 編集中の内容", app.Screen);
        StringAssert.Matches(app.Screen, new("二 .*新しい二"));
        Assert.AreEqual("一\n二\n三\n", app.Read("メモ.txt"));

        app.Type("もっと");
        app.WaitForText("もっと新しい二");
        app.Press("ctrl+s");
        app.WaitForText("違いはありません");
        Assert.AreEqual("一\nもっと新しい二\n三\n", app.Read("メモ.txt"));
    }

    [TestMethod]
    public void A_file_that_was_never_saved_has_nothing_to_be_compared_with()
    {
        using var app = new TestApp();
        app.Press("ctrl+n", "ctrl+k d");
        Assert.Contains("まだ保存していないファイル", app.Screen);
    }

    [TestMethod]
    [DataRow("0:x.txt", "x.txt")]
    [DataRow(@"a\x.txt", "a/x.txt")]
    public void A_name_that_looks_like_another_file_is_compared_with_itself(string name, string other)
    {
        if (OperatingSystem.IsWindows()) return;
        using var app = Repo.Create((name, "日本\n"), (other, "different\n"));
        app.Write(name, "日本語\n");
        app.Open(name);
        app.Workbench.Commands["diff.open"].Run();
        app.WaitForText("変更 1/1");
        Assert.DoesNotContain("different", app.Screen);
        StringAssert.Matches(app.Screen, new("日本 .*日本語"));
    }
}
