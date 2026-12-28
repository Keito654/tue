using Tue.Editing;
using Tue.Markdown;
using Tue.Text;

namespace Tue.Tests.Markdown;

[TestClass]
public class MarkdownTableTests
{
    static int CellWidth(string text) => CellText.Width(text, 4);

    const char Caret = '¦';
    const char Anchor = '‹';

    static (TextBuffer Buffer, Selections Selections) Parse(string text)
    {
        var normalized = text.ReplaceLineEndings("\n");
        var marks = new List<Position>();
        var plain = "";
        foreach (var c in normalized)
            if (c is Caret or Anchor) marks.Add(TextBuffer.Advance(default, plain));
            else plain += c;
        if (marks.Count == 0) return (new TextBuffer(plain), Selection.At(default));
        var order = string.Concat(normalized.Where(c => c is Caret or Anchor));
        List<Selection> selections = !order.Contains(Anchor) ? [.. marks.Select(Selection.At)]
            : [.. marks.Chunk(2).Select((pair, i) => order[2 * i] == Anchor ? new Selection(pair[0], pair[1]) : new Selection(pair[1], pair[0]))];
        return (new TextBuffer(plain), Selections.Of(selections, 0));
    }

    static void AssertPipesAligned(string formatted)
    {
        var lines = TextBuffer.SplitLines(formatted);
        int[]? expected = null;
        foreach (var line in lines)
        {
            var cells = new List<int>();
            for (var i = 0; i < line.Length; i++)
                if (line[i] == '|' && (i == 0 || line[i - 1] != '\\'))
                    cells.Add(CellText.CellAt(line, i, 4));
            if (expected is null) expected = [.. cells];
            else CollectionAssert.AreEqual(expected, cells, $"Pipe columns misaligned on line: {line}");
        }
    }

    [TestMethod]
    public void Formats_basic_table_and_all_column_alignments()
    {
        var (buffer, selections) = Parse("""
            |a|b|c|d|
            |-|:-|:---:|--:|
            |1|left|mid|right|
            |longer|x|y|2|
            """);

        var (_, changed) = MarkdownTable.FormatDocument(buffer, selections, CellWidth);
        Assert.IsTrue(changed);
        var expected = """
            | a      | b    |  c  |     d |
            | ------ | :--- | :-: | ----: |
            | 1      | left | mid | right |
            | longer | x    |  y  |     2 |
            """.ReplaceLineEndings("\n");
        Assert.AreEqual(expected, buffer.GetText());
        AssertPipesAligned(buffer.GetText());
    }

    [TestMethod]
    public void Aligns_cjk_halfwidth_kana_surrogates_and_emoji_by_terminal_cells()
    {
        var (buffer, selections) = Parse("""
            |名前|数|値段|記号|
            |---|:-:|--:|---|
            |ﾊﾞﾅﾅ|1|100|𠮟|
            |りんご|12|1,000|👍|
            |a|3||ok|
            """);

        var (_, changed) = MarkdownTable.FormatDocument(buffer, selections, CellWidth);
        Assert.IsTrue(changed);
        var expected = """
            | 名前   | 数  |  値段 | 記号 |
            | ------ | :-: | ----: | ---- |
            | ﾊﾞﾅﾅ   |  1  |   100 | 𠮟   |
            | りんご | 12  | 1,000 | 👍   |
            | a      |  3  |       | ok   |
            """.ReplaceLineEndings("\n");
        Assert.AreEqual(expected, buffer.GetText());
        AssertPipesAligned(buffer.GetText());
    }

    [TestMethod]
    public void Respects_escaped_pipes_and_inline_code_spans()
    {
        var (buffer, selections) = Parse("""
            | expr | note |
            |---|---|
            | a\|b | `c|d` |
            | e\\| ``f|`g`` |
            | g\\\|h | \`x |
            | `unclosed | split |
            """);

        var (_, changed) = MarkdownTable.FormatDocument(buffer, selections, CellWidth);
        Assert.IsTrue(changed);
        var expected = """
            | expr      | note     |
            | --------- | -------- |
            | a\|b      | `c|d`    |
            | e\\       | ``f|`g`` |
            | g\\\|h    | \`x      |
            | `unclosed | split    |
            """.ReplaceLineEndings("\n");
        Assert.AreEqual(expected, buffer.GetText());
    }

    [TestMethod]
    public void Handles_missing_outer_pipes_and_uneven_column_counts()
    {
        var (buffer, selections) = Parse("""
            a | b
            - | -:
            1 | 2 | extra
            only
            | x |
            """);

        var (_, changed) = MarkdownTable.FormatDocument(buffer, selections, CellWidth);
        Assert.IsTrue(changed);
        var expected = """
            | a   |   b |       |
            | --- | --: | ----- |
            | 1   |   2 | extra |
            only
            | x |
            """.ReplaceLineEndings("\n");
        Assert.AreEqual(expected, buffer.GetText());
    }

    [TestMethod]
    public void Handles_missing_leading_or_trailing_outer_pipes_and_header_only_table()
    {
        var (buffer, selections) = Parse("""
            | a | b
            --- | ---
            c | d |

            x |
            - |
            """);

        var (_, changed) = MarkdownTable.FormatDocument(buffer, selections, CellWidth);
        Assert.IsTrue(changed);
        var expected = """
            | a   | b   |
            | --- | --- |
            | c   | d   |

            | x   |
            | --- |
            """.ReplaceLineEndings("\n");
        Assert.AreEqual(expected, buffer.GetText());
    }

    [TestMethod]
    public void Preserves_indented_and_blockquoted_table_prefixes()
    {
        var (buffer, selections) = Parse("""
              | a | b |
              |---|---|
              | 1 | 2 |

            > | col1 | col2 |
            > |:---|---:|
            > | x | y |
            """);

        var (_, changed) = MarkdownTable.FormatDocument(buffer, selections, CellWidth);
        Assert.IsTrue(changed);
        var expected = """
              | a   | b   |
              | --- | --- |
              | 1   | 2   |

            > | col1 | col2 |
            > | :--- | ---: |
            > | x    |    y |
            """.ReplaceLineEndings("\n");
        Assert.AreEqual(expected, buffer.GetText());
    }

    [TestMethod]
    public void Ignores_non_prose_blocks_setext_headings_and_plain_pipes()
    {
        var original = """
            ---
            | a | b |
            |---|---|
            | 1 | 2 |
            ---

            ```md
            | a | b |
            |---|---|
            | 1 | 2 |
            ```

            > ~~~
            > | a | b |
            > |---|---|
            > ~~~

            Title | Subtitle
            ---

            a | b
            c | d

            # Heading | Pipe
            |---|---|
            | 1 | 2 |
            """.ReplaceLineEndings("\n");

        var buffer = new TextBuffer(original);
        var version = buffer.Version;
        Assert.AreEqual(0, MarkdownTable.FindAll(buffer.Lines).Count);

        var (_, changed) = MarkdownTable.FormatDocument(buffer, Selection.At(default), CellWidth);
        Assert.IsFalse(changed);
        Assert.AreEqual(original, buffer.GetText());
        Assert.AreEqual(version, buffer.Version);
        Assert.IsFalse(buffer.CanUndo);
    }

    [TestMethod]
    public void Formatting_is_idempotent_and_uses_single_undo_step_for_multiple_tables()
    {
        var (buffer, selections) = Parse("""
            |a|b|
            |-|-|
            |1|2|

            text

            |c|d|
            |-|-|
            |3|4|
            """);
        var original = buffer.GetText();

        var (afterFirst, changed1) = MarkdownTable.FormatDocument(buffer, selections, CellWidth);
        Assert.IsTrue(changed1);
        var formatted = buffer.GetText();
        var versionAfterFirst = buffer.Version;

        var (afterSecond, changed2) = MarkdownTable.FormatDocument(buffer, afterFirst, CellWidth);
        Assert.IsFalse(changed2);
        Assert.AreEqual(afterFirst, afterSecond);
        Assert.AreEqual(versionAfterFirst, buffer.Version);

        Assert.AreEqual(selections, buffer.Undo());
        Assert.AreEqual(original, buffer.GetText());
        Assert.IsFalse(buffer.CanUndo);
        Assert.AreEqual(afterFirst, buffer.Redo());
        Assert.AreEqual(formatted, buffer.GetText());
    }

    [TestMethod]
    public void Preserves_caret_and_selection_offsets_inside_formatted_cells()
    {
        var (buffer, selections) = Parse("""
            |a|long|
            |-|---:|
            |ab¦cd|12|
            """);
        var (after, changed) = MarkdownTable.FormatDocument(buffer, selections, CellWidth);
        Assert.IsTrue(changed);
        var (expected, expectedSelections) = Parse("""
            | a    | long |
            | ---- | ---: |
            | ab¦cd |   12 |
            """);
        Assert.AreEqual(expected.GetText(), buffer.GetText());
        Assert.AreEqual(expectedSelections, after);

        var (cjkBuf, cjkSel) = Parse("""
            |名前|数値|
            |---|---:|
            |日本¦語|12|
            """);
        var (cjkAfter, cjkChanged) = MarkdownTable.FormatDocument(cjkBuf, cjkSel, CellWidth);
        Assert.IsTrue(cjkChanged);
        var (cjkExp, cjkExpSel) = Parse("""
            | 名前   | 数値 |
            | ------ | ---: |
            | 日本¦語 |   12 |
            """);
        Assert.AreEqual(cjkExp.GetText(), cjkBuf.GetText());
        Assert.AreEqual(cjkExpSel, cjkAfter);
    }

    [TestMethod]
    public void Preserves_caret_in_right_aligned_and_cjk_cells()
    {
        var (buffer, selections) = Parse("""
            |名前|数値|
            |---|---:|
            |りんご|1¦2|
            """);
        var (after, changed) = MarkdownTable.FormatDocument(buffer, selections, CellWidth);
        Assert.IsTrue(changed);
        var (expected, expectedSelections) = Parse("""
            | 名前   | 数値 |
            | ------ | ---: |
            | りんご |   1¦2 |
            """);
        Assert.AreEqual(expected.GetText(), buffer.GetText());
        Assert.AreEqual(expectedSelections, after);

        var (selBuf, sel) = Parse("""
            |a|b|
            |-|-|
            |x‹yz¦w|1|
            """);
        var (selAfter, selChanged) = MarkdownTable.FormatDocument(selBuf, sel, CellWidth);
        Assert.IsTrue(selChanged);
        var (selExp, selExpSel) = Parse("""
            | a    | b   |
            | ---- | --- |
            | x‹yz¦w | 1   |
            """);
        Assert.AreEqual(selExp.GetText(), selBuf.GetText());
        Assert.AreEqual(selExpSel, selAfter);
    }

    [TestMethod]
    public void FormatRange_and_FormatAtSelection_target_only_overlapping_tables()
    {
        var (buffer, selections) = Parse("""
            |a|b|
            |-|-|
            |1¦|2|

            middle

            |c|d|
            |-|-|
            |3|4|
            """);

        var (after, changed, found) = MarkdownTable.FormatAtSelection(buffer, selections, CellWidth);
        Assert.IsTrue(found);
        Assert.IsTrue(changed);
        var expected = """
            | a   | b   |
            | --- | --- |
            | 1   | 2   |

            middle

            |c|d|
            |-|-|
            |3|4|
            """.ReplaceLineEndings("\n");
        Assert.AreEqual(expected, buffer.GetText());

        var version = buffer.Version;
        var (again, changedAgain, foundAgain) = MarkdownTable.FormatAtSelection(buffer, after, CellWidth);
        Assert.IsTrue(foundAgain);
        Assert.IsFalse(changedAgain);
        Assert.AreEqual(after, again);
        Assert.AreEqual(version, buffer.Version);

        var outside = Selection.At(new(4, 0));
        var (none, changedNone, foundNone) = MarkdownTable.FormatAtSelection(buffer, outside, CellWidth);
        Assert.IsFalse(foundNone);
        Assert.IsFalse(changedNone);
        Assert.AreEqual(outside, none);
        Assert.AreEqual(version, buffer.Version);

        var rangeOnSecond = new Selection(new(6, 0), new(8, 5));
        var (_, rangeChanged) = MarkdownTable.FormatRange(buffer, rangeOnSecond, CellWidth);
        Assert.IsTrue(rangeChanged);
        Assert.IsNotNull(MarkdownTable.FindAt(buffer.Lines, 7));
        Assert.IsNull(MarkdownTable.FindAt(buffer.Lines, 4));
        Assert.IsNull(MarkdownTable.FindAt(buffer.Lines, -1));
        Assert.IsNull(MarkdownTable.FindAt(buffer.Lines, buffer.LineCount));
        Assert.AreEqual("| 3   | 4   |", buffer[8]);
    }

    [TestMethod]
    public void Enforces_minimum_column_width_and_expands_short_delimiter_row()
    {
        var (buffer, selections) = Parse("""
            |a|b|c|d|
            |-|:-|:---:|
            |1|2|3|4|
            """);

        var (_, changed) = MarkdownTable.FormatDocument(buffer, selections, CellWidth);
        Assert.IsTrue(changed);
        var expected = """
            | a   | b   |  c  | d   |
            | --- | :-- | :-: | --- |
            | 1   | 2   |  3  | 4   |
            """.ReplaceLineEndings("\n");
        Assert.AreEqual(expected, buffer.GetText());
        AssertPipesAligned(buffer.GetText());
    }

    [TestMethod]
    public void Stops_table_at_list_heading_thematic_break_or_quote_change()
    {
        var (buffer, selections) = Parse("""
            > |a|b|
            > |-|-|
            > |1|2|
            |3|4|

            |x|y|
            |-|-|
            - a | b
            """);

        var tables = MarkdownTable.FindAll(buffer.Lines);
        Assert.AreEqual(2, tables.Count);
        Assert.AreEqual((0, 2), (tables[0].StartLine, tables[0].EndLine));
        Assert.AreEqual((5, 6), (tables[1].StartLine, tables[1].EndLine));

        var (_, changed) = MarkdownTable.FormatDocument(buffer, selections, CellWidth);
        Assert.IsTrue(changed);
        var expected = """
            > | a   | b   |
            > | --- | --- |
            > | 1   | 2   |
            |3|4|

            | x   | y   |
            | --- | --- |
            - a | b
            """.ReplaceLineEndings("\n");
        Assert.AreEqual(expected, buffer.GetText());
    }

    [TestMethod]
    public void Preserves_caret_at_outer_edges_and_empty_cells()
    {
        var (leadBuf, leadSel) = Parse("¦|a|b|\n|-|-|\n|1|2|");
        var (leadAfter, _) = MarkdownTable.FormatDocument(leadBuf, leadSel, CellWidth);
        Assert.AreEqual(Selection.At(new(0, 0)), leadAfter);

        var (trailBuf, trailSel) = Parse("|a|b|¦\n|-|-|\n|1|2|");
        var (trailAfter, _) = MarkdownTable.FormatDocument(trailBuf, trailSel, CellWidth);
        Assert.AreEqual(Selection.At(new(0, trailBuf[0].Length)), trailAfter);

        var (emptyBuf, emptySel) = Parse("|a|b|\n|-|-|\n|¦|2|");
        var (emptyAfter, _) = MarkdownTable.FormatDocument(emptyBuf, emptySel, CellWidth);
        var (_, emptyExpSel) = Parse("| a   | b   |\n| --- | --- |\n| ¦    | 2   |");
        Assert.AreEqual(emptyExpSel, emptyAfter);
    }

    [TestMethod]
    public void Format_builds_formatted_lines_directly_from_TableBlock()
    {
        var table = new TableBlock(0, 2, "  ", [ColumnAlign.Left, ColumnAlign.Right], [["h1", "h2"], ["a", "100"]]);
        string[] expected =
        [
            "  | h1  |  h2 |",
            "  | :-- | --: |",
            "  | a   | 100 |",
        ];
        CollectionAssert.AreEqual(expected, MarkdownTable.Format(table, CellWidth));
    }
}
