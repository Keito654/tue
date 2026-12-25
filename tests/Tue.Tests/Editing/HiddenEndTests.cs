using Tue.App;
using Tue.Text;
using XenoAtom.Terminal.UI;
using static Tue.Tests.Editing.MarkedText;

namespace Tue.Tests.Editing;

/// <summary>With <c>editor.showTrailingNewline</c> off, the empty line after the last line break is only not to be seen. What edits do to the text is the same.</summary>
[TestClass]
public class HiddenEndTests
{
    const string Hidden = """{ "editor": { "showTrailingNewline": false } }""";
    const string Lines = "f(a b)\n  c  \nd";

    static readonly string[] Selecting =
    [
        "", "ctrl+a", "ctrl+l", "ctrl+shift+end", "ctrl+shift+end shift+up", "ctrl+shift+end shift+left", "shift+down", "shift+down shift+down", "shift+right", "shift+pagedown",
        "shift+alt+right shift+alt+right shift+alt+right shift+alt+right shift+alt+right", "ctrl+a shift+alt+i", "ctrl+l ctrl+alt+up",
    ];

    static readonly string[] Editing =
    [
        "alt+up", "shift+alt+up", "shift+alt+down", "ctrl+shift+k", "ctrl+x", "ctrl+x ctrl+v", "ctrl+c ctrl+home ctrl+v", "ctrl+k o", "ctrl+/", "shift+alt+a", "tab", "shift+tab",
        "backspace", "ctrl+backspace", "enter", "ctrl+enter", "ctrl+shift+enter", "ctrl+k ctrl+x", "x", "(", "\e[200~x\ny\n\e[201~",
    ];

    /// <summary>These look for a line below. One that nobody sees is none, so they do what they do in a text without a line break at its end.</summary>
    static readonly string[] Reaching = ["alt+down", "ctrl+k j", "delete", "ctrl+delete"];

    sealed record Result(Selections From, string Text);

    static bool Reaches(string keys, Selections from) => Reaching.Contains(keys) && (!keys.EndsWith("delete") || from.All(s => s.IsEmpty));

    /// <summary>What the edits make of a text, from where the caret is or from what is selected with it.</summary>
    static Dictionary<(Position At, string Selecting, string Edit), Result> Run(string settings, string text, IEnumerable<string> edits, Func<(Position, string, string), Selections>? from = null)
    {
        var results = new Dictionary<(Position, string, string), Result>();
        using var app = Opened("", settings, KeyEncoding.Kitty);
        var buffer = app.Editor.Document.Buffer;
        foreach (var at in (Position[])[new(2, 0), new(2, 1)])
            foreach (var selecting in Selecting)
                foreach (var edit in edits)
                {
                    buffer.Replace(new(default, buffer.End), text);
                    buffer.ForgetEdits();
                    app.Editor.Select(from is null ? Selection.At(at) : from((at, selecting, edit)).Map(s => new(Inside(s.Anchor), Inside(s.Caret))));
                    if (from is null) Do(selecting);
                    var selections = app.Editor.Selections;
                    Do(edit);
                    results.Add((at, selecting, edit), new(selections, app.Text));
                }
        return results;

        Position Inside(Position p) => p < buffer.End ? p : buffer.End;

        void Do(string keys)
        {
            if (keys.StartsWith('\e') || keys.Length == 1) app.Type(keys); else if (keys.Length > 0) app.Press(keys);
        }
    }

    [TestMethod]
    public void Edits_make_the_same_text_whether_the_line_is_shown_or_not()
    {
        var hidden = Run(Hidden, Lines + "\n", [.. Editing, .. Reaching]);
        var shown = Run("{}", Lines + "\n", [.. Editing, .. Reaching]);
        var without = Run("{}", Lines, Reaching, from: start => hidden[start].From);
        foreach (var (start, (from, text)) in hidden)
        {
            Assert.AreEqual(shown[start].From, from, $"{start}");
            Assert.AreEqual(Reaches(start.Edit, from) ? without[start].Text + "\n" : shown[start].Text, text, $"{start}");
        }
    }

    /// <summary>The files are those of ttt.</summary>
    [TestMethod]
    [DataRow("ctrl+a", "\e[200~x\ny\n\e[201~", "x\ny\n")]
    [DataRow("ctrl+a backspace", "", "")]
    [DataRow("down alt+down", "", "a\nb\n")]
    [DataRow("down ctrl+k j", "", "a\nb\n")]
    [DataRow("ctrl+end", "c", "a\nbc\n")]
    public void Files_keep_one_line_break_at_their_end(string keys, string typed, string saved)
    {
        using var app = Opened("|a\nb\n", Hidden);
        app.Press(keys);
        app.Type(typed);
        app.Press("ctrl+s");
        Assert.AreEqual(saved, app.Read("a.cs"));
    }

    [TestMethod]
    public void The_caret_shows_at_the_end_of_the_text_when_everything_is_selected()
    {
        using var app = Opened("|one\ntwo\n", Hidden);
        app.Press("ctrl+a");
        Assert.AreEqual(2, app.Editor.Rows.Count);
        var (x, y) = app.Find("two");
        Assert.AreEqual((x + 3, y), app.Cursor);
        Assert.IsTrue(app.Driver.Screen[x - 4, y].Style.TryGetForeground(out var number));
        Assert.AreEqual<Color>(Palette.Text, number, "The line number.");
        app.Find("Ln 2, Col 4");
        app.Press("right");
        Assert.AreEqual("one\ntwo|\n", app.Marked());
    }
}
