using System.Diagnostics;
using CsTtt.Merge;

namespace CsTtt.Tests.Merge;

[TestClass]
public class ThreeWayMergeTests
{
    static string[] Lines(string text) => text.Split('\n');

    static List<string> Resolve(MergeSession session, Choice choice)
    {
        session.ChooseAll(choice);
        return [.. session.Result.Lines];
    }

    static MergeSession Open(string[] @base, string[] current, string[] incoming) => new(@base, current, incoming, null);

    /// <summary>Changes some places of a text. Few distinct lines make matches ambiguous, many make them certain.</summary>
    public static string[] Edit(string[] text, Random random, int distinct, string name)
    {
        var lines = text.ToList();
        for (var i = random.Next(0, 4); i >= 0; i--)
        {
            var at = random.Next(lines.Count);
            var added = Enumerable.Range(0, random.Next(0, 4)).Select(_ => distinct > 0 ? random.Next(distinct).ToString() : $"{name}{random.Next()}");
            lines.RemoveRange(at, Math.Min(random.Next(0, 4), lines.Count - at));
            lines.InsertRange(at, added);
        }
        return lines.Count == 0 ? [""] : [.. lines];
    }

    public static string[] Text(Random random, int distinct) => [.. Enumerable.Range(0, random.Next(1, 40)).Select(i => distinct > 0 ? random.Next(distinct).ToString() : $"line {i}")];

    [TestMethod]
    public void Changes_of_one_side_are_taken_over_exactly()
    {
        var random = new Random(1);
        for (var round = 0; round < 3000; round++)
        {
            var distinct = round % 3 * 5;
            var @base = Text(random, distinct);
            var changed = Edit(@base, random, distinct, "x");
            foreach (var session in (MergeSession[])[Open(@base, changed, @base), Open(@base, @base, changed), Open(@base, changed, changed)])
            {
                Assert.IsEmpty(session.Blocks);
                CollectionAssert.AreEqual(changed, session.Result.Lines.ToList());
            }
        }
    }

    [TestMethod]
    public void Every_line_of_both_sides_is_accounted_for_in_order()
    {
        var random = new Random(2);
        for (var round = 0; round < 3000; round++)
        {
            var distinct = round % 4 * 4;
            var @base = Text(random, distinct);
            var (current, incoming) = (Edit(@base, random, distinct, "c"), Edit(@base, random, distinct, "i"));
            var (a, b) = (0, 0);
            foreach (var segment in ThreeWayMerge.Compute(@base, current, incoming))
            {
                Assert.AreEqual((a, b), (segment.Current.Start, segment.Incoming.Start));
                var (ours, theirs) = (current[segment.Current.Start..segment.Current.End], incoming[segment.Incoming.Start..segment.Incoming.End]);
                if (segment.Kind == MergeKind.Same) CollectionAssert.AreEqual(ours, theirs);
                else CollectionAssert.AreNotEqual(ours, theirs);
                (a, b) = (segment.Current.End, segment.Incoming.End);
            }
            Assert.AreEqual((current.Length, incoming.Length), (a, b));
        }
    }

    [TestMethod]
    public void Changes_in_different_places_are_combined()
        => CollectionAssert.AreEqual(Lines("A\nb\nc\nd\nE"), Open(Lines("a\nb\nc\nd\ne"), Lines("A\nb\nc\nd\ne"), Lines("a\nb\nc\nd\nE")).Result.Lines.ToList());

    [TestMethod]
    public void Both_adding_a_file_conflicts_only_where_they_differ()
    {
        var session = Open([""], Lines("same\nours\n1\n2\n3\n4\n"), Lines("same\ntheirs\n1\n2\n3\n4\n"));
        Assert.HasCount(1, session.Blocks);
        CollectionAssert.AreEqual(Lines("same\ntheirs\nours\n1\n2\n3\n4\n"), Resolve(session, Choice.IncomingThenCurrent));
    }

    [TestMethod]
    [DataRow("1\nx\nx\nx\n2\n3", "1\nx\nx\n2\n3", "0\n1\nx\nx\n2\n3", "0\n1\nx\nx\n2\n3")]
    [DataRow("{\n}\n\n1\n2", "{\n}\n\n{\n}\n\n1\n2", "{\n}\n\n{\n}\n\n1\n2!", "{\n}\n\n{\n}\n\n1\n2!")]
    public void The_same_edit_among_equal_lines_is_made_once(string @base, string current, string incoming, string expected)
    {
        var session = Open(Lines(@base), Lines(current), Lines(incoming));
        Assert.IsEmpty(session.Blocks);
        CollectionAssert.AreEqual(Lines(expected), session.Result.Lines.ToList());
    }

    [TestMethod]
    public void Agrees_with_git_merge_file()
    {
        var folder = Directory.CreateTempSubdirectory("cs-ttt-merge-").FullName;
        try
        {
            Parallel.For(0, 120, round =>
            {
                var random = new Random(round);
                string[] End(string[] text) => [.. text, ""];
                var text = Text(random, 0);
                var (@base, current, incoming) = (End(text), End(Edit(text, random, 0, "c")), End(Edit(text, random, 0, "i")));
                // Some edits are made on both sides.
                if (round % 3 == 0) (current, incoming) = (End(Edit(current[..^1], new Random(-round), 0, "both")), End(Edit(incoming[..^1], new Random(-round), 0, "both")));
                string[] paths = [.. ((string[])["current", "base", "incoming"]).Select(name => Path.Combine(folder, $"{round}-{name}"))];
                foreach (var (path, lines) in paths.Zip((string[][])[current, @base, incoming])) File.WriteAllText(path, string.Join('\n', lines));

                (int Conflicts, string Text) Git(params string[] options)
                {
                    using var git = Process.Start(new ProcessStartInfo("git", ["merge-file", "-p", "-q", .. options, .. paths]) { RedirectStandardOutput = true })!;
                    var output = git.StandardOutput.ReadToEnd();
                    git.WaitForExit();
                    return (git.ExitCode, output);
                }

                var session = Open(@base, current, incoming);
                Assert.HasCount(Git().Conflicts, session.Blocks, $"round {round}");
                foreach (var (option, choice) in ((string, Choice)[])[("--ours", Choice.Current), ("--theirs", Choice.Incoming), ("--union", Choice.CurrentThenIncoming)])
                    Assert.AreEqual(Git(option).Text, string.Join('\n', Resolve(session, choice)), $"round {round} {option}");
            });
        }
        finally { Directory.Delete(folder, true); }
    }
}
