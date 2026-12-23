using CsTtt.Text;

namespace CsTtt.Tests.Text;

[TestClass]
public class TextBufferTests
{
    static readonly string[] Pieces = ["a", "日本語", "𠮟", "\n", "x\ny", "\r\n", "", "    ", "が"];

    static Position RandomPosition(TextBuffer buffer, Random random)
    {
        var line = random.Next(buffer.LineCount);
        return new(line, random.Next(buffer[line].Length + 1));
    }

    [TestMethod]
    public void Edits_match_plain_string_edits_and_undo_returns_every_earlier_text()
    {
        var random = new Random(1);
        for (var round = 0; round < 200; round++)
        {
            var buffer = new TextBuffer("one\ntwo\n\nthree");
            var expected = buffer.GetText();
            var history = new List<string> { expected };
            for (var i = 0; i < 40; i++)
            {
                var span = TextSpan.Between(RandomPosition(buffer, random), RandomPosition(buffer, random));
                var text = Pieces[random.Next(Pieces.Length)];
                int Offset(Position p) => Enumerable.Range(0, p.Line).Sum(l => buffer[l].Length + 1) + p.Column;
                expected = expected[..Offset(span.Start)] + text.ReplaceLineEndings("\n") + expected[Offset(span.End)..];
                buffer.Replace(span, text);
                Assert.AreEqual(expected, buffer.GetText());
                if (history[^1] != expected) history.Add(expected);
            }
            for (var i = history.Count - 2; i >= 0; i--) { buffer.Undo(); Assert.AreEqual(history[i], buffer.GetText()); }
            Assert.IsNull(buffer.Undo());
            Assert.IsFalse(buffer.IsDirty);
            for (var i = 1; i < history.Count; i++) { buffer.Redo(); Assert.AreEqual(history[i], buffer.GetText()); }
        }
    }

    [TestMethod]
    public void Set_lines_gives_exactly_those_lines()
    {
        var random = new Random(2);
        for (var round = 0; round < 2000; round++)
        {
            List<string> Lines() => [.. Enumerable.Range(0, random.Next(1, 8)).Select(_ => Pieces[random.Next(2)])];
            var (before, after) = (Lines(), Lines());
            var buffer = new TextBuffer([.. before]);
            buffer.SetLines(after);
            CollectionAssert.AreEqual(after, buffer.Lines.ToList());
            buffer.Undo();
            CollectionAssert.AreEqual(before, buffer.Lines.ToList());
        }
    }

    [TestMethod]
    public void Typing_undoes_word_by_word_and_stops_at_a_save()
    {
        var buffer = new TextBuffer();
        void Type(string text) { foreach (var c in text) buffer.Replace(TextSpan.At(buffer.End), c.ToString(), typing: true); }
        Type("one two");
        buffer.Undo();
        Assert.AreEqual("one ", buffer.GetText());
        Type("x");
        buffer.MarkSaved();
        Type("y");
        Assert.IsTrue(buffer.IsDirty);
        buffer.Undo();
        Assert.AreEqual("one x", buffer.GetText());
        Assert.IsFalse(buffer.IsDirty);
        buffer.Undo();
        Assert.IsTrue(buffer.IsDirty);
    }

    [TestMethod]
    public void Changes_map_positions_to_where_their_text_went()
    {
        var random = new Random(3);
        for (var round = 0; round < 2000; round++)
        {
            var buffer = new TextBuffer("ab\ncd\n\nef");
            // A mark that appears once shows where its position went.
            var mark = RandomPosition(buffer, random);
            buffer.Replace(TextSpan.At(mark), "@");
            var span = TextSpan.Between(RandomPosition(buffer, random), RandomPosition(buffer, random));
            if (mark >= span.Start && mark < span.End) continue;
            TextChange change = default;
            buffer.Changed += c => change = c;
            buffer.Replace(span, Pieces[random.Next(Pieces.Length)]);
            if (change == default || span.IsEmpty && mark == span.Start) continue;
            var at = change.Map(mark);
            Assert.AreEqual('@', buffer[at.Line][at.Column]);
        }
    }

    [TestMethod]
    public void State_is_undone_with_the_text_and_counts_as_a_change()
    {
        var buffer = new TextBuffer("a") { State = "first" };
        buffer.Edit(default, () => buffer.State = "second");
        Assert.IsTrue(buffer.IsDirty);
        buffer.Replace(TextSpan.At(default), "b");
        buffer.Undo();
        Assert.AreEqual(("a", "second"), (buffer.GetText(), buffer.State));
        buffer.Undo();
        Assert.AreEqual("first", buffer.State);
        Assert.IsFalse(buffer.IsDirty);
        buffer.Redo();
        Assert.AreEqual("second", buffer.State);
    }
}
