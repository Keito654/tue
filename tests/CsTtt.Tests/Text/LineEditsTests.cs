using CsTtt.Text;

namespace CsTtt.Tests.Text;

[TestClass]
public class LineEditsTests
{
    static readonly Indentation Four = new(false, 4);

    static (TextBuffer, Selection) Parse(string text)
    {
        Position Take(ref string s, char mark)
        {
            var at = s.IndexOf(mark);
            var before = s[..at];
            s = s.Remove(at, 1);
            return TextBuffer.Advance(default, before);
        }
        if (!text.Contains('^')) { var only = Take(ref text, '|'); return (new TextBuffer(text), Selection.At(only)); }
        Position anchor, caret;
        if (text.IndexOf('^') < text.IndexOf('|')) { anchor = Take(ref text, '^'); caret = Take(ref text, '|'); }
        else { caret = Take(ref text, '|'); anchor = Take(ref text, '^'); }
        return (new TextBuffer(text), new Selection(anchor, caret));
    }

    internal static void Check(string before, string after, Func<TextBuffer, Selection, Selection> edit)
    {
        var (buffer, selection) = Parse(before);
        var original = buffer.GetText();
        var result = edit(buffer, selection);
        var (expected, expectedSelection) = Parse(after);
        Assert.AreEqual(expected.GetText(), buffer.GetText());
        Assert.AreEqual(expectedSelection, result);
        if (buffer.GetText() == original) { Assert.IsFalse(buffer.CanUndo, "No change must leave nothing to undo."); return; }
        buffer.Undo();
        Assert.AreEqual(original, buffer.GetText(), "One undo must restore the text.");
    }

    [TestMethod]
    [DataRow("  a|", "  a\n  |")]
    [DataRow("if {|", "if {\n    |")]
    [DataRow("if {|}", "if {\n    |\n}")]
    [DataRow("  日^本|語", "  日\n  |語")]
    public void New_line_keeps_and_deepens_indentation(string before, string after) => Check(before, after, (b, s) => LineEdits.NewLine(b, s, Four, true));

    [TestMethod]
    public void Closing_bracket_moves_out_one_level() => Check("{\n    |", "{\n}|", (b, s) => LineEdits.Type(b, s, "}", Four, true));

    [TestMethod]
    [DataRow("^a\n\n  b|", "// a\n\n//   b")]
    [DataRow("^// a\n//b|", "a\nb")]
    [DataRow("  ^x\n    y|", "  // x\n  //   y")]
    public void Comment_toggles_on_all_lines(string before, string after)
    {
        var (buffer, selection) = Parse(before);
        LineEdits.Comment(buffer, selection, "//", CommentChange.Toggle);
        Assert.AreEqual(after, buffer.GetText());
    }

    [TestMethod]
    [DataRow("a|b", "// a|b")]
    [DataRow("// a|", "// // a|")]
    [DataRow("^// a\nb|", "^// // a\n// b|")]
    [DataRow("  a^\n\n    b|", "  // a^\n\n  //   b|")]
    [DataRow("^a\nb\n|c", "^// a\n// b\n|c")]
    [DataRow("a\n  |\nb", "a\n  |\nb")]
    public void Comments_are_added_to_all_lines(string before, string after) => Check(before, after, (b, s) => LineEdits.Comment(b, s, "//", CommentChange.Add));

    [TestMethod]
    [DataRow("// a|b", "a|b")]
    [DataRow("  // // a|", "  // a|")]
    [DataRow("^// a\nb // c\n\n    //d|", "^a\nb // c\n\n    d|")]
    [DataRow("^// a\n// b\n|// c", "^a\nb\n|// c")]
    [DataRow("^a\n  \nb // c|", "^a\n  \nb // c|")]
    [DataRow("　// a|", "　// a|")]
    public void Comments_are_removed_where_they_are(string before, string after) => Check(before, after, (b, s) => LineEdits.Comment(b, s, "//", CommentChange.Remove));

    [TestMethod]
    public void Lines_move_delete_join_and_sort()
    {
        Check("a\nb|\nc", "b|\na\nc", (b, s) => LineEdits.Move(b, s, -1));
        Check("^a\nb|\nc", "c\n^a\nb|", (b, s) => LineEdits.Move(b, s, 1));
        Check("a|\nb", "b|", LineEdits.Delete);
        Check("a\nb|", "a|", LineEdits.Delete);
        Check("a|\n  b", "a| b", LineEdits.Join);
        Check("日本|\n語", "日本|語", LineEdits.Join);
        Check("c\nb\na|", "a\nb\nc|", LineEdits.Sort);
        Check("c|\nb\na\n", "a|\nb\nc\n", LineEdits.Sort);
        Check("  a|b\nc", "  ab\n  |\nc", LineEdits.InsertBelow);
    }

    [TestMethod]
    public void Indent_and_outdent_whole_lines()
    {
        Check("^a\n\nb|", "^    a\n\n    b|", (b, s) => LineEdits.Indent(b, s, Four) is var r ? new(new(0, 0), r.Caret) : default);
        Check("  ^a\n      b|", "^a\n  b|", (b, s) => LineEdits.Outdent(b, s, Four));
    }

    [TestMethod]
    public void Brackets_match_across_lines()
    {
        var buffer = new TextBuffer("f(a, (b)\n)");
        Assert.AreEqual((new Position(0, 1), new Position(1, 0)), LineEdits.MatchBracket(buffer, new(0, 1)));
        Assert.AreEqual((new Position(1, 0), new Position(0, 1)), LineEdits.MatchBracket(buffer, new(1, 1)));
        Assert.IsNull(LineEdits.MatchBracket(buffer, new(0, 3)));
    }
}
