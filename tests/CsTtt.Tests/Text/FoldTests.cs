using CsTtt.Text;

namespace CsTtt.Tests.Text;

[TestClass]
public class FoldTests
{
    static readonly string[] Lines = ["class A", "    int x", "", "    void M()", "        body", "class B"];

    static int[] Visible(FoldSet folds, int lines) => [.. Enumerable.Range(0, RowMap.Folded(folds, lines).Count).Select(r => RowMap.Folded(folds, lines)[r])];

    [TestMethod]
    public void Toggling_hides_the_deeper_lines_and_shows_them_again()
    {
        var folds = new FoldSet();
        Assert.AreEqual(3, folds.Toggle(Lines, 4));
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 5 }, Visible(folds, Lines.Length));
        folds.Toggle(Lines, 0);
        CollectionAssert.AreEqual(new[] { 0, 5 }, Visible(folds, Lines.Length));
        folds.Toggle(Lines, 0);
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 5 }, Visible(folds, Lines.Length));
        folds.CollapseAll(Lines);
        CollectionAssert.AreEqual(new[] { 0, 5 }, Visible(folds, Lines.Length));
        folds.Reveal(4);
        Assert.HasCount(Lines.Length, Visible(folds, Lines.Length));
    }

    [TestMethod]
    public void Folds_follow_their_text_when_lines_are_added_above()
    {
        var buffer = new TextBuffer([.. Lines]);
        var folds = new FoldSet();
        buffer.Changed += folds.Apply;
        folds.Toggle(buffer.Lines, 3);
        buffer.Replace(TextSpan.At(default), "one\ntwo\n");
        Assert.AreEqual(6, folds.EndOf(5));
        buffer.Replace(TextSpan.At(new(1, 0)), "typed");
        Assert.AreEqual(6, folds.EndOf(5));
        buffer.Replace(TextSpan.At(new(5, buffer[5].Length)), "!");
        Assert.AreEqual(6, folds.EndOf(5));
        buffer.Undo(); buffer.Undo(); buffer.Undo();
        Assert.AreEqual(4, folds.EndOf(3));
    }

    [TestMethod]
    public void Hidden_lines_report_the_gap_that_stands_for_them()
    {
        var map = RowMap.From([RowMap.Filler, 0, RowMap.Gap(0), 4, RowMap.Filler, 5], 6);
        CollectionAssert.AreEqual(new[] { 1, 2, 2, 2, 3, 5 }, Enumerable.Range(0, 6).Select(map.RowOf).ToArray());
        Assert.AreEqual(1, map.NearestLine(2, 1));
        Assert.AreEqual(4, map.NearestLine(4, -1));
        Assert.AreEqual(0, map.NearestLine(0, -1));
    }
}
