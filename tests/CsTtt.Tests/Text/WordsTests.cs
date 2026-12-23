using CsTtt.Editing;
using CsTtt.Text;

namespace CsTtt.Tests.Text;

[TestClass]
public class WordsTests
{
    [TestMethod]
    [DataRow("var x_1 = foo(bar);", "var|x_1|=|foo|(|bar|);")]
    [DataRow("東京へドライブする。", "東京|へ|ドライブ|する|。")]
    [DataRow("𠮟る　ﾊﾝｶｸ👍", "𠮟|る|ﾊﾝｶｸ|👍")]
    public void Words_split_where_the_script_changes(string line, string expected)
    {
        var words = new List<string>();
        for (var at = 0; at < line.Length;)
        {
            var end = Words.Next(line, at);
            words.Add(line[at..end].Trim());
            Assert.AreEqual(line[at..end].TrimStart().Length, end - Words.Previous(line, end), "Previous must undo Next.");
            at = end;
        }
        Assert.AreEqual(expected, string.Join('|', words));
    }

    [TestMethod]
    public void Columns_and_cells_convert_both_ways()
    {
        const string line = "a\t日𠮟か\u3099👨‍👩‍👧ﾊﾞ\u0001z";
        Assert.AreEqual(4 + 2 + 2 + 2 + 2 + 2 + 1 + 1, CellText.Width(line, 4));
        for (var column = 0; column < line.Length; column = CellText.Next(line, column))
            Assert.AreEqual(column, CellText.ColumnAt(line, CellText.CellAt(line, column, 4), 4));
    }

    [TestMethod]
    [DataRow("日本語", 6, "日本語")]
    [DataRow("日本語", 5, "日本…")]
    [DataRow("日本語", 4, "日…")]
    [DataRow("abc", 0, "")]
    public void Fit_never_exceeds_the_room(string text, int cells, string expected) => Assert.AreEqual(expected, CellText.Fit(text, cells));
}
