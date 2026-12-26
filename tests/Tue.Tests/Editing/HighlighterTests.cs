using Tue.Editing;
using Tue.Text;
using XenoAtom.Terminal.UI;

namespace Tue.Tests.Editing;

[TestClass]
public class HighlighterTests
{
    static async Task<Highlighter> Load(TextBuffer buffer, string name = "a.cs")
    {
        var highlighter = new Highlighter(buffer);
        await highlighter.LoadAsync(name, action => action(), () => { });
        return highlighter;
    }

    static string Colors(Highlighter highlighter, TextBuffer buffer)
        => string.Join('\n', Enumerable.Range(0, buffer.LineCount).Select(i => string.Join(' ', highlighter.SpansOf(i).ToArray().Select(s => $"{s.Start}-{s.End}:{(s.Style.TryGetForeground(out var color) ? color : null)} {s.Style.TextStyle}"))));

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

    [TestMethod]
    public async Task A_line_that_takes_long_leaves_the_lines_below_it_their_colors()
    {
        const string end = "/* 説明\n続き */ int x = 1;";
        // Every "<" that stays open makes the grammar look through the rest of the line again.
        var (slow, quick) = (new TextBuffer(string.Concat(Enumerable.Repeat("a::b<", 700)) + end), new TextBuffer("a::b<" + end));
        Assert.AreEqual(Colors(await Load(quick, "a.cpp"), quick).Split('\n')[1], Colors(await Load(slow, "a.cpp"), slow).Split('\n')[1]);
    }

    static void AssertColoredApart(Highlighter highlighter, TextBuffer buffer, params string[] texts)
    {
        var styles = new Dictionary<Style, string>();
        foreach (var text in texts)
        {
            var line = Enumerable.Range(0, buffer.LineCount).First(i => buffer[i].Contains(text));
            var start = buffer[line].IndexOf(text);
            var spans = highlighter.SpansOf(line).ToArray().Where(s => s.Start <= start && s.End >= start + text.Length).ToArray();
            Assert.HasCount(1, spans, $"{text} has no color of its own");
            Assert.IsTrue(styles.TryAdd(spans[0].Style, text), $"{text} looks like {styles.GetValueOrDefault(spans[0].Style)}");
        }
    }

    [TestMethod]
    [DataRow("a.xml")]
    [DataRow("a.csproj")]
    [DataRow("a.slnx")]
    [DataRow("a.runsettings")]
    [DataRow("web.config")]
    [DataRow("App.Config")]
    public async Task Xml_files_of_dotnet_are_colored(string name)
    {
        var buffer = new TextBuffer("<configuration>\n  <add key=\"mode\" />\n</configuration>");
        var highlighter = await Load(buffer, name);
        Assert.AreEqual("XML", highlighter.LanguageName);
        AssertColoredApart(highlighter, buffer, "add", "key", "mode");
    }

    [TestMethod]
    public async Task Solution_files_are_colored()
    {
        var buffer = new TextBuffer("""
            # Visual Studio Version 17
            VisualStudioVersion = 17.0.31903.59
            Project("{FAE04EC0}") = "App", "App\App.csproj", "{8A1B}"
            EndProject
            Global
            	GlobalSection(SolutionConfigurationPlatforms) = preSolution
            		Debug|Any CPU = Debug|Any CPU
            		HideSolutionNode = FALSE
            	EndGlobalSection
            EndGlobal
            """);
        var highlighter = await Load(buffer, "a.sln");
        Assert.AreEqual("Solution", highlighter.LanguageName);
        foreach (var keyword in (string[])["Project", "EndProject", "Global", "GlobalSection", "EndGlobalSection"])
            AssertColoredApart(highlighter, buffer, keyword, "# Visual Studio Version 17", "17.0.31903.59", "\"App\"", "SolutionConfigurationPlatforms", "Debug|Any CPU", "FALSE");
    }

    [TestMethod]
    [DataRow("config", "Plain Text")]
    [DataRow(".config", "Plain Text")]
    [DataRow("vite.config.js", "JavaScript")]
    public async Task Names_that_only_mention_config_are_not_xml(string name, string language)
        => Assert.AreEqual(language, (await Load(new TextBuffer(""), name)).LanguageName);
}
