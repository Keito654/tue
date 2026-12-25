using TextMateSharp.Grammars;
using Tue.Text;

namespace Tue.Tests.Text;

[TestClass]
public class CommentsTests
{
    static readonly BlockComment Css = new("/*", "*/"), Html = new("<!--", "-->"), Quotes = new("'''", "'''");

    static void CheckToggle(string before, string after, BlockComment tokens) => LineEditsTests.Check(before, after, (b, s) => BlockCommentEdits.Toggle(b, s, tokens));
    static void CheckLines(string before, string after, BlockComment tokens, CommentChange change) => LineEditsTests.Check(before, after, (b, s) => BlockCommentEdits.CommentLines(b, s, tokens, change));

    [TestMethod]
    public void Tokens_are_those_of_VS_Code()
    {
        var compared = new List<string>();
        foreach (var language in new RegistryOptions(ThemeName.DarkPlus).GetAvailableLanguages())
        {
            if (language.Configuration?.Comments is not { } comments) continue;
            BlockComment? block = comments.BlockComment is [var open, var close] ? new(open, close) : null;
            if (block is { Close: " " }) continue;
            foreach (var extension in language.Extensions ?? [])
            {
                var ours = CommentSyntax.Of("a" + extension);
                if (ours.Line != comments.LineComment) continue;
                Assert.AreEqual(block, ours.Block, extension);
                compared.Add(extension);
            }
        }
        foreach (var extension in (string[])[".cs", ".css", ".html", ".xml", ".csproj", ".xaml", ".md", ".cshtml", ".json", ".jsonc", ".ts", ".py", ".rb", ".sh", ".yml", ".ps1", ".sql", ".lua", ".fs", ".vb"])
            Assert.Contains(extension, compared);
    }

    [TestMethod]
    [DataRow("App.config", null, "<!--")]
    [DataRow("a.runsettings", null, "<!--")]
    [DataRow("a.slnx", null, "<!--")]
    [DataRow("a.resx", null, "<!--")]
    [DataRow("a.plist", null, "<!--")]
    [DataRow("a.vue", null, "<!--")]
    [DataRow("A.CSS", null, "/*")]
    [DataRow("a.unknown", "//", "/*")]
    [DataRow("src/Dockerfile", "#", null)]
    [DataRow(".gitignore", "#", null)]
    [DataRow("a.txt", null, null)]
    [DataRow("LICENSE", null, null)]
    [DataRow(null, null, null)]
    public void Tokens_of_other_files(string? path, string? line, string? open)
    {
        var syntax = CommentSyntax.Of(path);
        Assert.AreEqual((line, open), (syntax.Line, syntax.Block?.Open));
    }

    [TestMethod]
    [DataRow("a|b", "a/* | */b")]
    [DataRow("日 ^本 語| a", "日 /* ^本 語| */ a")]
    [DataRow("|a^", "/* |a^ */")]
    [DataRow("  ^a\n\n  b|\nc", "  /* ^a\n\n  b| */\nc")]
    [DataRow("^a\n/* b */\nc|", "/* ^a\n/* b */\nc| */")]
    public void The_block_toggle_adds_a_comment_and_removes_it_again(string without, string with)
    {
        CheckToggle(without, with, Css);
        CheckToggle(with, without, Css);
    }

    [TestMethod]
    [DataRow("^/* a */|", "^a|")]
    [DataRow("/*a|*/", "a|")]
    [DataRow("/*  a|  */", " a| ")]
    [DataRow("a /|* b *^/ c", "a |b^ c")]
    [DataRow("a/* |*/b", "a|b")]
    [DataRow("/*/| a */", "/| a")]
    [DataRow("/* a| b| */", "a| b|")]
    [DataRow("/* ^a| */ /* ^b| */ /* ^c| */", "^a| ^b| ^c|")]
    [DataRow("^one| ^two| /* ^three| */", "/* ^one| */ /* ^two| */ ^three|")]
    public void The_block_toggle_removes_the_comment_around_the_selection(string before, string after) => CheckToggle(before, after, Css);

    [TestMethod]
    [DataRow("/* a */ b|   /* c */", "/* a */ b/* | */   /* c */")]
    [DataRow("^/* a */\n/* b */|", "/* ^/* a */\n/* b */| */")]
    [DataRow("/*/|", "/*//* | */")]
    public void The_block_toggle_never_takes_the_tokens_of_two_comments(string before, string after) => CheckToggle(before, after, Css);

    [TestMethod]
    [DataRow("a = |", "a = ''' | '''")]
    [DataRow("^a\nb|", "''' ^a\nb| '''")]
    [DataRow("^'''a'''\nb|", "''' ^'''a'''\nb| '''")]
    [DataRow("'''a''' + ^b| + '''c'''", "'''a''' + ''' ^b| ''' + '''c'''")]
    public void A_comment_with_the_same_token_at_both_ends_is_added_and_removed_again(string without, string with)
    {
        CheckToggle(without, with, Quotes);
        CheckToggle(with, without, Quotes);
    }

    [TestMethod]
    [DataRow("a = '''b|'''", "a = b|")]
    [DataRow("|'''a'''", "|a")]
    [DataRow("^'''a\nb'''|", "^a\nb|")]
    public void A_comment_with_the_same_token_at_both_ends_is_removed(string before, string after) => CheckToggle(before, after, Quotes);

    [TestMethod]
    [DataRow("  <p>a|</p>", "  <!-- <p>a|</p> -->")]
    [DataRow("| a", "| <!-- a -->")]
    [DataRow("  ^<p>\n    a|\n  </p>", "  <!-- ^<p>\n    a| -->\n  </p>")]
    [DataRow("|a\nb\n^c", "<!-- |a\nb -->\n^c")]
    [DataRow("  |", "  <!-- | -->")]
    public void Whole_lines_are_put_in_one_comment_and_taken_out_again(string without, string with)
    {
        foreach (var change in (CommentChange[])[CommentChange.Toggle, CommentChange.Add]) CheckLines(without, with, Html, change);
        foreach (var change in (CommentChange[])[CommentChange.Toggle, CommentChange.Remove]) CheckLines(with, without, Html, change);
        CheckLines(without, without, Html, CommentChange.Remove);
        CheckLines(with, with, Html, CommentChange.Add);
    }

    [TestMethod]
    [DataRow("a /* b */ c|", "a b c|")]
    [DataRow("/* a */ b|   /* c */", "a b|   /* c */")]
    [DataRow("^/* a */ b /* c */|", "/* ^/* a */ b /* c */| */")]
    [DataRow("^/* a */ b /* c */\n|", "/* ^/* a */ b /* c */ */\n|")]
    [DataRow("^/* a */\nb|", "^a\nb|")]
    [DataRow("^a\n/* b */|", "^a\nb|")]
    [DataRow("^ \na|", "/* ^ \na| */")]
    [DataRow("/*/|", "/* /*/| */")]
    [DataRow("a|\n/* b */|\nc", "/* a| */\nb|\nc")]
    [DataRow("a|b|", "/* a|b| */")]
    public void Whole_lines_toggle_the_comment_they_have(string before, string after) => CheckLines(before, after, Css, CommentChange.Toggle);
}
