using Tue.App;
using Tue.Editing;
using Tue.Markdown;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Tests.Markdown;

[TestClass]
public class MarkdownLayoutTests
{
    static string Rows(string text, int width = 40) => string.Join('\n', MarkdownLayout.Render(text, width).Select(row => row.Text));

    [TestMethod]
    [DataRow("", "", DisplayName = "Empty")]
    [DataRow("# 題\n本文\n## 次\n本文", "# 題\n\n本文\n\n## 次\n\n本文", DisplayName = "Headings have blank lines around them")]
    [DataRow("*a* **b** ~~c~~ `d` \\*e\\* &amp; &copy;", "a b c d *e* & ©", DisplayName = "Inline marks go")]
    [DataRow("**「強調」**です。**注意！**必ず*（読）*む。", "「強調」です。注意！必ず（読）む。", DisplayName = "Marks next to Japanese punctuation go")]
    [DataRow("a * b, x_y_z, [ ] | c", "a * b, x_y_z, [ ] | c", DisplayName = "What only looks like marks stays")]
    [DataRow("a [b *c* ![d | **e ~~f", "a [b c ![d | **e ~~f", DisplayName = "Marks without an end stay")]
    [DataRow("日本語の\n続き", "日本語の続き", DisplayName = "A line break in Japanese adds no space")]
    [DataRow("word\n続き\nword\nword", "word 続き word word", DisplayName = "A line break next to Latin text is a space")]
    [DataRow("**強調**\n`続き`", "強調続き", DisplayName = "A line break between styled Japanese adds no space")]
    [DataRow("a  \nb\\\nc", "a\nb\nc", DisplayName = "Hard line breaks")]
    [DataRow("- a\n- b\n  - c\n    1. d\n- e", "• a\n• b\n  • c\n    1. d\n• e", DisplayName = "Nested lists")]
    [DataRow("- a\n\n  b\n\n- c", "• a\n\n  b\n\n• c", DisplayName = "A loose list")]
    [DataRow("9. a\n9. b\n\n3) c", " 9. a\n10. b\n\n3) c", DisplayName = "Numbers count up and line up")]
    [DataRow("- [ ] a\n- [x] b", "• ☐ a\n• ☑ b", DisplayName = "Tasks")]
    [DataRow("-\n- a", "•\n• a", DisplayName = "An empty item")]
    [DataRow("> a\n>\n> > b\n> - c\n\nd", "│ a\n│\n│ │ b\n│\n│ • c\n\nd", DisplayName = "Quotes")]
    [DataRow("- > a\n  > b", "• │ a b", DisplayName = "A quote in a list")]
    [DataRow("[a](b) [b](b) <http://c> www.d.com ![e](f) [g]\n\n[g]: h", "a (b) b http://c www.d.com e (f) g (h)", DisplayName = "Links show their address once")]
    [DataRow("![](a.png) [](b)", "a.png b", DisplayName = "Links without a text")]
    [DataRow("<div>\n <b>x</b>\n</div>\n\na <br> b", "<div>\n <b>x</b>\n</div>\n\na <br> b", DisplayName = "HTML stays as it is")]
    [DataRow("a\n\n```cs\nint  x;\n\n\ty\n```\n\n    b\n     c", "a\n\nint  x;\n\n\ty\n\nb\n c", DisplayName = "Code")]
    [DataRow("- a\n  ```\n  b\n\n  c\n  ```", "• a\n  b\n\n  c", DisplayName = "Code in a list")]
    [DataRow("a\n```\nb\n# c", "a\n\nb\n# c", DisplayName = "A fence that is never closed")]
    [DataRow("---\ntitle: x\n---\n\na", "title: x\n\na", DisplayName = "Front matter")]
    [DataRow("a\n\n***\n\nb", "a\n\n────────────────────────────────────────\n\nb", DisplayName = "A rule")]
    [DataRow("[a]: b\n\nc\n\n[d]: e\n", "c", DisplayName = "Definitions leave no gap")]
    [DataRow("a&#10;b&#13;c <a\nb>", "a b c <a b>", DisplayName = "A row is one line")]
    [DataRow("a  \n|b|\n|-|\n|c|", "a\n\nb\n─\nc", DisplayName = "A table right after a hard line break")]
    [DataRow("a\r\nb\r\n\r\n```\r\nc\r\nd\r\n```", "a b\n\nc\nd", DisplayName = "Windows line ends")]
    public void Renders(string text, string expected) => Assert.AreEqual(expected, Rows(text));

    [TestMethod]
    public void Tables_line_up_by_cells()
    {
        // ﾊﾞ takes two cells, although Unicode counts it as one character.
        Assert.AreEqual("""
            名前   │ 数 │  値段
            ───────┼────┼──────
            ﾊﾞﾅﾅ   │ 1  │   100
            りんご │ 12 │ 1,000
            a      │ 3  │
            """.ReplaceLineEndings("\n"), Rows("""
            | 名前 | 数 | 値段 |
            |---|:-:|--:|
            | ﾊﾞﾅﾅ | 1 | 100 |
            | **りんご** | `12` | 1,000 |
            | a | 3 |
            """, 10));
    }

    [TestMethod]
    [DataRow("これは長い文です。続きます。", 10, "これは長い\n文です。続\nきます。", DisplayName = "Anywhere")]
    [DataRow("あいうえお。かき", 10, "あいうえ\nお。かき", DisplayName = "Not before a full stop")]
    [DataRow("あいうえ「お」", 10, "あいうえ\n「お」", DisplayName = "Not after an opening bracket")]
    [DataRow("あいうえ(お)", 10, "あいうえ\n(お)", DisplayName = "Nor after a narrow one")]
    [DataRow("あいうサーバー", 8, "あいう\nサーバー", DisplayName = "Not before a long vowel mark")]
    [DataRow("ﾊﾝｶｸｶﾞﾅﾀﾞ", 5, "ﾊﾝｶｸ\nｶﾞﾅﾀﾞ", DisplayName = "Not between half-width kana and its mark")]
    [DataRow("the quick brown fox", 9, "the quick\nbrown fox", DisplayName = "Latin text at spaces")]
    [DataRow("日本語text日本語", 8, "日本語\ntext日本\n語", DisplayName = "Not inside a Latin word")]
    [DataRow("𠮟𠮟𠮟👨‍👩‍👧👨‍👩‍👧", 4, "𠮟𠮟\n𠮟👨‍👩‍👧\n👨‍👩‍👧", DisplayName = "Not inside a character")]
    [DataRow("abcdefghij", 4, "abcd\nefgh\nij", DisplayName = "A word that does not fit")]
    [DataRow("- あいうえおか\n- > あいうえ", 10, "• あいうえ\n  おか\n• │ あいう\n  │ え", DisplayName = "Under its own start")]
    [DataRow("# あいうえおか\n\n```\nlong code stays\n```", 10, "# あいうえ\nおか\n\nlong code stays", DisplayName = "Code does not wrap")]
    public void Wraps(string text, int width, string expected) => Assert.AreEqual(expected, Rows(text, width));

    [TestMethod]
    [DataRow(1)]
    [DataRow(0)]
    [DataRow(-5)]
    public void No_width_is_too_small(int width) => Assert.AreEqual("a\nb\n\n• c\n  d", Rows("ab\n\n- cd", width));

    [TestMethod]
    public void A_style_goes_on_in_the_next_row()
    {
        var rows = MarkdownLayout.Render("- あい**うえおか**き", 8);
        Assert.AreEqual("• あいう\n  えおか\n  き", string.Join('\n', rows.Select(row => row.Text)));
        CollectionAssert.AreEqual(new[] { "う", "えおか", "" }, rows.Select(row => Styled(row, TextStyle.Bold)).ToArray());
    }

    [TestMethod]
    [DataRow("a **b *c* d** e", TextStyle.Bold, "b c d")]
    [DataRow("a **b *c* d** e", TextStyle.Italic, "c")]
    [DataRow("a ~~b\nc~~ d", TextStyle.Strikethrough, "b c")]
    [DataRow("# a *b*", TextStyle.Bold, "# a b")]
    [DataRow("a [b](c) d", TextStyle.Underline, "b")]
    public void Styles_cover_their_text(string text, TextStyle style, string expected)
        => Assert.AreEqual(expected, Styled(MarkdownLayout.Render(text, 40).Single(), style));

    static string Styled(MarkdownRow row, TextStyle style) => string.Concat(row.Spans.Where(span => span.Style.TextStyle.HasFlag(style)).Select(span => row.Text[span.Start..span.End]));

    [TestMethod]
    public void Rows_know_their_source_and_the_code_that_they_show()
    {
        var rows = MarkdownLayout.Render("---\nt: 1\n---\n# a\n\nb\nccc ddd\n\n```\ne\n```\n|f|\n|-|\n|g|\n\n> ```cs title\n> h\n> i\n> ```", 5);
        CollectionAssert.AreEqual(new[] { "t: 1:1:yaml 0.0", ":1:", "# a:3:", ":3:", "b ccc:5:", "ddd:6:", ":6:", "e:9:", ":9:", "f:11:", "─:11:", "g:13:", ":13:", "│ h:16:cs 1.0", "│ i:17:cs 1.1" },
            rows.Select(row => $"{row.Text}:{row.Source}:{(row.Code is var (language, block, line, _) ? $"{language} {block}.{line}" : "")}").ToArray());
    }

    [TestMethod]
    public void Any_text_becomes_whole_rows_with_spans_in_order()
    {
        string[] pieces = ["a", "日本", "ﾊﾞ", "👍", " ", "  ", "\t", "\n", "\n\n", "\r\n", "# ", "- ", "1. ", "> ", "*", "**", "~~", "`", "```", "[", "](b)", "![", "|", "\n|-|-|\n", "---\n", "<b>", "<!--", "&#10;", "\\", "http://a.b", "[x] ", "=", "\0", "\u2028", "\uD800"];
        for (var seed = 0; seed < 3000; seed++)
        {
            var random = new Random(seed);
            var text = string.Concat(random.GetItems(pieces, random.Next(40)));
            var lines = text.Split('\n').Length;
            foreach (var row in MarkdownLayout.Render(text, random.Next(30)))
            {
                Assert.AreEqual(-1, row.Text.AsSpan().IndexOfAny('\n', '\r'), $"Seed {seed}: a row holds a line break");
                Assert.IsInRange(0, lines - 1, row.Source, $"Seed {seed}: the source is no line of the text");
                var end = 0;
                foreach (var span in row.Spans)
                {
                    Assert.IsTrue(end <= span.Start && span.Start < span.End && span.End <= row.Text.Length, $"Seed {seed}: {span} in \"{row.Text}\"");
                    end = span.End;
                }
            }
        }
    }

    [TestMethod]
    [DataRow("a\n\n[b] c", 2)]
    [DataRow("a\n\nb\n===", 2)]
    [DataRow("a\n\nb\nc\n---", 2)]
    public void The_last_block_knows_where_it_starts(string text, int line) => Assert.AreEqual(line, MarkdownLayout.Render(text, 1)[2].Source);

    [TestMethod]
    [DataRow(">", "a")]
    [DataRow("- ", "a")]
    [DataRow("*a ", "a*")]
    [DataRow("![", "](x)")]
    [DataRow("**", "**")]
    [DataRow("[", "]")]
    public void Deep_nesting_is_shown_as_it_is(string open, string close)
    {
        foreach (var depth in new[] { 50, 1000, 20000 })
        {
            var text = string.Concat(Enumerable.Repeat(open, depth)) + "end" + string.Concat(Enumerable.Repeat(close, depth));
            // The pool threads that render have a stack of 1.5 MB.
            IReadOnlyList<MarkdownRow> rows = [];
            var thread = new Thread(() => rows = MarkdownLayout.Render(text, 80), 1536 * 1024);
            thread.Start();
            thread.Join();
            Assert.Contains("end", string.Concat(rows.Select(row => row.Text.Trim())));
        }
    }
}
