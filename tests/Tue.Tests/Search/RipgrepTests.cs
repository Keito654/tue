using Tue.Search;
using Tue.Text;

namespace Tue.Tests.Search;

[TestClass]
public class RipgrepTests
{
    string _folder = "";

    [TestInitialize] public void Create() => _folder = Directory.CreateTempSubdirectory("tue-").FullName;
    [TestCleanup] public void Delete() => Directory.Delete(_folder, true);

    void Write(string path, string text)
    {
        path = Path.Combine(_folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    async Task<List<FileMatches>> Search(string text, bool matchCase = false, bool regex = false, bool wholeWord = false, string include = "", string exclude = "")
    {
        var found = new List<FileMatches>();
        await foreach (var file in Ripgrep.SearchAsync(_folder, new(new(text, matchCase, regex, wholeWord), include, exclude), new Dictionary<string, (string, TextEncoding)>(), CancellationToken.None)) found.Add(file);
        return [.. found.OrderBy(f => f.Path, StringComparer.Ordinal)];
    }

    async Task<string[]> FilesWith(string text, string include = "", string exclude = "")
        => [.. (await Search(text, include: include, exclude: exclude)).Select(f => Path.GetRelativePath(_folder, f.Path).Replace('\\', '/'))];

    [TestMethod]
    [DataRow("日本語 foo が foo", "foo", new[] { 4, 7, 10, 13 })]
    [DataRow("𠮟る👍ﾊﾞ猫", "猫", new[] { 7, 8 })]
    [DataRow("\t\"\\ 猫\u0001猫", "猫", new[] { 4, 5, 6, 7 })]
    public async Task Positions_count_characters_the_way_the_editor_does(string line, string text, int[] expected)
    {
        Write("a.txt", $"first\r\n{line}\r\n");
        var matches = (await Search(text)).Single().Matches;
        CollectionAssert.AreEqual(expected, matches.SelectMany(m => new[] { m.Start, m.End }).ToArray());
        foreach (var match in matches)
        {
            Assert.AreEqual(1, match.Line);
            Assert.AreEqual(text, line[match.Start..match.End]);
            Assert.AreEqual(text, match.Preview[match.PreviewStart..match.PreviewEnd]);
        }
    }

    [TestMethod]
    [DynamicData(nameof(TextQueryTests.WholeWords), typeof(TextQueryTests))]
    public async Task Whole_words_are_the_same_as_in_the_editor(string pattern, string text, bool isRegex, int[] expected)
    {
        Write("a.txt", text);
        CollectionAssert.AreEqual(expected, (await Search(pattern, regex: isRegex, wholeWord: true)).Single().Matches.Select(match => match.Start).ToArray());
    }

    [TestMethod]
    public async Task A_byte_order_mark_does_not_move_the_match()
    {
        File.WriteAllText(Path.Combine(_folder, "a.txt"), "猫と犬", new System.Text.UTF8Encoding(true));
        Assert.AreEqual(2, (await Search("犬")).Single().Matches[0].Start);
    }

    [TestMethod]
    public async Task Globs_choose_the_files_to_search()
    {
        foreach (var path in new[] { "a.cs", "a.js", "src/b.cs", "src/b.min.js", "資料/c.md", ".git/config", "skip/d.cs" }) Write(path, "x");
        Write(".ignore", "skip/\n");
        CollectionAssert.AreEqual(new[] { "a.cs", "src/b.cs" }, await FilesWith("x", include: "*.cs"));
        CollectionAssert.AreEqual(new[] { "src/b.cs", "src/b.min.js", "資料/c.md" }, await FilesWith("x", include: "src/**, 資料/**"));
        CollectionAssert.AreEqual(new[] { "a.cs", "a.js", "src/b.cs", "資料/c.md" }, await FilesWith("x", exclude: "*.min.js"));
        CollectionAssert.AreEqual(new[] { "a.js" }, await FilesWith("x", include: "*.{js,ts}", exclude: "*.min.js"));
    }

    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows)]
    public async Task Backslash_globs_match_the_same_files_as_forward_slash_globs()
    {
        foreach (var path in new[] { "a.cs", "src/b.cs", "src/b.min.js", "src/sub/c.cs", "資料/d.md" }) Write(path, "x");
        CollectionAssert.AreEqual(new[] { "src/b.cs", "src/b.min.js", "src/sub/c.cs" }, await FilesWith("x", include: @"src\**"));
        CollectionAssert.AreEqual(await FilesWith("x", include: "src/**"), await FilesWith("x", include: @"src\**"));
        CollectionAssert.AreEqual(new[] { "src/b.cs", "src/sub/c.cs", "資料/d.md" }, await FilesWith("x", include: @"src\**, 資料\**", exclude: "*.min.js"));
        CollectionAssert.AreEqual(new[] { "a.cs", "src/b.cs", "src/b.min.js", "資料/d.md" }, await FilesWith("x", exclude: @"src\sub\**"));
    }

    [TestMethod]
    public async Task Shift_JIS_files_are_searched()
    {
        File.WriteAllBytes(Path.Combine(_folder, "sjis.txt"), TestApp.Sjis("見出し\r\n日本語 foo 能力\r\n"));
        Write("utf8.txt", "日本語 foo\n");
        CollectionAssert.AreEqual(new[] { "sjis.txt", "utf8.txt" }, await FilesWith("日本語"));
        var match = (await Search("能力")).Single();
        Assert.AreEqual("sjis.txt", Path.GetRelativePath(_folder, match.Path).Replace('\\', '/'));
        Assert.AreEqual((1, 8, 10), (match.Matches[0].Line, match.Matches[0].Start, match.Matches[0].End));
    }

    [TestMethod]
    public async Task Text_is_literal_unless_it_is_a_regular_expression()
    {
        Write("a.txt", "a.b axb A.B\n-v\n");
        Assert.HasCount(2, (await Search("a.b"))[0].Matches);
        Assert.HasCount(1, (await Search("a.b", matchCase: true))[0].Matches);
        Assert.HasCount(3, (await Search("a.b", regex: true))[0].Matches);
        Assert.HasCount(1, (await Search("-v"))[0].Matches);
        await Assert.ThrowsExactlyAsync<IOException>(() => Search("(", regex: true));
    }

    [TestMethod]
    public async Task One_huge_line_costs_no_more_than_its_matches()
    {
        Write("min.js", string.Concat(Enumerable.Repeat("x猫", 1_000_000)) + "needle" + new string('y', 100_000));
        var match = (await Search("needle")).Single().Matches.Single();
        Assert.AreEqual(2_000_000, match.Start);
        Assert.IsLessThan(500, match.Preview.Length);
        Assert.IsTrue((await Search("猫")).Single().IsCut);
        Write("min.js", new string('a', 5000));
        Assert.HasCount(1000, (await Search("a")).Single().Matches);
    }

    [TestMethod]
    [DataRow(@"(\w+)=(\w+)", true, "$2 is $1", "a=1 b=2", "1 is a 2 is b")]
    [DataRow(@"(?P<k>\w)=", true, "${k}_", "a=1", "a_1")]
    [DataRow(@"(猫)", true, "$1$1", "猫と猫", "猫猫と猫猫")]
    [DataRow(@"\s+$", true, "", "text   ", "text")]
    [DataRow(@"^", true, "> ", "text", "> text")]
    [DataRow(@"x*", true, "-", "axb", "-a-b-")]
    [DataRow("(a)", false, "$1", "f(a)", "f$1")]
    [DataRow("$$", false, "$", "a$$b", "a$b")]
    public async Task Replacing(string text, bool regex, string template, string line, string expected)
    {
        List<string> lines = ["", line, ""];
        var edits = Ripgrep.Edits(lines, (await Ripgrep.ReplacementsAsync(new(text, true, regex), template, lines, TextEncoding.Utf8)).Where(r => r.Match.Line == 1).ToList());
        foreach (var edit in edits) lines[edit.Line] = lines[edit.Line][..edit.Start] + edit.Text + lines[edit.Line][edit.End..];
        Assert.AreEqual(expected, lines[1]);
    }

    [TestMethod]
    public async Task A_folder_that_cannot_be_read_does_not_hide_other_files()
    {
        if (OperatingSystem.IsWindows()) return;
        Write("a.txt", "日本語\n");
        File.WriteAllBytes(Path.Combine(_folder, "b.txt"), TestApp.Sjis("日本語\n"));
        Write("locked/c.txt", "日本語\n");
        var locked = Path.Combine(_folder, "locked");
        File.SetUnixFileMode(locked, UnixFileMode.None);
        var found = new List<string>();
        try
        {
            if (Environment.UserName == "root") Assert.Inconclusive("root can read every folder.");
            var error = await Assert.ThrowsExactlyAsync<IOException>(async () =>
            {
                await foreach (var file in Ripgrep.SearchAsync(_folder, new(new("日本語")), new Dictionary<string, (string, TextEncoding)>())) found.Add(Path.GetFileName(file.Path));
            });
            Assert.AreEqual(Ripgrep.Unreadable, error.Message);
        }
        finally { File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        CollectionAssert.AreEquivalent(new[] { "a.txt", "b.txt" }, found);
    }

    [TestMethod]
    [DataRow(@"foo(\d)", "$HOME/bar$1", "$HOME/bar1")]
    [DataRow(@"foo(\d)", "${name}$2 US$10 $$1 $", "${name}$2 US$10 $1 $")]
    [DataRow(@"foo(\d)", "$1a${1}", "1a1")]
    public async Task Only_references_to_groups_are_replaced_as_in_the_find_bar(string pattern, string template, string expected)
    {
        var query = new TextQuery(pattern, true, true);
        var buffer = new TextBuffer("foo1");
        query.Compile().Matcher!.ReplaceAll(buffer, template);
        Assert.AreEqual(expected, buffer[0]);
        Assert.AreEqual(expected, (await Ripgrep.ReplacementsAsync(query, template, ["foo1"], TextEncoding.Utf8))[0].Text);
    }

    [TestMethod]
    [DataRow(@"foo(?P<n>\d)", "${n}-$1-$HOME", "1-1-$HOME")]
    [DataRow(@"foo(\d)\pL*", "$1-$HOME", "1-$HOME")]
    public async Task References_work_in_patterns_that_only_ripgrep_knows(string pattern, string template, string expected)
        => Assert.AreEqual(expected, (await Ripgrep.ReplacementsAsync(new(pattern, true, true), template, ["foo1"], TextEncoding.Utf8))[0].Text);
}
