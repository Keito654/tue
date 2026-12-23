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
        Assert.AreEqual((Choice.Edited, Choice.Pending), (session.Blocks[0].Choice, session.Blocks[1].Choice));
        Assert.AreEqual(("HEAD", "topic"), (session.CurrentName, session.IncomingName));
        session.Reset();
        Assert.AreEqual(("1 ours a 2 3 4 5 ours b 6", 0), (Text(session), session.Confirmed));
        session.Result.Undo();
        Assert.AreEqual(("my note 1 by hand 2 3 4 5 ours b 6", 1), (Text(session), session.Confirmed));
    }

    [TestMethod]
    public void An_untouched_current_version_does_not_count_as_a_decision()
        => Assert.AreEqual(0, Open(Current).Confirmed);

    [TestMethod]
    public void A_block_with_broken_markers_stays_undecided()
    {
        var session = Open("1", "<<<<<<< HEAD", "ours a", "theirs a", ">>>>>>> topic", "2", "3", "4", "5", "theirs b", "6");
        Assert.AreEqual((Choice.Pending, Choice.Incoming), (session.Blocks[0].Choice, session.Blocks[1].Choice));
        Assert.IsTrue(session.HasMarkers);
    }

    [TestMethod]
    public void A_conflict_that_only_git_saw_is_shown()
    {
        var file = new[] { "1", "<<<<<<< HEAD", "2", "=======", "x", ">>>>>>> topic", "3" };
        var session = new MergeSession(["1", "2", "3"], ["1", "2", "3"], ["1", "x", "3"], file);
        Assert.HasCount(1, session.Blocks);
        Assert.AreEqual(("1 2 3", Choice.Pending), (Text(session), session.Blocks[0].Choice));
        session.Choose(0, Choice.Incoming);
        StringAssert.Contains(Text(session), "x");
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
            var untouched = file.SequenceEqual(current);
            if (!untouched) CollectionAssert.AreEqual(session.Result.Lines.ToList(), again.Result.Lines.ToList(), context);
            // Every conflict still open in the file is covered by an open conflict on the screen.
            var pending = session.Blocks.Count(b => b.Choice == Choice.Pending && session.ConflictOf(session.Blocks.ToList().IndexOf(b)) is { } c && !Taken(session, b, incoming, c));
            if (pending > 0) Assert.AreNotEqual(again.Confirmed, again.Blocks.Count, context);
        }

        // An undecided conflict whose text was typed to equal the incoming side has nothing left to decide.
        static bool Taken(MergeSession session, MergeBlock block, string[] incoming, MergeSegment conflict)
            => session.Result.Lines.Skip(block.Lines.Start).Take(block.Lines.Count).SequenceEqual(incoming[conflict.Incoming.Start..conflict.Incoming.End]);
    }
}
