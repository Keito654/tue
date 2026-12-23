using CsTtt.Search;
using CsTtt.Text;

namespace CsTtt.Tests.Search;

[TestClass]
public class TextQueryTests
{
    static string ReplaceAll(string pattern, string template, string text, bool regex = true)
    {
        var buffer = new TextBuffer(text);
        new TextQuery(pattern, IsRegex: regex).Compile().Matcher!.ReplaceAll(buffer, template);
        return buffer.GetText();
    }

    [TestMethod]
    [DataRow("^.", "x", "𠮟る", "xる")]
    [DataRow(".", "x", "👍𠮟a", "xxx")]
    [DataRow("(.)る", "$1$1", "𠮟る", "𠮟𠮟")]
    [DataRow("[^る]+", "x", "𠮟𠮟るa", "xるx")]
    [DataRow("[𠮟👍]", "x", "𠮟👎👍", "x👎x")]
    [DataRow("[𠀀-𪛖]", "x", "𠮟👍叱", "x👍叱")]
    [DataRow("(?<name>𠮟)", "${name}!", "a𠮟", "a𠮟!")]
    [DataRow(@"(\d)(x)?", "$1a$2$$$3", "1", "1a$$3")]
    [DataRow(@"foo(?<n>\d)", "${n}$1a", "foo1", "11a")]
    public void A_character_of_two_units_counts_as_one(string pattern, string template, string text, string expected)
        => Assert.AreEqual(expected, ReplaceAll(pattern, template, text));

    [TestMethod]
    public void A_dollar_means_itself_unless_the_query_is_a_regular_expression()
        => Assert.AreEqual("$1$$", ReplaceAll("a", "$1$$", "a", regex: false));

    [TestMethod]
    public void A_search_that_takes_too_long_is_given_up_and_changes_nothing()
    {
        var buffer = new TextBuffer("a\n" + new string('a', 60) + "!");
        var matcher = new TextQuery("(a+)+$", IsRegex: true).Compile().Matcher!;
        Assert.IsNull(matcher.FindAll(buffer.Lines));
        Assert.IsNull(matcher.ReplaceAll(buffer, "x"));
        Assert.AreEqual("a", buffer[0]);
    }

    [TestMethod]
    [DataRow("〜", "10～20〜30", 2)]
    [DataRow("～", "10～20〜30", 2)]
    [DataRow("−", "－", 1)]
    public void In_Shift_JIS_the_two_forms_of_a_character_are_the_same(string pattern, string text, int count)
    {
        var query = new TextQuery(pattern);
        Assert.HasCount(count, query.Compile(TextEncoding.ShiftJis).Matcher!.FindAll([text])!);
        Assert.IsLessThanOrEqualTo(1, query.Compile().Matcher!.FindAll([text])!.Count);
    }
}
