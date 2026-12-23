using CsTtt.Tests.SourceControl;
using static CsTtt.Tests.TestApp;

namespace CsTtt.Tests.App;

[TestClass]
public class EncodingTests
{
    static TestApp Start(string path, string text)
    {
        var app = new TestApp();
        app.WriteSjis(path, text);
        app.Open(path);
        return app;
    }

    static byte[] Bytes(TestApp app, string path) => File.ReadAllBytes(app.PathOf(path));

    [TestMethod]
    public void Japanese_typed_into_a_Shift_JIS_file_is_saved_in_Shift_JIS()
    {
        using var app = Start("a.txt", "表示\r\n");
        Assert.Contains("Shift_JIS  CRLF", app.Screen);
        app.Press("end");
        app.Type("能力ﾊﾞ〜");
        app.Press("ctrl+s");
        CollectionAssert.AreEqual(Sjis("表示能力ﾊﾞ～\r\n"), Bytes(app, "a.txt"));
    }

    [TestMethod]
    public void A_character_that_Shift_JIS_lacks_is_never_lost()
    {
        using var app = Start("a.txt", "表示\n");
        app.Type("👍");
        app.Press("ctrl+s");
        app.WaitForText("1 行目の「👍」は Shift_JIS にない文字です");
        app.Press("escape");
        CollectionAssert.AreEqual(Sjis("表示\n"), Bytes(app, "a.txt"));
        Assert.IsTrue(app.Editor.Document.IsDirty);
        app.Press("ctrl+s", "enter");
        Assert.AreEqual("👍表示\n", app.Read("a.txt"));
        Assert.Contains(" UTF-8 ", app.Screen);
    }

    [TestMethod]
    public void The_encoding_is_changed_from_the_status_bar()
    {
        using var app = new TestApp(("a.txt", "日本語\n"));
        app.Open("a.txt");
        app.ClickOn("UTF-8");
        app.Press("enter");
        app.ClickOn("Shift_JIS");
        app.WaitForText("保存しました");
        CollectionAssert.AreEqual(Sjis("日本語\n"), Bytes(app, "a.txt"));
        app.ClickOn("Shift_JIS");
        app.Press("enter");
        app.ClickOn("UTF-8 BOM");
        app.WaitForText("保存しました");
        CollectionAssert.AreEqual((byte[])[0xEF, 0xBB, 0xBF, .. "日本語\n"u8], Bytes(app, "a.txt"));
    }

    [TestMethod]
    public void A_file_that_was_taken_for_UTF_8_is_read_again_as_Shift_JIS()
    {
        // These two half width characters are also a valid character of UTF-8.
        using var app = Start("a.txt", "ﾂｩ");
        Assert.AreEqual("©", app.Text);
        app.ClickOn("UTF-8");
        app.Press("right", "enter");
        app.ClickOn("Shift_JIS");
        Assert.AreEqual("ﾂｩ", app.Text);
    }

    [TestMethod]
    public void New_files_and_files_with_only_ASCII_take_the_encoding_of_the_settings()
    {
        using var app = new TestApp((".settings/settings.json", """{ "editor": { "encoding": "shift_jis" } }"""), ("a.txt", "abc\n"));
        app.Open("a.txt");
        app.Type("日");
        app.Press("ctrl+s", "ctrl+n");
        app.Type("新規");
        app.Press("ctrl+s");
        app.Type("new.txt");
        app.Press("enter");
        CollectionAssert.AreEqual(Sjis("日abc\n"), Bytes(app, "a.txt"));
        CollectionAssert.AreEqual(Sjis("新規\n"), Bytes(app, "new.txt"));
    }

    [TestMethod]
    public void Search_and_replace_cover_every_encoding_and_keep_it()
    {
        using var app = new TestApp(("utf8.txt", "あ 日本語 abc\n"));
        app.WriteSjis("sjis.txt", "表 日本語 abc\r\nabc\r\n");
        File.WriteAllBytes(app.PathOf("bom.txt"), [0xEF, 0xBB, 0xBF, .. "日本語\n"u8]);
        app.Press("ctrl+k f");
        app.Type("abc");
        app.WaitForText("2 個のファイルに 3 件");
        app.Press("shift+home");
        app.Type("日本語");
        app.WaitForText("3 個のファイルに 3 件");
        app.Press("ctrl+k r", "tab");
        app.Type("表示");
        app.ClickOn("すべて置換");
        app.Press("enter");
        app.WaitForText("3 個のファイルで 3 件を置換しました");
        Assert.AreEqual("あ 表示 abc\n", app.Read("utf8.txt"));
        CollectionAssert.AreEqual(Sjis("表 表示 abc\r\nabc\r\n"), Bytes(app, "sjis.txt"));
        CollectionAssert.AreEqual((byte[])[0xEF, 0xBB, 0xBF, .. "表示\n"u8], Bytes(app, "bom.txt"));
    }

    [TestMethod]
    public void Git_marks_blame_and_commits_read_Shift_JIS()
    {
        using var app = TestGit.AppWithCommit();
        app.WriteSjis("a.txt", "一行目\n表示\n");
        app.Git("add", "--all");
        app.Git("commit", "--message=二つ目");
        app.Open("a.txt");
        app.WaitForText("山田 太郎, たった今, 二つ目");
        app.Type("新");
        app.WaitFor(() => app.Editor.Document.Marks.Count > 0 && app.Editor.Document.Marks[0] == CsTtt.Editing.LineMark.Modified && app.Editor.Document.Marks[1] == CsTtt.Editing.LineMark.None, "the mark");
        app.WaitForText("未コミット");
        app.Press("down");
        app.WaitForText("山田 太郎, たった今, 二つ目");
        app.OpenChanges("› 二つ目");
        app.ClickOn("› 二つ目");
        app.WaitForText("A a.txt");
        app.ClickOn("A a.txt");
        app.WaitForText("+表示");
    }

    [TestMethod]
    public void Text_typed_on_macOS_is_found_in_a_Shift_JIS_file()
    {
        using var app = new TestApp(("other.txt", "nothing"));
        app.WriteSjis("closed.txt", "10～20\n");
        app.WriteSjis("open.txt", "1～2\n3～4\n");
        app.Open("open.txt");
        app.Press("ctrl+f");
        app.Type("〜");
        StringAssert.Contains(app.Screen, "1/2");
        app.Press("escape", "ctrl+end");
        app.Type("5〜6");
        app.Press("ctrl+k f");
        app.Type("〜");
        app.WaitForText("2 個のファイルに 4 件");
        app.Press("ctrl+k r", "tab");
        app.Type("から");
        app.ClickOn("すべて置換");
        app.Press("enter");
        app.WaitForText("2 個のファイルで 4 件を置換しました");
        CollectionAssert.AreEqual(Sjis("10から20\n"), Bytes(app, "closed.txt"));
        Assert.AreEqual("1から2\n3から4\n5から6", app.Text);
    }

    [TestMethod]
    public void Replacing_in_a_closed_file_changes_only_the_matches()
    {
        using var app = new TestApp(("mixed.txt", "one\r\nfoo\nthree\r\nfour\r"));
        byte[] secondCodes = [0x87, 0x90, 0xED, 0x40];
        File.WriteAllBytes(app.PathOf("sjis.txt"), [.. secondCodes, .. "\n"u8, .. secondCodes, .. "foo"u8, .. secondCodes]);
        app.Press("ctrl+k f");
        app.Type("foo");
        app.WaitForText("2 個のファイルに 2 件");
        app.Press("ctrl+k r", "tab");
        app.Type("猫");
        app.ClickOn("すべて置換");
        app.Press("enter");
        app.WaitForText("2 個のファイルで 2 件を置換しました");
        Assert.AreEqual("one\r\n猫\nthree\r\nfour\r", app.Read("mixed.txt"));
        CollectionAssert.AreEqual((byte[])[.. secondCodes, .. "\n"u8, .. secondCodes, .. Sjis("猫"), .. secondCodes], Bytes(app, "sjis.txt"));
    }
}
