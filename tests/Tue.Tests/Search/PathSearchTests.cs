using Tue.Search;

namespace Tue.Tests.Search;

[TestClass]
public class PathSearchTests
{
    static string Found(string query, params string[] paths) => string.Join(' ', PathSearch.Find(paths, query, 10).Select(at => paths[at]));

    [TestMethod]
    [DataRow("core", "src/completion_resolve.cs src/core/x.cs src/core.cs src/score.cs", "src/core.cs src/score.cs src/core/x.cs src/completion_resolve.cs")]
    [DataRow("read", "a/thread.md a/readable.md a/read.md b/my-read.md", "a/read.md a/readable.md b/my-read.md a/thread.md")]
    [DataRow("wbc", "src/wb/other.txt src/wabaco.cs src/webcam.cs src/WorkBenchCommands.cs", "src/WorkBenchCommands.cs src/webcam.cs src/wabaco.cs")]
    [DataRow("APP main", "app/main.cs main/other.cs lib/main.cs main/app.cs", "app/main.cs main/app.cs")]
    [DataRow("src/a", "src/a.cs lib/src/a.cs lib/a.cs", "src/a.cs lib/src/a.cs")]
    [DataRow("日本", "日本語.md docs/日本/a.md 本日.md", "日本語.md docs/日本/a.md")]
    [DataRow("a", "x/long/a.cs x/a.cs", "x/a.cs x/long/a.cs")]
    [DataRow("zz", "a.cs", "")]
    public void The_name_counts_more_than_the_folder_and_a_row_of_characters_more_than_scattered_ones(string query, string paths, string expected) => Assert.AreEqual(expected, Found(query, paths.Split(' ')));

    [TestMethod]
    public void Files_that_were_used_lately_win_over_others_that_match_as_well()
    {
        string[] paths = ["z/long/a.cs", "b/a.cs", "a/a.cs", "a/ab.cs"];
        Assert.AreSequenceEqual([0, 1, 2, 3], PathSearch.Find(paths, "a.c", 10, recent: 2));
        Assert.AreSequenceEqual([0, 1], PathSearch.Find(paths, " ", 2));
        Assert.AreSequenceEqual([0], PathSearch.Find(paths, "a.c", 1, recent: 1));
    }
}
