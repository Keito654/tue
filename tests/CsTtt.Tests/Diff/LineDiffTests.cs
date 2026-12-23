using CsTtt.Diff;

namespace CsTtt.Tests.Diff;

[TestClass]
public class LineDiffTests
{
    [TestMethod]
    public void Reports_changed_added_and_removed_lines()
    {
        CollectionAssert.AreEqual(new[] { new Hunk(1, 1, 1, 1) }, LineDiff.Compute(["a", "b", "c"], ["a", "x", "c"]));
        CollectionAssert.AreEqual(new[] { new Hunk(1, 0, 1, 2) }, LineDiff.Compute(["a", "c"], ["a", "x", "y", "c"]));
        CollectionAssert.AreEqual(new[] { new Hunk(0, 2, 0, 0) }, LineDiff.Compute(["a", "b", "c"], ["c"]));
        Assert.IsEmpty(LineDiff.Compute(["a"], ["a"]));
    }

    [TestMethod]
    public void Applying_the_hunks_always_gives_the_new_text()
    {
        var random = new Random(7);
        for (var round = 0; round < 3000; round++)
        {
            string[] Lines() => [.. Enumerable.Range(0, random.Next(0, 40)).Select(_ => random.Next(0, round % 30 + 2).ToString())];
            var (old, @new) = (Lines(), Lines());
            var rebuilt = new List<string>();
            var at = 0;
            foreach (var hunk in LineDiff.Compute(old, @new))
            {
                Assert.IsTrue(hunk.OldStart > at || at == 0, "Hunks must be separated by a common line.");
                rebuilt.AddRange(old[at..hunk.OldStart]);
                Assert.HasCount(hunk.NewStart, rebuilt);
                rebuilt.AddRange(@new[hunk.NewStart..hunk.NewEnd]);
                at = hunk.OldEnd;
            }
            rebuilt.AddRange(old[at..]);
            CollectionAssert.AreEqual(@new, rebuilt);
        }
    }

    [TestMethod]
    [Timeout(5000, CooperativeCancellation = false)]
    public void Large_unrelated_texts_do_not_stall()
        => Assert.IsNotEmpty(LineDiff.Compute([.. Enumerable.Range(0, 50_000).Select(i => $"{i % 50}")], [.. Enumerable.Range(0, 50_000).Select(i => $"{i % 37}")]));
}
