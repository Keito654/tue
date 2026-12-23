using CsTtt.Diff;
using CsTtt.Text;

namespace CsTtt.Tests.Diff;

[TestClass]
public class DiffLayoutTests
{
    static string[] Numbers(int count) => [.. Enumerable.Range(0, count).Select(i => $"{i}")];

    [TestMethod]
    public void Edits_keep_the_diff_exact()
    {
        var random = new Random(4);
        for (var round = 0; round < 400; round++)
        {
            string Line() => random.Next(0, round % 20 + 2).ToString();
            string[] old = [.. Enumerable.Range(0, random.Next(1, 40)).Select(_ => Line())];
            var buffer = new TextBuffer([.. old]);
            var diff = new LiveDiff(old, buffer, []);
            for (var step = 0; step < 30; step++)
            {
                if (random.Next(5) == 0) buffer.Undo();
                else
                {
                    var from = random.Next(buffer.LineCount);
                    var span = TextSpan.Between(new(from, random.Next(buffer[from].Length + 1)), buffer.Clamp(new(from + random.Next(3), random.Next(2))));
                    buffer.Replace(span, ((string[])["", "\n", Line(), $"{Line()}\n{Line()}", "\n\n"])[random.Next(5)]);
                }
                if (random.Next(3) > 0) continue;
                var (rebuilt, at) = (new List<string>(), 0);
                foreach (var hunk in diff.Hunks)
                {
                    Assert.IsTrue(hunk.OldStart > at || at == 0, "Changes must be separated by a common line.");
                    rebuilt.AddRange(old[at..hunk.OldStart]);
                    Assert.HasCount(hunk.NewStart, rebuilt);
                    rebuilt.AddRange(buffer.Lines.Skip(hunk.NewStart).Take(hunk.NewCount));
                    at = hunk.OldEnd;
                }
                rebuilt.AddRange(old[at..]);
                CollectionAssert.AreEqual(buffer.Lines.ToList(), rebuilt);
            }
        }
    }

    [TestMethod]
    public void Sides_have_equal_rows_and_matching_lines_are_level()
    {
        var random = new Random(5);
        for (var round = 0; round < 1000; round++)
        {
            string[] Lines() => [.. Enumerable.Range(0, random.Next(1, 60)).Select(_ => random.Next(0, 9) < 7 ? "same" : random.Next(5).ToString())];
            var (old, @new) = (Lines(), Lines());
            var hunks = LineDiff.Compute(old, @new);
            (int, int)[] opened = [.. Enumerable.Range(0, random.Next(3)).Select(_ => random.Next(old.Length)).Select(at => (at, at + random.Next(10)))];
            var gaps = DiffLayout.Gaps(hunks, old.Length, opened);
            var (left, right) = DiffLayout.SideBySide(hunks, gaps, old.Length, @new.Length);
            Assert.AreEqual(left.Count, right.Count);
            for (var row = 0; row < left.Count; row++)
            {
                if (RowMap.GapId(left[row]) is { } gap) Assert.AreEqual(gap, RowMap.GapId(right[row]));
                else if (left[row] >= 0 && right[row] >= 0 && !hunks.Exists(h => left[row] >= h.OldStart && left[row] < h.OldEnd)) Assert.AreEqual(old[left[row]], @new[right[row]]);
            }
            var hidden = gaps.Sum(g => g.Count);
            Assert.AreEqual(old.Length - hidden, Enumerable.Range(0, left.Count).Count(row => left[row] >= 0));
            Assert.AreEqual(@new.Length - hidden, Enumerable.Range(0, right.Count).Count(row => right[row] >= 0));
        }
    }

    [TestMethod]
    public void Unchanged_lines_far_from_a_change_become_one_row()
    {
        var old = Numbers(20);
        string[] @new = [.. old[..10], "x", .. old[11..]];
        var gaps = DiffLayout.Gaps(LineDiff.Compute(old, @new), 20, []);
        CollectionAssert.AreEqual(new[] { new DiffGap(0, 0, 7), new DiffGap(14, 14, 6) }, gaps);
        CollectionAssert.AreEqual(new[] { new DiffGap(14, 14, 6) }, DiffLayout.Gaps(LineDiff.Compute(old, @new), 20, [(0, 7)]));
        Assert.HasCount(1, DiffLayout.Gaps([], 20, []));
    }

    [TestMethod]
    public void Unified_rows_put_removed_lines_above_added_ones()
    {
        var rows = DiffLayout.Unified([new(1, 2, 1, 1)], [], 4, 3);
        CollectionAssert.AreEqual(new[] { 0, RowMap.Removed(1), RowMap.Removed(2), 1, 2 }, Enumerable.Range(0, rows.Count).Select(row => rows[row]).ToArray());
        Assert.AreEqual((1, 2), (RowMap.RemovedLine(rows[1]), RowMap.RemovedLine(rows[2])));
        Assert.IsNull(RowMap.GapId(rows[1]));
    }

    [TestMethod]
    public void Hidden_lines_count_as_their_gap()
    {
        var rows = RowMap.From([0, 1, RowMap.Gap(0), 8, 9], 10);
        Assert.AreEqual((2, 2), (rows.RowOf(2), rows.RowOf(7)));
        Assert.AreEqual(2, rows.NearestLine(2, 1));
        Assert.AreEqual(1, RowMap.From([0, RowMap.Gap(0), 1], 2).NearestLine(1, 1), "A gap that hides nothing is only a label.");
    }
}
