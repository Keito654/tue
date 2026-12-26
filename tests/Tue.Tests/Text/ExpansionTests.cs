using Tue.Text;

namespace Tue.Tests.Text;

[TestClass]
public class ExpansionTests
{
    static (TextBuffer Buffer, Selection Selection) Parse(string marked)
    {
        var places = new List<Position>();
        var lines = marked.Split('\n').Select((line, y) =>
        {
            foreach (var x in line.Index().Where(c => c.Item == '|').Select((c, before) => c.Index - before)) places.Add(new(y, x));
            return line.Replace("|", "");
        }).ToArray();
        return (new TextBuffer(string.Join("\n", lines)), new(places[0], places[^1]));
    }

    [TestMethod]
    [DataRow("a fooB|ar b", "Bar", "fooBar", "a fooBar b")]
    [DataRow("|foo_bar", "foo", "foo_bar")]
    [DataRow("設定|画面を開く。", "設定画面", "設定画面を開く", "設定画面を開く。")]
    [DataRow("f(a, [b, |c])", "c", "b, c", "[b, c]", "a, [b, c]", "(a, [b, c])", "f(a, [b, c])")]
    [DataRow("f(a, |b, |c)", "a, b, c", "(a, b, c)", "f(a, b, c)")]
    [DataRow("x {\n  a = |1;  \n  b\n}\ny", "1", "a = 1;", "  a = 1;  ", "\n  a = 1;  \n  b\n", "{\n  a = 1;  \n  b\n}", "x {\n  a = 1;  \n  b\n}", "x {\n  a = 1;  \n  b\n}\ny")]
    [DataRow("  if x\n  {\n    |\n  }", "    ", "\n    \n  ", "{\n    \n  }", "  {\n    \n  }", "if x\n  {\n    \n  }", "  if x\n  {\n    \n  }")]
    [DataRow("( |) ]", " ", "( )", "( ) ]")]
    [DataRow("(|a", "a", "(a")]
    [DataRow("|")]
    public void Grows_from_a_word_to_the_whole_text(string marked, params string[] steps)
    {
        var (buffer, selection) = Parse(marked);
        CollectionAssert.AreEqual(steps, Expansion.Of(buffer, selection).ConvertAll(buffer.GetText));
    }

    [TestMethod]
    [DataRow("f|(a, b)", 0, 6)]
    [DataRow("f(a, b)|", 0, 1)]
    [DataRow("f(a|, [b])", 0, 8)]
    [DataRow("a| = f(b)", 0, 5)]
    [DataRow("{\n (a|)\n}", 1, 1)]
    [DataRow("{\n a|\n}", 2, 0)]
    [DataRow("a|", null, null)]
    public void Jumps_to_a_bracket(string marked, int? line, int? column)
    {
        var (buffer, selection) = Parse(marked);
        Assert.AreEqual(line is null ? null : new Position(line.Value, column!.Value), Brackets.Jump(buffer, selection.Caret));
    }

    [TestMethod]
    public void A_missing_bracket_in_a_huge_text_takes_no_time()
    {
        var buffer = new TextBuffer(string.Join("\n", Enumerable.Repeat("  f(a, [b, c]) { d; }", 200_000)));
        buffer.Replace(TextSpan.At(new(100_000, 0)), "(((");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        _ = Expansion.Of(buffer, Selection.At(new(100_000, 5)));
        Assert.IsLessThan(500, watch.ElapsedMilliseconds);
    }
}
