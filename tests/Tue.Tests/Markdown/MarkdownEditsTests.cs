using Tue.Markdown;
using Tue.Text;

namespace Tue.Tests.Markdown;

[TestClass]
public class MarkdownEditsTests
{
    static readonly Indentation Spaces2 = new(false, 2);
    static readonly Indentation Spaces4 = new(false, 4);
    static readonly Indentation Tabs4 = new(true, 4);

    static (TextBuffer Buffer, Selections Selections) Parse(string text)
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

    static void Check(string before, string after, Func<TextBuffer, Selections, Selections> edit)
    {
        var (buffer, selections) = Parse(before);
        var original = buffer.GetText();
        var versionBefore = buffer.Version;
        var result = edit(buffer, selections);
        var (expected, expectedSelections) = Parse(after);
        Assert.AreEqual(expected.GetText(), buffer.GetText());
        Assert.AreEqual(expectedSelections, result);
        if (buffer.GetText() == original)
        {
            Assert.IsFalse(buffer.CanUndo, "No change must leave nothing to undo.");
            Assert.AreEqual(versionBefore, buffer.Version, "No change must not bump buffer version.");
            return;
        }
        Assert.AreEqual(selections, buffer.Undo(), "One undo must restore selections.");
        Assert.AreEqual(original, buffer.GetText(), "One undo must restore text.");
        Assert.AreEqual(result, buffer.Redo(), "Redo must restore selections.");
        Assert.AreEqual(expected.GetText(), buffer.GetText());
    }

    static void CheckTry(string before, string after, Func<TextBuffer, Selections, Selections?> edit)
        => Check(before, after, (b, s) =>
        {
            var result = edit(b, s);
            Assert.IsNotNull(result, "Expected Markdown edit to handle input.");
            return result.Value;
        });

    static void CheckTryNull(string before, Func<TextBuffer, Selections, Selections?> edit)
    {
        var (buffer, selections) = Parse(before);
        var version = buffer.Version;
        Assert.IsNull(edit(buffer, selections));
        Assert.AreEqual(version, buffer.Version);
        Assert.IsFalse(buffer.CanUndo);
    }

    [TestMethod]
    [DataRow("- a", "", "", ListKind.Unordered, "-", '-', " ", null, 2)]
    [DataRow("  * b", "", "  ", ListKind.Unordered, "*", '*', " ", null, 4)]
    [DataRow("+ [ ] task", "", "", ListKind.Unordered, "+", '+', " ", ' ', 6)]
    [DataRow("- [x] done", "", "", ListKind.Unordered, "-", '-', " ", 'x', 6)]
    [DataRow("- [X] done", "", "", ListKind.Unordered, "-", '-', " ", 'X', 6)]
    [DataRow("- [ ]", "", "", ListKind.Unordered, "-", '-', " ", ' ', 5)]
    [DataRow("12. item", "", "", ListKind.Ordered, "12.", '.', " ", null, 4)]
    [DataRow("  3) item", "", "  ", ListKind.Ordered, "3)", ')', " ", null, 5)]
    [DataRow("> - quoted", "> ", "", ListKind.Unordered, "-", '-', " ", null, 4)]
    [DataRow("> >   1. [x] deep", "> > ", "  ", ListKind.Ordered, "1.", '.', " ", 'x', 13)]
    [DataRow("- [ ](https://example.com)", "", "", ListKind.Unordered, "-", '-', " ", null, 2)]
    [DataRow("- [x]tight", "", "", ListKind.Unordered, "-", '-', " ", null, 2)]
    [DataRow("123456789. max", "", "", ListKind.Ordered, "123456789.", '.', " ", null, 11)]
    public void ListLine_parses_valid_list_items(string line, string quote, string indent, ListKind kind, string marker, char delim, string after, char? task, int contentCol)
    {
        Assert.IsTrue(ListLine.TryParse(line, out var list));
        Assert.AreEqual(quote, list.QuotePrefix);
        Assert.AreEqual(indent, list.Indent);
        Assert.AreEqual(kind, list.Kind);
        Assert.AreEqual(marker, list.Marker);
        Assert.AreEqual(delim, list.Delimiter);
        Assert.AreEqual(after, list.AfterMarker);
        Assert.AreEqual(task, list.TaskCheck);
        Assert.AreEqual(contentCol, list.ContentColumn);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("-")]
    [DataRow("-item")]
    [DataRow("- - -")]
    [DataRow("* * *")]
    [DataRow("*  *  *  ")]
    [DataRow("---")]
    [DataRow("1.no-space")]
    [DataRow("1234567890. too-many-digits")]
    [DataRow("# heading")]
    public void ListLine_rejects_non_list_lines(string line) => Assert.IsFalse(ListLine.TryParse(line, out _));

    [TestMethod]
    public void NonProseLines_marks_yaml_front_matter_and_fences()
    {
        var lines = TextBuffer.SplitLines("""
            ---
            title: test
            - not a list
            ---
            - prose
            ```cs
            - inside backtick fence
            ~~~
            ```
            ``inline`` ```not-a-fence```
            ~~~
            ```
            - inside tilde fence
            ~~~~
            > ```
            > - inside quoted fence
            
            - prose after quote ends
            """.ReplaceLineEndings("\n"));

        var flags = MarkdownEdits.NonProseLines(lines);
        bool[] expected =
        [
            true, true, true, true,
            false,
            true, true, true, true,
            false,
            true, true, true, true,
            true, true,
            false,
            false,
        ];
        CollectionAssert.AreEqual(expected, flags);
        Assert.IsTrue(MarkdownEdits.IsNonProse(lines, 1));
        Assert.IsFalse(MarkdownEdits.IsNonProse(lines, 4));
        Assert.IsFalse(MarkdownEdits.IsNonProse(lines, -1));
    }

    [TestMethod]
    public void NonProseLines_closes_front_matter_with_dots_and_ignores_unclosed_rule()
    {
        var withDots = TextBuffer.SplitLines("---\na: 1\n...\n- prose");
        CollectionAssert.AreEqual(new[] { true, true, true, false }, MarkdownEdits.NonProseLines(withDots));

        var unclosed = TextBuffer.SplitLines("---\n- prose");
        CollectionAssert.AreEqual(new[] { false, false }, MarkdownEdits.NonProseLines(unclosed));
    }

    [TestMethod]
    [DataRow("^foo|", InlineStyle.Bold, "**^foo|**")]
    [DataRow("**^foo|**", InlineStyle.Bold, "^foo|")]
    [DataRow("^**foo**|", InlineStyle.Bold, "^foo|")]
    [DataRow("^ foo |", InlineStyle.Bold, " **^foo|** ")]
    [DataRow("| foo ^", InlineStyle.Bold, " **|foo^** ")]
    [DataRow("^foo|", InlineStyle.Italic, "*^foo|*")]
    [DataRow("*^foo|*", InlineStyle.Italic, "^foo|")]
    [DataRow("^foo|", InlineStyle.Strikethrough, "~~^foo|~~")]
    [DataRow("~~^foo|~~", InlineStyle.Strikethrough, "^foo|")]
    [DataRow("^foo|", InlineStyle.Code, "`^foo|`")]
    [DataRow("`^foo|`", InlineStyle.Code, "^foo|")]
    [DataRow("``^foo|``", InlineStyle.Code, "^foo|")]
    [DataRow("^``foo``|", InlineStyle.Code, "^foo|")]
    [DataRow("^foo\nbar|", InlineStyle.Bold, "**^foo\nbar|**")]
    [DataRow("**^foo\nbar|**", InlineStyle.Bold, "^foo\nbar|")]
    public void ToggleInline_wraps_and_unwraps_selections(string before, InlineStyle style, string after)
        => Check(before, after, (b, s) => MarkdownEdits.ToggleInline(b, s, style));

    [TestMethod]
    [DataRow("**^foo|**", InlineStyle.Italic, "***^foo|***")]
    [DataRow("***^foo|***", InlineStyle.Italic, "**^foo|**")]
    [DataRow("***^foo|***", InlineStyle.Bold, "*^foo|*")]
    [DataRow("*^foo|*", InlineStyle.Bold, "***^foo|***")]
    [DataRow("^**foo**|", InlineStyle.Italic, "*^**foo**|*")]
    [DataRow("^***foo***|", InlineStyle.Italic, "^**foo**|")]
    [DataRow("^***foo***|", InlineStyle.Bold, "^*foo*|")]
    [DataRow("**he|llo**", InlineStyle.Italic, "***he|llo***")]
    [DataRow("***he|llo***", InlineStyle.Italic, "**he|llo**")]
    [DataRow("***he|llo***", InlineStyle.Bold, "*he|llo*")]
    [DataRow("*he|llo*", InlineStyle.Bold, "***he|llo***")]
    public void ToggleInline_preserves_star_parity_between_bold_and_italic(string before, InlineStyle style, string after)
        => Check(before, after, (b, s) => MarkdownEdits.ToggleInline(b, s, style));

    [TestMethod]
    [DataRow("he|llo", InlineStyle.Bold, "**he|llo**")]
    [DataRow("**he|llo**", InlineStyle.Bold, "he|llo")]
    [DataRow("東|京へドライブ", InlineStyle.Bold, "**東|京**へドライブ")]
    [DataRow("**東|京**へドライブ", InlineStyle.Bold, "東|京へドライブ")]
    [DataRow("foo |", InlineStyle.Bold, "foo **|**")]
    [DataRow("foo **|**", InlineStyle.Bold, "foo |")]
    [DataRow("foo **|**", InlineStyle.Italic, "foo ***|***")]
    [DataRow("foo ***|***", InlineStyle.Italic, "foo **|**")]
    [DataRow("foo ***|***", InlineStyle.Bold, "foo *|*")]
    [DataRow("foo *|*", InlineStyle.Italic, "foo |")]
    [DataRow("foo ~~|~~", InlineStyle.Strikethrough, "foo |")]
    [DataRow("|hello", InlineStyle.Bold, "**|hello**")]
    [DataRow("hello|", InlineStyle.Bold, "**hello|**")]
    [DataRow("he|llo", InlineStyle.Strikethrough, "~~he|llo~~")]
    [DataRow("he|llo", InlineStyle.Code, "`he|llo`")]
    [DataRow("foo `|`", InlineStyle.Code, "foo |")]
    public void ToggleInline_handles_carets_words_and_empty_pairs(string before, InlineStyle style, string after)
        => Check(before, after, (b, s) => MarkdownEdits.ToggleInline(b, s, style));

    [TestMethod]
    [DataRow("^one| ^two|", InlineStyle.Bold, "**^one|** **^two|**")]
    [DataRow("o|ne\nt|wo", InlineStyle.Code, "`o|ne`\n`t|wo`")]
    [DataRow("^a|^b|", InlineStyle.Bold, "**^a|****^b|**")]
    public void ToggleInline_supports_multi_cursor_in_one_undo_step(string before, InlineStyle style, string after)
        => Check(before, after, (b, s) => MarkdownEdits.ToggleInline(b, s, style));

    [TestMethod]
    [DataRow("foo|", 1, "# foo|")]
    [DataRow("|foo", 1, "# |foo")]
    [DataRow("# foo|", 1, "## foo|")]
    [DataRow("##### f|oo", 1, "###### f|oo")]
    [DataRow("###### f|oo", 1, "f|oo")]
    [DataRow("#hashtag|", 1, "# #hashtag|")]
    [DataRow("foo|", -1, "foo|")]
    [DataRow("# f|oo", -1, "f|oo")]
    [DataRow("### f|oo", -1, "## f|oo")]
    [DataRow("> f|oo", 1, "> # f|oo")]
    [DataRow("> ## f|oo", -1, "> # f|oo")]
    [DataRow("> ###### f|oo", 1, "> f|oo")]
    [DataRow("^a\n# b|", 1, "# ^a\n## b|")]
    [DataRow("```\nfoo|\n```", 1, "```\nfoo|\n```")]
    public void ChangeHeading_steps_levels_and_skips_non_prose(string before, int delta, string after)
        => Check(before, after, (b, s) => MarkdownEdits.ChangeHeading(b, s, delta));

    [TestMethod]
    [DataRow("a|", "- [ ] a|")]
    [DataRow("|", "- [ ] |")]
    [DataRow("  a|", "  - [ ] a|")]
    [DataRow(">   a|", ">   - [ ] a|")]
    [DataRow("- a|", "- [ ] a|")]
    [DataRow("1. a|", "1. [ ] a|")]
    [DataRow("- [ ] a|", "- [x] a|")]
    [DataRow("- [x] a|", "- [ ] a|")]
    [DataRow("- [X] a|", "- [ ] a|")]
    [DataRow("^a\n\nb|", "- [ ] ^a\n\n- [ ] b|")]
    [DataRow("^a\n- b\n- [x] c|", "- [ ] ^a\n- [ ] b\n- [x] c|")]
    [DataRow("^- [ ] a\n- [x] b|", "^- [x] a\n- [x] b|")]
    [DataRow("^- [x] a\n- [X] b|", "^- [ ] a\n- [ ] b|")]
    [DataRow("- [ ] ^a\n- [x] b|", "- [x] ^a\n- [x] b|")]
    [DataRow("1. [ ] a|", "1. [x] a|")]
    [DataRow("^\n  |", "^\n  |")]
    [DataRow("```\n- a|\n```", "```\n- a|\n```")]
    public void ToggleTaskList_converts_checks_and_unchecks(string before, string after)
        => Check(before, after, MarkdownEdits.ToggleTaskList);

    [TestMethod]
    public void ToggleList_cycles_through_all_list_markers()
    {
        Check("a|", "- a|", MarkdownEdits.ToggleList);
        Check("- a|", "* a|", MarkdownEdits.ToggleList);
        Check("* a|", "+ a|", MarkdownEdits.ToggleList);
        Check("+ a|", "1. a|", MarkdownEdits.ToggleList);
        Check("1. a|", "1) a|", MarkdownEdits.ToggleList);
        Check("1) a|", "a|", MarkdownEdits.ToggleList);
        Check("^a\n\nb\nc|", "- ^a\n\n- b\n- c|", MarkdownEdits.ToggleList);
        Check("^+ a\nb\nc|", "^1. a\n2. b\n3. c|", MarkdownEdits.ToggleList);
        Check("+ ^a\nb\nc|", "1. ^a\n2. b\n3. c|", MarkdownEdits.ToggleList);
        Check("^- a\n  - b\n  - c\n- d|", "^* a\n  * b\n  * c\n* d|", MarkdownEdits.ToggleList);
        Check("^+ a\n  + b\n  + c\n+ d|", "^1. a\n  1. b\n  2. c\n2. d|", MarkdownEdits.ToggleList);
        Check("+ a|\nsep\n+ b|", "1. a|\nsep\n1. b|", MarkdownEdits.ToggleList);
        Check("  |", "  |", MarkdownEdits.ToggleList);
        Check("```\na|\n```", "```\na|\n```", MarkdownEdits.ToggleList);
    }

    [TestMethod]
    public void RenumberLists_handles_nested_loose_delimiters_quotes_and_fences()
    {
        Check("""
            ---
            3. yaml
            ---
            3. a
               9. sub1
               4. sub2

            8. b
            5) paren1
            9) paren2
            ```
            7. code
            ```
            > 4. q1
            > 9. q2
            |plain
            """.ReplaceLineEndings("\n"), """
            ---
            3. yaml
            ---
            1. a
               1. sub1
               2. sub2

            2. b
            1) paren1
            2) paren2
            ```
            7. code
            ```
            > 1. q1
            > 2. q2
            |plain
            """.ReplaceLineEndings("\n"), MarkdownEdits.RenumberLists);
    }

    [TestMethod]
    public void RenumberLists_targets_touched_block_and_is_idempotent()
    {
        Check("5. a|\n9. b\n\n\n4. other\n8. list", "1. a|\n2. b\n\n\n4. other\n8. list", MarkdownEdits.RenumberLists);
        Check("1. a|\n2. b", "1. a|\n2. b", MarkdownEdits.RenumberLists);
        Check("^plain|\n\n5. a\n9. b", "^plain|\n\n5. a\n9. b", MarkdownEdits.RenumberLists);
        Check("1. a|\n   - sub\n5. b", "1. a|\n   - sub\n2. b", MarkdownEdits.RenumberLists);
        Check("1. a|\n   ```\n   9. code\n   ```\n5. b", "1. a|\n   ```\n   9. code\n   ```\n2. b", MarkdownEdits.RenumberLists);
        Check("1. a\n```\n9. code\n```\n5. b|", "1. a\n```\n9. code\n```\n1. b|", MarkdownEdits.RenumberLists);
    }

    [TestMethod]
    [DataRow("- a|", "- a\n- |")]
    [DataRow("- a|b", "- a\n- |b")]
    [DataRow("- foo^bar|baz", "- foo\n- |baz")]
    [DataRow("- [x] done|", "- [x] done\n- [ ] |")]
    [DataRow("- [ ] todo|", "- [ ] todo\n- [ ] |")]
    [DataRow("1. a|", "1. a\n2. |")]
    [DataRow("5. a|\n6. b\n7. c", "5. a\n6. |\n7. b\n8. c")]
    [DataRow("1. a|\n   1. sub\n2. b", "1. a\n2. |\n   1. sub\n3. b")]
    [DataRow("1. a|\n2. b|", "1. a\n2. |\n3. b\n4. |")]
    [DataRow("- a|\nplain|", "- a\n- |\nplain\n|")]
    [DataRow("> - a|", "> - a\n> - |")]
    [DataRow("- |", "|")]
    [DataRow("- [ ] |", "|")]
    [DataRow("> - |", "> |")]
    [DataRow("1. |\n2. b", "|\n1. b")]
    [DataRow("1. a\n2. |\n3. b", "1. a\n|\n2. b")]
    [DataRow("1. a\n   1. b\n   2. |\n2. c", "1. a\n   1. b\n2. |\n3. c")]
    [DataRow("- a\n  1. b\n  2. |", "- a\n  1. b\n- |")]
    [DataRow("- a\n  - b\n  - |", "- a\n  - b\n- |")]
    [DataRow("- [ ] a\n  - [ ] |", "- [ ] a\n- [ ] |")]
    [DataRow("    - |", "  - |")]
    [DataRow("|- a", "\n|- a")]
    public void TryEnter_continues_outdents_and_clears_list_items(string before, string after)
        => CheckTry(before, after, (b, s) => MarkdownEdits.TryEnter(b, s, Spaces2, autoIndent: true, shift: false));

    [TestMethod]
    [DataRow("- a|", "- a\n  |")]
    [DataRow("1. a|", "1. a\n   |")]
    [DataRow("- [ ] a|", "- [ ] a\n      |")]
    [DataRow("> - a|", "> - a\n>   |")]
    [DataRow("\t- a|", "\t- a\n\t  |")]
    public void TryEnter_with_shift_inserts_aligned_continuation_line(string before, string after)
        => CheckTry(before, after, (b, s) => MarkdownEdits.TryEnter(b, s, Spaces2, autoIndent: true, shift: true));

    [TestMethod]
    [DataRow("plain text|")]
    [DataRow("```\n- code|\n```")]
    [DataRow("---\n- yaml|\n---")]
    public void TryEnter_returns_null_outside_prose_lists(string before)
        => CheckTryNull(before, (b, s) => MarkdownEdits.TryEnter(b, s, Spaces2, autoIndent: true, shift: false));

    [TestMethod]
    [DataRow("- a|", "    - a|")]
    [DataRow("- a\n- b|", "- a\n  - b|")]
    [DataRow("1. a\n2. b|\n3. c", "1. a\n   1. b|\n2. c")]
    [DataRow("10. a\n11. b|", "10. a\n    1. b|")]
    [DataRow("1. a\n   - b|", "1. a\n     - b|")]
    [DataRow("> 1. a\n> 2. b|", "> 1. a\n>    1. b|")]
    [DataRow("1. parent\n^- a\n  - sub|", "1. parent\n^   - a\n     - sub|")]
    public void TryIndent_indents_adaptively_and_renumbers(string before, string after)
        => CheckTry(before, after, (b, s) => MarkdownEdits.TryIndent(b, s, Spaces4, outdent: false));

    [TestMethod]
    [DataRow("- a\n  - b|", "- a\n- b|")]
    [DataRow("1. a\n   1. b|\n   2. c\n2. d", "1. a\n2. b|\n   1. c\n3. d")]
    [DataRow("1. a\n   1. b\n   2. c|\n2. d", "1. a\n   1. b\n2. c|\n3. d")]
    [DataRow("- a\n  ^- b\n    - c|", "- a\n^- b\n  - c|")]
    [DataRow("> 1. a\n>    1. b|", "> 1. a\n> 2. b|")]
    [DataRow("- a|", "- a|")]
    public void TryIndent_outdents_to_ancestor_and_renumbers(string before, string after)
        => CheckTry(before, after, (b, s) => MarkdownEdits.TryIndent(b, s, Spaces4, outdent: true));

    [TestMethod]
    public void TryIndent_respects_tabs_mode_and_returns_null_outside_lists()
    {
        CheckTry("- a\n- b|", "- a\n\t- b|", (b, s) => MarkdownEdits.TryIndent(b, s, Tabs4, outdent: false));
        CheckTry("- a\n\t- b|", "- a\n- b|", (b, s) => MarkdownEdits.TryIndent(b, s, Tabs4, outdent: true));
        CheckTryNull("plain|", (b, s) => MarkdownEdits.TryIndent(b, s, Spaces4, outdent: false));
        CheckTryNull("```\n- code|\n```", (b, s) => MarkdownEdits.TryIndent(b, s, Spaces4, outdent: false));
    }

    [TestMethod]
    [DataRow("- [ ] |foo", "- |foo")]
    [DataRow("- [x] |foo", "- |foo")]
    [DataRow("- [ ]|", "- |")]
    [DataRow("- |foo", "|foo")]
    [DataRow("  1. |foo", "  |foo")]
    [DataRow("> - |foo", "> |foo")]
    [DataRow("1. |a\n2. b\n3. c", "|a\n1. b\n2. c")]
    [DataRow("1. a\n2. |b\n3. c", "1. a\n|b\n1. c")]
    [DataRow("1. a\n   1. |b\n   2. c\n2. d", "1. a\n   |b\n   1. c\n2. d")]
    [DataRow("- |a\nplain|", "|a\nplai|")]
    public void TryBackspace_deletes_checkbox_then_marker_and_renumbers(string before, string after)
        => CheckTry(before, after, (b, s) => MarkdownEdits.TryBackspace(b, s));

    [TestMethod]
    [DataRow("- f|oo")]
    [DataRow("|- foo")]
    [DataRow("- ^foo|")]
    [DataRow("```\n- |code\n```")]
    public void TryBackspace_returns_null_when_not_at_content_column(string before)
        => CheckTryNull(before, (b, s) => MarkdownEdits.TryBackspace(b, s));

    [TestMethod]
    [DataRow("^docs|", "https://example.com", "[docs](https://example.com)|")]
    [DataRow("^a| and ^b|", "  http://example.org/x  ", "[a](http://example.org/x)| and [b](http://example.org/x)|")]
    public void TryPasteLink_wraps_selections_when_clipboard_is_http_url(string before, string clipboard, string after)
        => CheckTry(before, after, (b, s) => MarkdownEdits.TryPasteLink(b, s, clipboard));

    [TestMethod]
    [DataRow("no selection|", "https://example.com")]
    [DataRow("^multi\nline|", "https://example.com")]
    [DataRow("^https://old.com|", "https://new.com")]
    [DataRow("^http://old.com|", "https://new.com")]
    [DataRow("^docs|", "not a url")]
    [DataRow("^docs|", "ftp://example.com")]
    [DataRow("^docs|", "https://example.com/a b")]
    [DataRow("^docs|", "https://a.com\nhttps://b.com")]
    [DataRow("```\n^code|\n```", "https://example.com")]
    [DataRow("---\n^yaml|\n---", "https://example.com")]
    public void TryPasteLink_returns_null_for_ineligible_selection_or_clipboard(string before, string clipboard)
        => CheckTryNull(before, (b, s) => MarkdownEdits.TryPasteLink(b, s, clipboard));
}
