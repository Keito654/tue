using System.Text;
using CsTtt.Files;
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
        var kept = 0;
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
                CollectionAssert.AreEqual(bytes, written.ToArray()[4..], $"{lead:X2}{trail:X2}");
                kept++;
            }
        }
        Assert.IsGreaterThan(9000, kept);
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

    [TestMethod]
    [DataRow("one\r\ntwo\nthree\rfour\r\n", "one\r\nTWO\nthree\rfour\r\n", "改行混在")]
    [DataRow("one\rtwo\rthree\r", "one\rTWO\rthree\r", "CR")]
    public void An_edit_leaves_the_line_breaks_of_a_file_alone(string before, string after, string name)
    {
        var path = Path.Combine(_folder, "a.txt");
        File.WriteAllText(path, before);
        var (lines, format, _) = TextFile.Load(path, TextEncoding.Utf8);
        Assert.AreEqual(name, format.NewLineName);
        lines[1] = "TWO";
        TextFile.Save(path, lines, format);
        Assert.AreEqual(after, File.ReadAllText(path));
    }

    [TestMethod]
    public void Line_breaks_stay_with_their_lines_when_lines_come_and_go()
    {
        var path = Path.Combine(_folder, "a.txt");
        File.WriteAllText(path, "one\r\ntwo\r\nthree\r\nfour\nfive\r");
        var (lines, format, _) = TextFile.Load(path, TextEncoding.Utf8);
        lines.RemoveAt(0);
        lines.Insert(3, "new");
        TextFile.Save(path, lines, format);
        Assert.AreEqual("two\r\nthree\r\nfour\nnew\r\nfive\r", File.ReadAllText(path));
    }

    [TestMethod]
    [DataRow(0x8790, DisplayName = "≒ has a code of NEC and one of the standard")]
    [DataRow(0xED40, DisplayName = "纊 has a code of NEC and one of IBM")]
    [DataRow(0xFA54, DisplayName = "¬ has a code of IBM and one of the standard")]
    public void An_edit_leaves_the_second_codes_of_Shift_JIS_alone(int code)
    {
        byte[] twoCodes = [(byte)(code >> 8), (byte)code];
        var path = Path.Combine(_folder, "a.txt");
        File.WriteAllBytes(path, [.. Sjis("表示"), .. twoCodes, .. Sjis("\n前"), .. twoCodes, .. Sjis("foo"), .. twoCodes, .. Sjis("後\n")]);
        var (lines, format, _) = TextFile.Load(path, TextEncoding.Utf8);
        lines[1] = lines[1].Replace("foo", "日本");
        lines.Insert(0, "追加");
        TextFile.Save(path, lines, format);
        CollectionAssert.AreEqual((byte[])[.. Sjis("追加\n表示"), .. twoCodes, .. Sjis("\n前"), .. twoCodes, .. Sjis("日本"), .. twoCodes, .. Sjis("後\n")], File.ReadAllBytes(path));
    }

    [TestMethod]
    public void A_name_of_the_greatest_length_can_be_saved()
    {
        var path = Path.Combine(_folder, new string('n', 255));
        TextFile.Save(path, ["日本語"], TextFormat.Default);
        TextFile.Save(path, ["短い"], TextFormat.Default);
        Assert.AreEqual("短い", File.ReadAllText(path));
        Assert.HasCount(1, Directory.GetFiles(_folder));
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void Both_names_of_a_hard_link_see_what_was_saved()
    {
        var (a, b) = (Path.Combine(_folder, "a.txt"), Path.Combine(_folder, "b.txt"));
        File.WriteAllText(a, "before");
        File.CreateHardLink(b, a);
        TextFile.Save(a, ["after"], TextFormat.Default);
        Assert.AreEqual("after", File.ReadAllText(b));
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void Pipes_and_devices_are_refused_instead_of_waiting_for_them()
    {
        var pipe = Path.Combine(_folder, "pipe");
        System.Diagnostics.Process.Start("mkfifo", [pipe])!.WaitForExit();
        foreach (var path in (string[])[pipe, "/dev/zero"])
            StringAssert.Contains(Assert.ThrowsExactly<IOException>(() => TextFile.Load(path, TextEncoding.Utf8)).Message, "通常のファイルではない");
    }

    static byte[] Saved(IReadOnlyList<string> lines, TextFormat format)
    {
        using var saved = new MemoryStream();
        TextFile.Write(saved, lines, format);
        return saved.ToArray();
    }

    [TestMethod]
    [DataRow("10%\rdone\nnext\nlast\n", 0, 3, 0, 3, "\n")]
    [DataRow("10%\r20%\ndone\nnext\n", 1, 0, 1, 3, "")]
    public void A_blank_line_behind_a_lone_CR_is_still_there_after_saving(string before, int line, int start, int endLine, int end, string typed)
    {
        var (lines, format) = TextFile.Decode(Encoding.UTF8.GetBytes(before))!.Value;
        var buffer = new TextBuffer(lines);
        buffer.Replace(new(new(line, start), new(endLine, end)), typed);
        CollectionAssert.AreEqual(buffer.Lines.ToArray(), TextFile.Decode(Saved(buffer.Lines, format))!.Value.Lines);
    }

    [TestMethod]
    [DataRow("y≒y", "79 8790 79")]
    [DataRow("y≒", "79 8790")]
    [DataRow("≒yy", "8790 79 79")]
    [DataRow("y≒≒y", "79 81E0 81E0 79")]
    [DataRow("y", "79")]
    public void A_character_between_two_edits_keeps_its_Shift_JIS_code(string line, string expected)
    {
        var (_, format) = TextFile.Decode([(byte)'x', 0x87, 0x90, (byte)'x', (byte)'\n'])!.Value;
        Assert.AreEqual(expected.Replace(" ", "") + "0A", Convert.ToHexString(Saved([line, ""], format)));
    }

    [TestMethod]
    public void Conflict_labels_keep_the_encoding_that_they_had()
    {
        var text = Sjis("<<<<<<< 作業\n一\n=======\n二\n>>>>>>> 予定\n");
        var (lines, format) = TextFile.Decode(text)!.Value;
        CollectionAssert.AreEqual(text, Saved(lines, format));
        lines[1] = "三";
        CollectionAssert.AreEqual(Sjis("<<<<<<< 作業\n三\n=======\n二\n>>>>>>> 予定\n"), Saved(lines, format));
    }

    [TestMethod]
    [DataRow(TextEncoding.Utf8)]
    [DataRow(TextEncoding.Utf8Bom)]
    [DataRow(TextEncoding.ShiftJis)]
    public void Reading_a_second_version_gives_the_same_text_and_shares_unchanged_lines(TextEncoding encoding)
    {
        string[] pool = ["", "a", "ab", "日本", "日本語", "ﾊﾟ", "表≒", "\t// 行"];
        var random = new Random(1);
        for (var round = 0; round < 2000; round++)
        {
            var known = Enumerable.Range(0, random.Next(1, 12)).Select(_ => new string(pool[random.Next(pool.Length)])).ToList();
            var later = known.ToList();
            for (var edits = random.Next(4); edits > 0; edits--)
            {
                var (at, line) = (random.Next(later.Count), pool[random.Next(pool.Length)]);
                if (random.Next(2) == 0) later.Insert(at, line); else later[at] = line;
            }
            var bytes = Saved(later, new(random.Next(2) == 0 ? "\n" : "\r\n", encoding));
            var (lines, format) = TextFile.Decode(bytes, known)!.Value;
            var (expected, expectedFormat) = TextFile.Decode(bytes)!.Value;
            CollectionAssert.AreEqual(expected, lines);
            Assert.AreEqual((expectedFormat.NewLine, expectedFormat.Encoding), (format.NewLine, format.Encoding));
        }
        var first = TextFile.Decode(Saved(["日本", "a", "表"], new("\n", encoding)))!.Value.Lines;
        var second = TextFile.Decode(Saved(["日本", "new", "a", "表"], new("\n", encoding)), first)!.Value.Lines;
        Assert.AreSame(first[0], second[0]);
        Assert.AreSame(first[2], second[3]);
    }

    [TestMethod]
    public void An_empty_file_held_open_for_reading_can_still_be_loaded()
    {
        var path = Path.Combine(_folder, "empty.txt");
        File.WriteAllBytes(path, []);
        using var holder = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var (lines, _, _) = TextFile.Load(path, TextEncoding.Utf8);
        CollectionAssert.AreEqual(new[] { "" }, lines);
    }

    [TestMethod]
    public void Home_prefix_expands_to_the_user_profile_folder()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(home)) return;
        Assert.AreEqual(home, FileNames.ExpandHome("~"));
        Assert.AreEqual(Path.Combine(home, "sub", "file.txt"), Path.GetFullPath(FileNames.ExpandHome("~/sub/file.txt")));
        if (OperatingSystem.IsWindows())
            Assert.AreEqual(Path.Combine(home, "sub", "file.txt"), Path.GetFullPath(FileNames.ExpandHome(@"~\sub\file.txt")));
        Assert.AreEqual("~other/file.txt", FileNames.ExpandHome("~other/file.txt"));
    }
}
