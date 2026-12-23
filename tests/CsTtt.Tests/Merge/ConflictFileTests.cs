using System.Text;
using CsTtt.Merge;
using CsTtt.Text;
using static CsTtt.Tests.TestApp;

namespace CsTtt.Tests.Merge;

[TestClass]
public class ConflictFileTests
{
    static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    static (string? Text, TextFormat Format) Read(byte[]? @base, byte[] current, byte[] incoming, byte[]? file, TextEncoding whenAscii = TextEncoding.Utf8)
    {
        var (lines, format) = ConflictFile.From(@base, current, incoming)!.Read(file, whenAscii)!.Value;
        return (lines is null ? null : string.Join('\n', lines), format);
    }

    [TestMethod]
    [DataRow("base", "SJIS 表", "SJIS 能", TextEncoding.ShiftJis)]
    [DataRow("SJIS 表", "base", "SJIS 能", TextEncoding.ShiftJis, DisplayName = "One side removed all Japanese text")]
    [DataRow("SJIS 表", "SJIS 能", "UTF8 表", TextEncoding.Utf8, DisplayName = "The incoming side converted the file")]
    [DataRow("SJIS 表", "UTF8 表", "SJIS 能", TextEncoding.Utf8, DisplayName = "The current side converted the file")]
    [DataRow("SJIS 表", "BOM 表", "SJIS 能", TextEncoding.Utf8Bom)]
    [DataRow(null, "SJIS 表", "UTF8 能", TextEncoding.ShiftJis)]
    [DataRow("a", "b", "c", TextEncoding.Utf8)]
    public void The_result_is_stored_as_the_merge_of_the_encodings(string? @base, string current, string incoming, TextEncoding expected)
    {
        static byte[] Bytes(string text) => text.StartsWith("SJIS") ? Sjis(text) : text.StartsWith("BOM") ? Utf8("\uFEFF" + text) : Utf8(text);
        Assert.AreEqual(expected, Read(@base is null ? null : Bytes(@base), Bytes(current), Bytes(incoming), null).Format.Encoding);
    }

    [TestMethod]
    public void Lines_of_both_encodings_in_one_file_are_all_read()
    {
        // The bytes of "ﾂｩ" are "©" in UTF-8. Only the versions tell which one it is.
        var (@base, current, incoming) = (Sjis("表示\r\nﾂｩ\r\n能力\r\n"), Sjis("表示\r\nﾂｩ\r\n能力 ours\r\n"), Utf8("表示\r\nﾂｩ\r\nあいう 能力 theirs\r\n"));
        byte[] file = [.. Utf8("表示\r\n"), .. Sjis("ﾂｩ\r\n"), .. Utf8("<<<<<<< HEAD\r\n"), .. Sjis("能力 ours\r\n"), .. Utf8("=======\r\nあいう 能力 theirs\r\n>>>>>>> 機能/表示\r\n"), .. Sjis("私の行")];
        var (text, format) = Read(@base, current, incoming, file);
        Assert.AreEqual("表示\nﾂｩ\n<<<<<<< HEAD\n能力 ours\n=======\nあいう 能力 theirs\n>>>>>>> 機能/表示\n私の行", text);
        Assert.AreEqual(new TextFormat("\r\n", TextEncoding.Utf8), format);
    }

    [TestMethod]
    public void The_file_knows_best_when_the_versions_agree()
    {
        // The user has already stored the file as UTF-8.
        Assert.AreEqual(TextEncoding.Utf8, Read(Sjis("表"), Sjis("能"), Sjis("力"), Utf8("能力\n")).Format.Encoding);
        // A label says nothing about the text.
        Assert.AreEqual(TextEncoding.ShiftJis, Read(Sjis("表\nb"), Sjis("表\nc"), Utf8("d"), Utf8("<<<<<<< 機能/表示\nc\n=======\nd\n>>>>>>> 題名")).Format.Encoding);
        Assert.AreEqual(TextEncoding.ShiftJis, Read(null, Utf8("a"), Utf8("b"), Utf8("<<<<<<< 機能\na\n=======\nb\n>>>>>>> 題名"), whenAscii: TextEncoding.ShiftJis).Format.Encoding);
        // A version without line breaks does not turn the others into LF.
        Assert.AreEqual("\r\n", Read(Utf8("a\r\nb"), Utf8("a\r\nc"), Utf8("d"), null).Format.NewLine);
    }

    [TestMethod]
    public void Binary_versions_are_not_text()
    {
        Assert.IsNull(ConflictFile.From(null, [0], Utf8("a")));
        Assert.IsNull(ConflictFile.From([0], Utf8("a"), Utf8("b")));
        Assert.IsNull(ConflictFile.From(null, Utf8("a"), Utf8("b"))!.Read([0], TextEncoding.Utf8));
    }

    [TestMethod]
    public void Labels_keep_their_bytes_and_text_that_looks_like_one_keeps_its_encoding()
    {
        byte[] bytes = [.. Sjis(">>>>>>> 引用\n"), .. Utf8("<<<<<<< 機能/👍\n"), .. Sjis("表示\n"), .. Utf8("||||||| 祖先\n=======\n"), .. Sjis("能力\n"), .. Utf8(">>>>>>> 题名\n"), .. Sjis("<<<<<<< 閉じない\n>>>>>>> 引用\n")];
        var (lines, format) = TextFile.Decode(bytes)!.Value;
        using var stream = new MemoryStream();
        TextFile.Write(stream, lines, format);
        CollectionAssert.AreEqual(bytes, stream.ToArray());
    }
}
