using System.Text;
using CsTtt.App;
using CsTtt.Text;
using static CsTtt.Tests.TestApp;

namespace CsTtt.Tests.SourceControl;

/// <summary>Files in other encodings than plain UTF-8, in diffs, conflicts and the index. The bytes are compared, because wrong text can look right.</summary>
[TestClass]
public class EncodingTests
{
    static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);
    static byte[] Bytes(TestApp app, string path = "a.txt") => File.ReadAllBytes(app.PathOf(path));
    static byte[] Staged(TestApp app, string path = "a.txt") => app.TryGit("cat-file", "blob", $":{path}").Output;

    /// <summary>Changes the committed file, in bytes.</summary>
    static TestApp Changed(byte[] old, byte[] @new, string attributes = "")
    {
        var app = Repo.Create((".gitattributes", attributes));
        File.WriteAllBytes(app.PathOf("a.txt"), old);
        app.Git("add", "a.txt");
        app.Git("commit", "-qm", "変更");
        File.WriteAllBytes(app.PathOf("a.txt"), @new);
        return app;
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void A_diff_is_edited_and_saved_in_the_encoding_of_the_file(bool bom)
    {
        byte[] Encode(string text) => bom ? Utf8("\uFEFF" + text) : Sjis(text);
        using var app = Changed(Encode("表示\r\n機能\r\n"), Encode("表示\r\n機能の一覧\r\n"));
        app.Unstaged("a.txt");
        StringAssert.Contains(app.Row("機能の一覧"), "機能 ");
        Assert.IsFalse(app.Screen.Contains("文字コード"));
        app.Press("end");
        app.Type("能力ﾊﾞ");
        var (x, y) = app.Find("ﾊﾞ");
        Assert.AreEqual((x + 2, y), app.Cursor);
        app.Press("ctrl+s");
        CollectionAssert.AreEqual(Encode("表示\r\n機能の一覧能力ﾊﾞ\r\n"), Bytes(app));
    }

    [TestMethod]
    public void Staging_unstaging_and_discarding_keep_every_byte()
    {
        var (old, @new) = (Sjis("表示\r\n機能\r\n"), Sjis("表示\r\n構文 ソ\r\n"));
        using var app = Changed(old, @new);
        app.OpenChanges("M a.txt");
        app.Press("down", "space");
        app.WaitForStatus("M  a.txt");
        CollectionAssert.AreEqual(@new, Staged(app));

        app.Staged("a.txt");
        StringAssert.Contains(app.Row("構文 ソ"), "機能");
        app.Press("ctrl+k c", "u");
        app.WaitForStatus(" M a.txt");
        CollectionAssert.AreEqual(old, Staged(app));
        CollectionAssert.AreEqual(@new, Bytes(app));

        app.WaitForText("⌄ 変更 1");
        app.Press("d", "enter");
        app.WaitForStatus("");
        CollectionAssert.AreEqual(old, Bytes(app));
    }

    [TestMethod]
    public void A_changed_encoding_is_reported()
    {
        using var app = Changed(Sjis("表示\n"), Utf8("表示\n"));
        app.Unstaged("a.txt");
        StringAssert.Contains(app.Screen, "文字コード Shift_JIS → UTF-8");
        app.Write("a.txt", "\uFEFFabc\n");
        app.Workbench.NotifyFilesChanged();
        app.WaitForText("文字コード Shift_JIS → UTF-8 BOM");
        File.WriteAllBytes(app.PathOf("a.txt"), Utf8("abc\n"));
        app.Workbench.NotifyFilesChanged();
        app.WaitFor(() => !app.Screen.Contains("文字コード"), "plain ASCII, which has no encoding of its own");
    }

    /// <summary>With this attribute, git stores UTF-8 and writes Shift_JIS to the working tree.</summary>
    [TestMethod]
    public void Files_that_git_converts_are_compared_as_they_are_on_disk()
    {
        using var app = Changed(Sjis("表示\r\n"), Sjis("表示\r\n機能\r\n"), "*.txt text working-tree-encoding=SHIFT-JIS eol=crlf");
        CollectionAssert.AreEqual(Utf8("表示\n"), Staged(app));
        app.Unstaged("a.txt");
        StringAssert.Contains(app.Screen, "変更 1/1 · ステージ → 作業ツリー");
    }

    const string Base = "表示\r\n機能\r\n1\r\n2\r\n3\r\n4\r\n5\r\n構文\r\n";

    [TestMethod]
    [DataRow("merge")]
    [DataRow("rebase")]
    public void A_conflict_is_put_aside_and_resolved_in_Shift_JIS(string operation)
    {
        using var app = Repo.Conflict("a.txt", Sjis(Base), Sjis(Base.Replace("機能", "機能A").Replace("構文", "構文A")), Sjis(Base.Replace("機能", "能力").Replace("構文", "ソ")), operation, branch: "機能/表示👍");
        // Git names the branch in a merge and the commit in a rebase.
        var label = operation == "merge" ? "機能/表示👍" : $"{app.Git("rev-parse", "--short", "REBASE_HEAD").Trim()} (変更)";
        app.Press("ctrl+b");
        app.OpenConflict("a.txt");
        StringAssert.Contains(app.Screen, $"Incoming ({label})");
        app.Press("space", "ctrl+s");
        byte[] expected = [.. Sjis("表示\r\n能力\r\n1\r\n2\r\n3\r\n4\r\n5\r\n"), .. Utf8("<<<<<<< HEAD\r\n"), .. Sjis("構文A\r\n=======\r\nソ\r\n"), .. Utf8($">>>>>>> {label}\r\n")];
        CollectionAssert.AreEqual(expected, Bytes(app));

        app.Press("ctrl+w");
        app.OpenConflict("a.txt");
        app.Press("f7", "f6", "space", "f6", "end");
        app.Type("追記ﾊﾞ");
        app.ClickOn("完了");
        app.WaitFor(app.IsResolved, "the end of the merge");
        CollectionAssert.AreEqual(Sjis("表示\r\n能力\r\n1\r\n2\r\n3\r\n4\r\n5\r\n構文A追記ﾊﾞ\r\n"), Bytes(app));
        CollectionAssert.AreEqual(Bytes(app), Staged(app));
    }

    [TestMethod]
    public void A_side_that_converted_the_file_is_merged_by_its_text()
    {
        using var app = Repo.Conflict("a.txt", Sjis(Base), Sjis(Base.Replace("構文", "構文 ours")), Utf8(Base.Replace("機能", "能力")), branch: "機能/変換");
        app.OpenConflict("a.txt");
        // Git reports the last line, although the incoming side only stored it in another way.
        StringAssert.Contains(app.Screen, "結果 0/1");
        foreach (var text in new[] { "能力", "構文 ours" }) StringAssert.Contains(app.Screen, text);
        app.Press("f6", "space");
        app.ClickOn("完了");
        app.WaitFor(app.IsResolved, "the end of the merge");
        CollectionAssert.AreEqual(Utf8(Base.Replace("機能", "能力").Replace("構文", "構文 ours")), Bytes(app));
    }

    [TestMethod]
    public void A_character_that_Shift_JIS_lacks_stops_the_merge_until_the_user_decides()
    {
        using var app = Repo.Conflict("a.txt", Sjis("表\n"), Sjis("能\n"), Sjis("力\n"));
        app.OpenConflict("a.txt");
        app.Press("space", "f6", "f6", "end");
        app.Type("👍");
        app.ClickOn("完了");
        app.WaitForText("1 行目の「👍」は Shift_JIS にない文字です");
        app.Press("escape");
        Assert.IsFalse(app.IsResolved());
        app.ClickOn("完了");
        app.WaitForText("Shift_JIS にない文字です");
        app.ClickOn("UTF-8 で保存");
        app.WaitFor(app.IsResolved, "the end of the merge");
        CollectionAssert.AreEqual(Utf8("力👍\n"), Bytes(app));
    }

    [TestMethod]
    public void A_file_written_by_git_during_the_merge_is_read_like_the_first_one()
    {
        using var app = Repo.Conflict("a.txt", Sjis(Base), Sjis(Base.Replace("構文", "構文 ours")), Utf8(Base.Replace("構文", "ソ theirs")));
        app.OpenConflict("a.txt");
        app.Press("space", "ctrl+s");
        app.Git("checkout", "--merge", "--", "a.txt");
        File.SetLastWriteTimeUtc(app.PathOf("a.txt"), DateTime.UtcNow.AddSeconds(5));
        app.Workbench.NotifyFilesChanged();
        app.WaitForText("結果 0/1");
        StringAssert.Contains(app.Row("構文 ours"), "ソ theirs");
        Assert.AreEqual(TextEncoding.Utf8, app.Workbench.ActiveTab!.Document!.Format.Encoding);
    }

    [TestMethod]
    public void A_deleted_file_is_shown_and_kept_in_Shift_JIS()
    {
        using var app = Repo.Conflict("a.txt", Sjis("表示\n"), null, Sjis("表示\n能力\n"));
        app.OpenConflict("a.txt");
        StringAssert.Contains(app.Screen, "能力");
        app.ClickOn("Incoming を使う");
        app.WaitFor(app.IsResolved, "the choice");
        CollectionAssert.AreEqual(Sjis("表示\n能力\n"), Bytes(app));
    }
}
