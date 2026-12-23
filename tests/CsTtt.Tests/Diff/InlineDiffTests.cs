using CsTtt.Diff;

namespace CsTtt.Tests.Diff;

[TestClass]
public class InlineDiffTests
{
    static string Mark(string line, List<(int Start, int End)> parts)
    {
        foreach (var (start, end) in Enumerable.Reverse(parts)) line = $"{line[..start]}[{line[start..end]}]{line[end..]}";
        return line;
    }

    [TestMethod]
    [DataRow("これは一行目の文章です。", "これは最初の文章です。", "これは[一行目]の文章です。", "これは[最初]の文章です。")]
    [DataRow("東京都庁へ行く", "東京府庁へ行く", "東京[都]庁へ行く", "東京[府]庁へ行く")]
    [DataRow("設定を変更しました。", "設定を変更します。", "設定を変更しま[した]。", "設定を変更しま[す]。")]
    [DataRow("日本語の文章", "日本語の長い文章", "日本語の文章", "日本語の[長い]文章")]
    [DataRow("var color = Get(a);", "var colour = Get(a, b);", "var [color] = Get(a);", "var [colour] = Get(a[, b]);")]
    [DataRow("𠮟る人がいる", "怒る人がいる", "[𠮟]る人がいる", "[怒]る人がいる")]
    [DataRow("まったく違う行", "completely different", "まったく違う行", "completely different")]
    [DataRow("", "x", "", "x")]
    public void Marks_what_a_reader_sees_as_changed(string old, string @new, string markedOld, string markedNew)
    {
        var (oldParts, newParts) = InlineDiff.Compute(old, @new);
        Assert.AreEqual((markedOld, markedNew), (Mark(old, oldParts), Mark(@new, newParts)));
    }

    [TestMethod]
    public void Characters_are_never_cut()
    {
        string[] pieces = ["か", "が", "か\u3099", "ﾊﾞ", "ﾊ", "👨‍👩‍👧", "👍", "𠮟", "漢", "a", " ", "ー"];
        var random = new Random(3);
        string Line() => string.Concat(Enumerable.Range(0, random.Next(1, 12)).Select(_ => pieces[random.Next(pieces.Length)]));
        for (var round = 0; round < 5000; round++)
        {
            var (old, @new) = (Line(), Line());
            var (oldParts, newParts) = InlineDiff.Compute(old, @new);
            foreach (var (line, parts) in new[] { (old, oldParts), (@new, newParts) })
            {
                var starts = new HashSet<int> { line.Length };
                for (var at = 0; at < line.Length; at = CsTtt.Editing.CellText.Next(line, at)) starts.Add(at);
                foreach (var (start, end) in parts) Assert.IsTrue(start < end && starts.Contains(start) && starts.Contains(end), $"{old} | {@new}: {start}-{end}");
            }
        }
    }
}
