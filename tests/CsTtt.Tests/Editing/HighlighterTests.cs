using CsTtt.Editing;
using CsTtt.Text;

namespace CsTtt.Tests.Editing;

[TestClass]
public class HighlighterTests
{
    static async Task<Highlighter> Load(TextBuffer buffer)
    {
        var highlighter = new Highlighter(buffer);
        await highlighter.LoadAsync("a.cs", action => action(), () => { });
        return highlighter;
    }

    static string Colors(Highlighter highlighter, TextBuffer buffer)
        => string.Join('\n', Enumerable.Range(0, buffer.LineCount).Select(i => string.Join(' ', highlighter.SpansOf(i).ToArray().Select(s => $"{s.Start}-{s.End}:{s.Style}"))));

    [TestMethod]
    public async Task Colors_after_any_edits_equal_those_of_a_fresh_file()
    {
        var random = new Random(4);
        string[] pieces = ["/*", "*/", "\"", "\n", "int 数 = 1;", "// メモ", "}", "{\n"];
        for (var round = 0; round < 25; round++)
        {
            var buffer = new TextBuffer("class A\n{\n    /* 説明\n    */\n    string s = \"文字\";\n    int x;\n}\n// end");
            var edited = await Load(buffer);
            for (var i = 0; i < 12; i++)
            {
                if (random.Next(2) == 0) edited.Advance(TimeSpan.FromMilliseconds(random.Next(2)));
                if (random.Next(3) == 0) { buffer.Undo(); continue; }
                var line = random.Next(buffer.LineCount);
                buffer.Replace(TextSpan.At(new(line, random.Next(buffer[line].Length + 1))), pieces[random.Next(pieces.Length)]);
            }
            while (edited.Advance(TimeSpan.FromSeconds(1))) { }
            var fresh = new TextBuffer([.. buffer.Lines]);
            Assert.AreEqual(Colors(await Load(fresh), fresh), Colors(edited, buffer), buffer.GetText());
        }
    }
}
