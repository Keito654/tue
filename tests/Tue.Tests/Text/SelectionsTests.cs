using Tue.Text;

namespace Tue.Tests.Text;

[TestClass]
public class SelectionsTests
{
    static Selection At(int line, int column) => Selection.At(new(line, column));
    static Selection From(int line, int anchor, int caret) => new(new(line, anchor), new(line, caret));

    [TestMethod]
    public void Selections_are_in_text_order_and_keep_the_main_one()
    {
        var selections = Selections.Of([At(5, 0), From(2, 3, 1), At(0, 4)], 0);
        CollectionAssert.AreEqual(new[] { At(0, 4), From(2, 3, 1), At(5, 0) }, selections.ToArray());
        Assert.AreEqual(At(5, 0), selections.Main);
    }

    [TestMethod]
    public void Overlapping_selections_become_one_and_the_main_one_gives_its_direction()
    {
        Assert.AreEqual(From(0, 9, 1), Selections.Of([From(0, 1, 5), From(0, 9, 4)], 1));
        Assert.AreEqual(From(0, 1, 9), Selections.Of([From(0, 1, 5), From(0, 9, 4)], 0));
        Assert.AreEqual(From(0, 1, 9), Selections.Of([From(0, 1, 9), From(0, 5, 4)], 0));
    }

    [TestMethod]
    public void Only_a_caret_joins_a_selection_that_it_touches()
    {
        Assert.AreEqual(2, Selections.Of([From(0, 1, 5), From(0, 5, 9)], 0).Count);
        Assert.AreEqual(From(0, 1, 5), Selections.Of([From(0, 1, 5), At(0, 5)], 0));
        Assert.AreEqual(From(0, 5, 1), Selections.Of([At(0, 1), From(0, 5, 1)], 0));
        Assert.AreEqual(At(0, 1), Selections.Of([At(0, 1), At(0, 1)], 1));
    }

    [TestMethod]
    public void Edits_at_every_selection_end_up_as_if_each_change_moved_all_the_others()
    {
        var random = new Random(5);
        string[] pieces = ["", "x", "日本", "\n", "a\nbc\n"];
        for (var round = 0; round < 3000; round++)
        {
            var text = string.Concat(Enumerable.Range(0, 30).Select(_ => random.Next(5) == 0 ? "\n" : "ab語 "[random.Next(4)].ToString()));
            var (buffer, plain) = (new TextBuffer(text), new TextBuffer(text));
            Position Anywhere(TextBuffer b) { var line = random.Next(b.LineCount); return new(line, random.Next(b[line].Length + 1)); }
            var selections = Selections.Of([.. Enumerable.Range(0, random.Next(1, 6)).Select(_ => random.Next(2) == 0 ? Selection.At(Anywhere(buffer)) : new Selection(Anywhere(buffer), Anywhere(buffer)))], 0);
            var plans = selections.Select(_ => (Before: random.Next(4) == 0 ? random.Next(4) : 0, After: random.Next(4) == 0 ? random.Next(4) : 0, First: pieces[random.Next(5)], Second: pieces[random.Next(5)])).ToArray();

            var places = selections.ToArray();
            for (var i = 0; i < places.Length; i++)
            {
                var others = places;
                var self = i;
                void Follow(TextChange change) { for (var j = 0; j < others.Length; j++) if (j != self) others[j] = others[j].After(change); }
                plain.Changed += Follow;
                places[i] = Edit(plain, places[i], i);
                plain.Changed -= Follow;
            }

            var result = buffer.EditEach(selections, (s, i) => Edit(buffer, s, i));
            Assert.AreEqual(plain.GetText(), buffer.GetText());
            Assert.AreEqual(Selections.Of(places, selections.MainIndex), result, $"round {round}");
            buffer.Undo();
            Assert.AreEqual(text, buffer.GetText());

            // Two changes that can reach over the neighbors on both sides.
            Selection Edit(TextBuffer b, Selection s, int i)
            {
                var (before, after, first, second) = plans[i];
                var start = b.Clamp(s.Span.Start with { Column = s.Span.Start.Column - before });
                var end = b.Clamp(s.Span.End with { Column = s.Span.End.Column + after });
                var caret = b.Replace(new(start, end), first);
                b.Replace(TextSpan.At(caret), second);
                return Selection.At(caret);
            }
        }
    }
}
