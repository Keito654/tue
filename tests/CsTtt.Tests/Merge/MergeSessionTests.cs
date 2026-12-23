using CsTtt.Merge;
using CsTtt.Text;

namespace CsTtt.Tests.Merge;

[TestClass]
public class MergeSessionTests
{
    static readonly string[] Base = ["1", "a", "2", "3", "4", "5", "b", "6"];
    static readonly string[] Current = ["1", "ours a", "2", "3", "4", "5", "ours b", "6"];
    static readonly string[] Incoming = ["1", "theirs a", "2", "3", "4", "5", "theirs b", "6"];

    static MergeSession Open(params string[] file) => new(Base, Current, Incoming, file.Length == 0 ? null : file);
    static string Text(MergeSession session) => string.Join(' ', session.Result.Lines);

    [TestMethod]
    public void Choosing_replaces_only_that_conflict_and_undo_restores_text_and_decision()
    {
        var session = Open();
        Assert.AreEqual("1 ours a 2 3 4 5 ours b 6", Text(session));
        session.Toggle(1, incoming: true);
        Assert.AreEqual("1 ours a 2 3 4 5 theirs b 6", Text(session));
        session.Toggle(1, incoming: false);
        Assert.AreEqual("1 ours a 2 3 4 5 theirs b ours b 6", Text(session));
        session.Toggle(0, incoming: false);
        Assert.AreEqual(2, session.Confirmed);
        session.Result.Undo();
        Assert.AreEqual(1, session.Confirmed, "Taking the current side changes no text, but it is a step of its own.");
        session.Result.Undo();
        session.Result.Undo();
        Assert.AreEqual(("1 ours a 2 3 4 5 ours b 6", 0), (Text(session), session.Confirmed));
        session.Result.Redo();
        Assert.AreEqual(("1 ours a 2 3 4 5 theirs b 6", Choice.Incoming), (Text(session), session.Blocks[1].Choice));
    }

    [TestMethod]
    public void Conflicts_follow_edits_made_around_and_inside_them()
    {
        var session = Open();
        session.Result.Replace(TextSpan.At(default), "new\nlines\n");
        session.Result.Replace(TextSpan.At(new(3, 6)), "\nand more");
        session.Choose(1, Choice.Neither);
        Assert.AreEqual("new lines 1 ours a and more 2 3 4 5 6", Text(session));
        Assert.IsTrue(session.HasOwnText(0));
        session.Confirm(0);
        Assert.AreEqual(Choice.Edited, session.Blocks[0].Choice);
        session.Choose(0, Choice.Incoming);
        session.Choose(1, Choice.Incoming);
        Assert.AreEqual("new lines 1 theirs a 2 3 4 5 theirs b 6", Text(session));
    }

    [TestMethod]
    public void Work_done_in_the_file_before_opening_is_kept()
    {
        var session = Open("my note", "1", "by hand", "2", "3", "4", "5", "<<<<<<< HEAD", "ours b", "=======", "theirs b", ">>>>>>> topic", "6");
        Assert.AreEqual("my note 1 by hand 2 3 4 5 ours b 6", Text(session));
        Assert.HasCount(1, session.Blocks);
        Assert.AreEqual(("HEAD", "topic"), (session.CurrentName, session.IncomingName));
        session.Reset();
        Assert.AreEqual(("1 ours a 2 3 4 5 ours b 6", 0), (Text(session), session.Confirmed));
        session.Result.Undo();
        Assert.AreEqual("my note 1 by hand 2 3 4 5 ours b 6", Text(session));
        session.Choose(0, Choice.Incoming);
        Assert.AreEqual("my note 1 by hand 2 3 4 5 theirs b 6", Text(session));
    }

    [TestMethod]
    public void An_untouched_current_version_does_not_count_as_a_decision()
        => Assert.AreEqual(0, Open(Current).Confirmed);

    [TestMethod]
    public void Broken_markers_stay_in_the_text_and_are_reported()
    {
        string[] file = ["1", "<<<<<<< HEAD", "ours a", "theirs a", ">>>>>>> topic", "2", "3", "4", "5", "theirs b", "6"];
        var session = Open(file);
        Assert.AreEqual(string.Join(' ', file), Text(session));
        Assert.IsTrue(session.HasMarkers);
    }

    [TestMethod]
    public void Text_edited_between_the_markers_is_not_taken_for_a_side()
    {
        var session = Open("1", "<<<<<<< HEAD", "ours a", "my idea", "=======", "theirs a", ">>>>>>> topic", "2", "3", "4", "5", "ours b", "6");
        Assert.IsTrue(session.HasOwnText(0));
        session.Choose(0, Choice.Current);
        Assert.AreEqual("1 ours a 2 3 4 5 ours b 6", Text(session));
    }

    [TestMethod]
    public void A_conflict_that_only_git_saw_is_shown()
    {
        var file = new[] { "1", "<<<<<<< HEAD", "2", "=======", "x", ">>>>>>> topic", "3" };
        var session = new MergeSession(["1", "2", "3"], ["1", "2", "3"], ["1", "x", "3"], file);
        Assert.HasCount(1, session.Blocks);
        Assert.AreEqual(("1 2 3", Choice.Pending), (Text(session), session.Blocks[0].Choice));
        session.Choose(0, Choice.Incoming);
        Assert.AreEqual("1 x 3", Text(session));
    }

    [TestMethod]
    public void Lines_that_look_like_markers_are_text()
    {
        var session = new MergeSession(["Title"], ["Title", "=======", "ours"], ["Title", "=======", "theirs", ">>>>>>> quote"], null);
        var again = new MergeSession(["Title"], ["Title", "=======", "ours"], ["Title", "=======", "theirs", ">>>>>>> quote"], session.ToFile());
        Assert.AreEqual((Text(session), 0), (Text(again), again.Confirmed));
        again.ChooseAll(Choice.Incoming);
        Assert.AreEqual("Title ======= theirs >>>>>>> quote", Text(again));
    }

    [TestMethod]
    public void Removing_everything_and_taking_it_back_adds_no_line()
    {
        var session = new MergeSession(["a"], ["b"], ["c"], null);
        session.Choose(0, Choice.Neither);
        Assert.AreEqual("", Text(session));
        session.Choose(0, Choice.Incoming);
        Assert.AreEqual("c", Text(session));
    }

    /// <summary>
    /// Git finds other conflicts than this merge when lines repeat or when it uses another diff algorithm. Every line
    /// that somebody added must still be there, and what git merged must not change.
    /// </summary>
    [TestMethod]
    [Timeout(60_000, CooperativeCancellation = false)]
    public void Nothing_is_lost_from_a_file_that_git_wrote()
    {
        static string MergeFile(string[] arguments)
        {
            using var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", ["merge-file", .. arguments]) { RedirectStandardOutput = true })!;
            return git.StandardOutput.ReadToEnd();
        }
        // Older versions of git know fewer options.
        var help = MergeFile(["-h"]);
        bool Supported(string option) => help.Contains(option.Trim('-').Split('=')[0]);

        var folder = Directory.CreateTempSubdirectory("cs-ttt-merge-").FullName;
        try
        {
            Parallel.For(0, 400, round =>
            {
                var random = new Random(round);
                // Few distinct lines, so that they can be matched in many ways. Added lines are unique.
                string[] Side(string[] text, string name)
                {
                    var lines = text.ToList();
                    for (var i = random.Next(1, 5); i > 0; i--)
                    {
                        var at = random.Next(lines.Count);
                        lines.RemoveRange(at, Math.Min(random.Next(0, 3), lines.Count - 1 - at));
                        lines.InsertRange(at, Enumerable.Range(0, random.Next(0, 3)).Select(_ => $"{name}{random.Next()}"));
                    }
                    return [.. lines];
                }
                string[] @base = [.. ThreeWayMergeTests.Text(random, random.Next(2, 9)), ""];
                var (current, incoming) = (Side(@base, "c"), Side(@base, "i"));
                string[] paths = [.. ((string[])["current", "base", "incoming"]).Select(name => Path.Combine(folder, $"{round}-{name}"))];
                foreach (var (path, lines) in paths.Zip((string[][])[current, @base, incoming])) File.WriteAllText(path, string.Join('\n', lines));
                string Git(string option)
                {
                    var algorithm = ((string[])["myers", "histogram", "patience", "minimal"])[round % 4];
                    return MergeFile(["-p", "-q", .. ((string[])[$"--diff-algorithm={algorithm}", option]).Where(Supported), .. paths]);
                }

                var file = Git(((string[])["-q", "--diff3", "--zdiff3"])[round % 3]).Split('\n');
                var session = new MergeSession(@base, current, incoming, file);
                var context = $"round {round}\nbase {string.Join(' ', @base)}\ncurrent {string.Join(' ', current)}\nincoming {string.Join(' ', incoming)}\nfile {string.Join(' ', file)}";
                Assert.AreEqual(Git("--ours"), string.Join('\n', session.Result.Lines), context);
                if (file.Any(line => line.StartsWith("<<<<<<<"))) Assert.IsLessThan(session.Blocks.Count, session.Confirmed, context);

                void Has(Choice choice, params string[][] sides)
                {
                    session.ChooseAll(choice);
                    foreach (var line in sides.SelectMany(side => side).Where(line => line.StartsWith('c') || line.StartsWith('i')))
                        Assert.AreEqual(1, session.Result.Lines.Count(l => l == line), $"{choice}: {line}\n{context}\nresult {string.Join(' ', session.Result.Lines)}");
                }
                Has(Choice.Current, current);
                Assert.AreEqual(Git("--ours"), string.Join('\n', session.Result.Lines), context);
                Has(Choice.Incoming, incoming);
                Assert.AreEqual(Git("--theirs"), string.Join('\n', session.Result.Lines), context);
                Has(Choice.IncomingThenCurrent, incoming, current);
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>Whatever was decided or typed, storing the file and opening it again shows the same text with the same open conflicts.</summary>
    [TestMethod]
    [Timeout(60_000, CooperativeCancellation = false)]
    public void Stored_work_opens_unchanged()
    {
        var random = new Random(5);
        for (var round = 0; round < 3000; round++)
        {
            var distinct = round % 4 * 4;
            var @base = ThreeWayMergeTests.Text(random, distinct);
            var (current, incoming) = (ThreeWayMergeTests.Edit(@base, random, distinct, "c"), ThreeWayMergeTests.Edit(@base, random, distinct, "i"));
            var session = new MergeSession(@base, current, incoming, null);
            for (var step = random.Next(0, 6); step > 0; step--)
            {
                var buffer = session.Result;
                if (random.Next(3) == 0)
                {
                    var (from, to) = (random.Next(buffer.LineCount), random.Next(buffer.LineCount));
                    buffer.Replace(TextSpan.Between(new(from, random.Next(buffer[from].Length + 1)), new(Math.Min(to, from + 2), 0)), ((string[])["", "日本", "x\ny", "\n"])[random.Next(4)]);
                }
                else if (session.Blocks.Count > 0) session.Choose(random.Next(session.Blocks.Count), (Choice)random.Next((int)Choice.Edited));
                foreach (var (lines, _) in session.Blocks) Assert.IsTrue(lines.Start <= lines.End && lines.End <= buffer.LineCount);
            }

            var file = session.ToFile();
            var again = new MergeSession(@base, current, incoming, file);
            var context = $"round {round}\nbase {string.Join(' ', @base)}\ncurrent {string.Join(' ', current)}\nincoming {string.Join(' ', incoming)}\nfile {string.Join(' ', file)}";
            if (file.SequenceEqual(current)) continue;
            CollectionAssert.AreEqual(session.Result.Lines.ToList(), again.Result.Lines.ToList(), context);
            // An undecided conflict whose text was typed to equal the incoming side has nothing left to decide.
            string[] IncomingOf(MergeSession merge, int block) => incoming[merge.ConflictOf(block).Incoming.Start..merge.ConflictOf(block).Incoming.End];
            var pending = Enumerable.Range(0, session.Blocks.Count).Where(i => session.Blocks[i] is (var lines, Choice.Pending)
                && !session.Result.Lines.Skip(lines.Start).Take(lines.Count).SequenceEqual(IncomingOf(session, i))).ToList();
            CollectionAssert.AreEqual(pending.Select(i => session.Blocks[i].Lines).ToList(), again.Blocks.Select(b => b.Lines).ToList(), context);
            for (var i = 0; i < pending.Count; i++) CollectionAssert.AreEqual(IncomingOf(session, pending[i]), IncomingOf(again, i), context);
        }
    }
}
