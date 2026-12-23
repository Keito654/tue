using System.Text;
using CsTtt.Text;
using static CsTtt.Tests.TestApp;

namespace CsTtt.Tests.Text;

[TestClass]
public class TextFileTests
{
    string _folder = "";

    [TestInitialize] public void Create() => _folder = Directory.CreateTempSubdirectory("cs-ttt-").FullName;
    [TestCleanup] public void Delete() => Directory.Delete(_folder, true);

    [TestMethod]
    [DataRow("a\r\nb\r\n", false)]
    [DataRow("日本語\nが\n", true)]
    [DataRow("", false)]
    [DataRow("no newline at the end", false)]
    public void Saving_an_unchanged_file_keeps_every_byte(string text, bool bom)
    {
        var path = Path.Combine(_folder, "a.txt");
        byte[] bytes = [.. bom ? Encoding.UTF8.GetPreamble() : [], .. Encoding.UTF8.GetBytes(text)];
        File.WriteAllBytes(path, bytes);
        Assert.AreEqual(bom ? "UTF-8 BOM" : "UTF-8", Resave(path));
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(path));
    }

    static string Resave(string path)
    {
        var (lines, format, _) = TextFile.Load(path, TextEncoding.Utf8);
        TextFile.Save(path, lines, format);
        return format.EncodingName;
    }

    [TestMethod]
    [DataRow("日本語\r\nソース表示能力\r\n", DisplayName = "second bytes that look like a backslash")]
    [DataRow("ﾊﾝｶｸ ｶﾅ\n①②髙﨑㈱\n", DisplayName = "half width and Windows characters")]
    [DataRow("名前 = \"ﾀﾛｳ\"; // 〜 ではなく ～")]
    public void Shift_JIS_is_detected_and_every_byte_is_kept(string text)
    {
        var path = Path.Combine(_folder, "a.txt");
        var bytes = Sjis(text.Replace('〜', '～'));
        File.WriteAllBytes(path, bytes);
        CollectionAssert.AreEqual(text.Replace('〜', '～').ReplaceLineEndings("\n").Split('\n'), TextFile.Load(path, TextEncoding.Utf8).Lines);
        Assert.AreEqual("Shift_JIS", Resave(path));
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(path));
    }

    [TestMethod]
    public void Every_Shift_JIS_character_is_kept()
    {
        var windows = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
        var (kept, moved) = (0, 0);
        foreach (var lead in Enumerable.Range(0x81, 0x1F).Concat(Enumerable.Range(0xE0, 0x1D)))
        {
            foreach (var trail in Enumerable.Range(0x40, 0xBD))
            {
                byte[] bytes = [(byte)lead, (byte)trail];
                var text = windows.GetString(bytes);
                if (trail == 0x7F || text.Length != 1 || text == "・" && lead != 0x81) continue;
                if (TextFile.Decode([.. Sjis("漢字"), .. bytes]) is not { } decoded) { Assert.AreEqual("・", text, $"{lead:X2}{trail:X2} is refused"); continue; }
                Assert.AreEqual("漢字" + text, decoded.Lines[0]);
                using var written = new MemoryStream();
                TextFile.Write(written, decoded.Lines, decoded.Format);
                Assert.AreEqual("漢字" + text, TextFile.Decode(written.ToArray())!.Value.Lines[0]);
                if (written.ToArray().AsSpan(4).SequenceEqual(bytes)) kept++; else moved++;
            }
        }
        // The others are second codes of the same characters, which Windows does not write either.
        Assert.IsTrue(kept > 9000 && moved is > 0 and < 400, $"{kept} kept, {moved} moved");
    }

    [TestMethod]
    public void Characters_that_macOS_types_differently_are_stored_in_Shift_JIS()
    {
        var path = Path.Combine(_folder, "a.txt");
        TextFile.Save(path, ["〜−‖—¢£¬"], TextFormat.Default with { Encoding = TextEncoding.ShiftJis });
        CollectionAssert.AreEqual(Sjis("～－∥―￠￡￢"), File.ReadAllBytes(path));
    }

    [TestMethod]
    [DataRow("👍")]
    [DataRow("𠮟")]
    [DataRow("é")]
    public void Characters_missing_in_Shift_JIS_are_named_and_the_file_stays_as_it_was(string character)
    {
        var path = Path.Combine(_folder, "a.txt");
        File.WriteAllText(path, "old");
        var error = Assert.ThrowsExactly<NotEncodableException>(() => TextFile.Save(path, ["日本語", $"あ{character}い"], TextFormat.Default with { Encoding = TextEncoding.ShiftJis }));
        Assert.Contains($"2 行目の「{character}」", error.Message);
        Assert.AreEqual("old", File.ReadAllText(path));
        Assert.HasCount(1, Directory.GetFiles(_folder));
    }

    [TestMethod]
    public void Conflict_labels_in_UTF_8_do_not_make_a_Shift_JIS_file_unreadable()
    {
        byte[] bytes = [.. "<<<<<<< 機能/検索の追加\n"u8, .. Sjis("日本語\n"), .. "=======\n"u8, .. Sjis("別の行\n"), .. ">>>>>>> 1a2b3c4 (件名は日本語)\n"u8];
        var (lines, format) = TextFile.Decode(bytes)!.Value;
        Assert.AreEqual(TextEncoding.ShiftJis, format.Encoding);
        CollectionAssert.AreEqual(new[] { "<<<<<<< 機能/検索の追加", "日本語", "=======", "別の行", ">>>>>>> 1a2b3c4 (件名は日本語)", "" }, lines);
    }

    [TestMethod]
    public void Text_with_only_ASCII_takes_the_encoding_of_the_settings()
    {
        var path = Path.Combine(_folder, "a.txt");
        File.WriteAllText(path, "abc\n");
        Assert.AreEqual(TextEncoding.ShiftJis, TextFile.Load(path, TextEncoding.ShiftJis).Format.Encoding);
        Assert.AreEqual(TextEncoding.Utf8, TextFile.Load(path, TextEncoding.Utf8Bom).Format.Encoding);
        File.WriteAllText(path, "日本語\n");
        Assert.AreEqual(TextEncoding.Utf8, TextFile.Load(path, TextEncoding.ShiftJis).Format.Encoding);
    }

    [TestMethod]
    public void Binary_and_other_encodings_are_refused()
    {
        var path = Path.Combine(_folder, "a.bin");
        foreach (var bytes in (byte[][])[[1, 0, 2], [0x93], [0xFF, 0xFE, 0x42, 0x30], [0x80], [.. "caf"u8, 0xE9, .. "\n"u8]])
        {
            File.WriteAllBytes(path, bytes);
            Assert.ThrowsExactly<NotTextException>(() => TextFile.Load(path, TextEncoding.Utf8));
        }
    }

    [TestMethod]
    public void Saving_keeps_links_and_permissions()
    {
        if (OperatingSystem.IsWindows()) return;
        var (target, link) = (Path.Combine(_folder, "run.sh"), Path.Combine(_folder, "link"));
        File.WriteAllText(target, "old");
        File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.CreateSymbolicLink(link, target);
        TextFile.Save(link, ["new"], TextFormat.Default);
        Assert.AreEqual("new", File.ReadAllText(target));
        Assert.IsNotNull(new FileInfo(link).LinkTarget);
        Assert.IsTrue(File.GetUnixFileMode(target).HasFlag(UnixFileMode.UserExecute));
        Assert.HasCount(2, Directory.GetFileSystemEntries(_folder));
    }
}
