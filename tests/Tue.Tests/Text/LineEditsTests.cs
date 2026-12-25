using Tue.Text;

namespace Tue.Tests.Text;

[TestClass]
public class LineEditsTests
{
    static readonly Indentation Four = new(false, 4);

    /// <summary>Reads a text where | marks a caret. With a ^ in the text, every selection has both marks: ^ stands at its other end.</summary>
    static (TextBuffer, Selections) Parse(string text)
    {
        var marks = new List<Position>();
        var plain = "";
        foreach (var c in text)
            if (c is '|' or '^') marks.Add(TextBuffer.Advance(default, plain));
            else plain += c;
        var order = string.Concat(text.Where(c => c is '|' or '^'));
        List<Selection> selections = !order.Contains('^') ? [.. marks.Select(Selection.At)]
            : [.. marks.Chunk(2).Select((pair, i) => order[2 * i] == '^' ? new Selection(pair[0], pair[1]) : new Selection(pair[1], pair[0]))];
        return (new TextBuffer(plain), Selections.Of(selections, 0));
    }

    internal static void Check(string before, string after, Func<TextBuffer, Selections, Selections> edit)
    {
        var (buffer, selections) = Parse(before);
        var original = buffer.GetText();
        var result = edit(buffer, selections);
        var (expected, expectedSelections) = Parse(after);
        Assert.AreEqual(expected.GetText(), buffer.GetText());
        Assert.AreEqual(expectedSelections, result);
        if (buffer.GetText() == original) { Assert.IsFalse(buffer.CanUndo, "No change must leave nothing to undo."); return; }
        Assert.AreEqual(selections, buffer.Undo(), "Undo must select again what was selected.");
        Assert.AreEqual(original, buffer.GetText(), "One undo must restore the text.");
        Assert.AreEqual(result, buffer.Redo(), "Redo must select what the edit left selected.");
        Assert.AreEqual(expected.GetText(), buffer.GetText());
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
        Check("  a|b\nc", "  ab\n  |\nc", (b, s) => LineEdits.InsertBelow(b, s, Four, true));
    }

    [TestMethod]
    public void Indent_and_outdent_whole_lines()
    {
        Check("^a\n\nb|", "^    a\n\n    b|", (b, s) => LineEdits.Indent(b, s, Four));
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

    [TestMethod]
    [DataRow("a^|b^|\n^cd|", "x", "ax^|bx^|\nx^|")]
    [DataRow("^語|\n|  ^b", "\n", "\n^|\n\n^|b")]
    [DataRow("{\n    |\n        |", "}", "{\n}|\n    }|")]
    public void Text_is_typed_at_every_caret(string before, string text, string after) => Check(before, after, (b, s) => LineEdits.Type(b, s, text, Four, true));

    [TestMethod]
    [DataRow("a {|\n  b|", "a {\n    |\n  b\n  |")]
    [DataRow("(|)[|]", "(\n    |\n)[\n    |\n]")]
    public void New_lines_are_added_at_every_caret(string before, string after) => Check(before, after, (b, s) => LineEdits.NewLine(b, s, Four, true));

    [TestMethod]
    [DataRow("one|\ntwo|", "on|\ntw|")]
    [DataRow("a|b|c", "|c")]
    [DataRow("a\n|b\n|", "a|b|")]
    [DataRow("|a\nb|", "|a\n|")]
    [DataRow("^ab|c^|", "^|^|")]
    public void Every_caret_deletes_the_character_before_it(string before, string after) => Check(before, after, (b, s) => LineEdits.Delete(b, s,
        p => p.Column > 0 ? p with { Column = p.Column - 1 } : p.Line > 0 ? new(p.Line - 1, b[p.Line - 1].Length) : p));

    [TestMethod]
    [DataRow("a\nb|\nc|\nd", "b|\nc|\na\nd")]
    [DataRow("a\nb|\nc\nd|", "b|\na\nd|\nc")]
    [DataRow("a|\nb\nc|", "a|\nc|\nb")]
    [DataRow("a\n^b\n|^c|", "^b\n|^c|\na")]
    public void Lines_of_every_selection_move_up(string before, string after) => Check(before, after, (b, s) => LineEdits.Move(b, s, -1));

    [TestMethod]
    [DataRow("a|\nb\nc|\nd", "b|\nd|")]
    [DataRow("a|\nb|\nc", "c|")]
    [DataRow("a\nb|\nc|", "a|")]
    [DataRow("a|b|\nc", "c|")]
    public void Lines_of_every_selection_are_deleted(string before, string after) => Check(before, after, LineEdits.Delete);

    [TestMethod]
    [DataRow("a|\nb\nc|\nd", "a| b\nc| d")]
    [DataRow("a|\nb|\nc", "a| b\nc")]
    [DataRow("^a \n  b|\n^c\nd\n|e", "^a b|\n^c d\n|e")]
    public void Lines_of_every_selection_are_joined(string before, string after) => Check(before, after, LineEdits.Join);

    [TestMethod]
    [DataRow("a|b\nc", "ab\na|b\nc", "a|b\nab\nc")]
    [DataRow("a\n^b\n|c", "a\nb\n^b\n|c", "a\n^b\n|b\nc")]
    [DataRow("a^\nb|", "a\nb\na^\nb|", "a^\nb|\na\nb")]
    [DataRow("a|\nb|\nc|c|", "a\na|\nb\nb|\ncc\nc|c|", "a|\na\nb|\nb\nc|c|\ncc")]
    public void Lines_are_copied(string before, string down, string up)
    {
        Check(before, down, (b, s) => LineEdits.Copy(b, s, 1));
        Check(before, up, (b, s) => LineEdits.Copy(b, s, -1));
    }

    [TestMethod]
    [DataRow("|a", "|\na")]
    [DataRow("  a\nb|", "  a\n  |\nb")]
    [DataRow("a {\n    b|\n}|", "a {\n    |\n    b\n    |\n}")]
    public void Lines_are_inserted_above(string before, string after) => Check(before, after, (b, s) => LineEdits.InsertAbove(b, s, Four, true));

    [TestMethod]
    public void Line_edits_work_at_every_selection()
    {
        Check("^c\nb|\nx\n^z\ny|", "^b\nc|\nx\n^y\nz|", LineEdits.Sort);
        Check("a|b\nc|", "ab\n|\nc\n|", (b, s) => LineEdits.InsertBelow(b, s, Four, true));
        Check("|a\n|\n  b|", "    |a\n    |\n      b|", (b, s) => LineEdits.Indent(b, s, Four));
        Check("a|\n// b|", "// a|\nb|", (b, s) => LineEdits.Comment(b, s, "//", CommentChange.Toggle));
        Check("a |\n|b  \n\t|", "a|\n|b\n|", LineEdits.TrimTrailingWhitespace);
    }
}
