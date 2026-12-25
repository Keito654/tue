using Tue.Editing;
using Tue.Text;

namespace Tue.Tests.Editing;

[TestClass]
public class EditorFuzzTests
{
    static readonly string[] Keys =
    [
        "left", "right", "up", "down", "home", "end", "pageup", "pagedown", "shift+left", "shift+right", "shift+down", "ctrl+left", "ctrl+right", "shift+up",
        "enter", "backspace", "delete", "tab", "shift+tab", "alt+backspace", "ctrl+z", "ctrl+y", "alt+up", "alt+down", "ctrl+/", "ctrl+x", "ctrl+v",
        "ctrl+k k", "ctrl+k j", "ctrl+k [", "ctrl+k 0", "ctrl+k 1", "ctrl+k 2", "ctrl+k 9", "ctrl+k m", "ctrl+k ctrl+c", "ctrl+k ctrl+u", "shift+alt+a",
    ];

    static readonly string[] CaretKeys =
    [
        "ctrl+d", "ctrl+k ctrl+d", "ctrl+k l", "ctrl+alt+up", "ctrl+alt+up", "ctrl+alt+up", "ctrl+alt+down", "ctrl+alt+down", "ctrl+alt+down", "ctrl+u", "shift+alt+i", "escape", "ctrl+c",
        "ctrl+shift+alt+up", "ctrl+shift+alt+down", "ctrl+shift+alt+left", "ctrl+shift+alt+right", "ctrl+shift+alt+pagedown",
        "shift+alt+right", "shift+alt+left", "ctrl+k ctrl+b", "ctrl+k ctrl+k", "ctrl+k ctrl+g", "shift+alt+up", "shift+alt+down", "ctrl+l", "ctrl+]", "ctrl+k ctrl+x",
    ];

    static readonly string[] Texts = ["日本語", "𠮟", "👨‍👩‍👧", "ﾊﾞ", "か\u3099", "a b", "{", "}", "　", "\t", "e\u0301", "(", ")", "\""];

    [TestMethod]
    [DataRow(11)]
    [DataRow(12)]
    [DataRow(13)]
    [DataRow(14)]
    [DataRow(15)]
    [DataRow(16)]
    [DataRow(17)]
    [DataRow(18)]
    public void The_cursor_always_sits_on_the_caret_character(int seed) => Run(seed, 48);

    [TestMethod]
    [DataRow(11)]
    [DataRow(12)]
    [DataRow(13)]
    [DataRow(14)]
    [DataRow(15)]
    [DataRow(16)]
    [DataRow(17)]
    [DataRow(18)]
    public void The_cursor_sits_on_the_caret_character_of_wrapped_lines(int seed) => Run(seed, 26, (".settings/settings.json", """{ "editor": { "wordWrap": true } }"""));

    [TestMethod]
    [DataRow(21, false)]
    [DataRow(22, false)]
    [DataRow(23, false)]
    [DataRow(24, false)]
    [DataRow(25, true)]
    [DataRow(26, true)]
    [DataRow(27, true)]
    [DataRow(28, true)]
    public void Several_carets_stay_in_order_and_on_whole_characters(int seed, bool wraps)
    {
        var random = new Random(seed);
        using var app = Opened(wraps ? 26 : 48, (".settings/settings.json", $$"""{ "editor": { "wordWrap": {{(wraps ? "true" : "false")}}, "autoClosing": { "brackets": true, "quotes": true } } }"""));
        var (log, several) = (new List<string>(), 0);
        for (var i = 0; i < 700; i++)
        {
            // Every paste can multiply the text.
            if (app.Editor.Document.Buffer.Lines.Sum(line => line.Length) > 3000) { log.Add("escape"); app.Press("escape"); while (app.Editor.Document.Buffer.CanUndo) app.Press("ctrl+z"); }
            if (random.Next(3) == 0) { var text = Texts[random.Next(Texts.Length)]; log.Add(text); app.Driver.SendRaw(text); app.Tick(); }
            else { var key = random.Next(2) == 0 ? CaretKeys[random.Next(CaretKeys.Length)] : Keys[random.Next(Keys.Length)]; log.Add(key); app.Press(key); }

            var trail = string.Join(' ', log.TakeLast(6));
            var (buffer, selections) = (app.Editor.Document.Buffer, app.Editor.Selections);
            if (selections.Count > 1) several++;
            Assert.AreEqual(Selections.Of([.. selections], selections.MainIndex), selections, $"After: {trail}");
            foreach (var place in selections.SelectMany(s => (Position[])[s.Anchor, s.Caret]))
            {
                Assert.AreEqual(buffer.Clamp(place), place, $"After: {trail}");
                Assert.AreEqual(place.Column, CellText.Snap(buffer[place.Line], place.Column, forward: true), $"After: {trail}");
            }
        }
        Assert.IsGreaterThan(100, several, "There were hardly ever several carets.");
        while (app.Editor.Document.Buffer.CanUndo) app.Press("ctrl+z");
        StringAssert.StartsWith(app.Text, "class 日本\n{\n    // とても長い行");
    }

    static TestApp Opened(int columns, params (string Path, string Text)[] settings)
    {
        var app = new TestApp(columns, 14, [.. settings, ("a.cs", "class 日本\n{\n    // とても長い行 with ﾊﾟﾝ and 𠮟る and 👨‍👩‍👧 family\n\tvoid M()\n\t{\n\t\tf(\"が\");\n\t}\n}\n")]);
        app.Workbench.ShowSidebar(false);
        app.Open("a.cs");
        return app;
    }

    static void Run(int seed, int columns, params (string Path, string Text)[] settings)
    {
        var random = new Random(seed);
        using var app = Opened(columns, settings);
        var log = new List<string>();
        for (var i = 0; i < 700; i++)
        {
            if (random.Next(3) == 0) { var text = Texts[random.Next(Texts.Length)]; log.Add(text); app.Driver.SendRaw(text); app.Tick(); }
            else { var key = Keys[random.Next(Keys.Length)]; log.Add(key); app.Press(key); }

            var trail = string.Join(' ', log.TakeLast(6));
            Assert.IsTrue(app.Cursor.HasValue, $"No cursor after: {trail}\n{app.Screen}");
            var (x, y) = app.Cursor.Value;
            var line = app.Editor.Document.Buffer[app.Editor.Caret.Line];
            var column = app.Editor.Caret.Column;
            var expected = column < line.Length ? CellText.Visible(line.AsSpan(column, CellText.Next(line, column) - column)).ToString() : null;
            var shown = app.Driver.Screen[x, y].Text;
            if (expected is null or "\t" or "␉") continue;
            if (x + CellText.WidthOf(expected) >= app.Editor.Bounds.Right) continue;
            Assert.AreEqual(expected, shown, $"After: {trail}\n{app.Screen}");
        }
        while (app.Editor.Document.Buffer.CanUndo) app.Press("ctrl+z");
        StringAssert.StartsWith(app.Text, "class 日本\n{\n    // とても長い行");
    }
}
