using CsTtt.Editing;

namespace CsTtt.Tests.Editing;

[TestClass]
public class EditorFuzzTests
{
    static readonly string[] Keys =
    [
        "left", "right", "up", "down", "home", "end", "pageup", "pagedown", "shift+left", "shift+right", "shift+down", "ctrl+left", "ctrl+right", "shift+up",
        "enter", "backspace", "delete", "tab", "shift+tab", "alt+backspace", "ctrl+z", "ctrl+y", "alt+up", "alt+down", "ctrl+/", "ctrl+x", "ctrl+v",
        "ctrl+k k", "ctrl+k j", "ctrl+k [", "ctrl+k 0", "ctrl+k 9", "ctrl+k m", "ctrl+k ctrl+c", "ctrl+k ctrl+u", "shift+alt+a",
    ];

    static readonly string[] Texts = ["日本語", "𠮟", "👨‍👩‍👧", "ﾊﾞ", "か\u3099", "a b", "{", "}", "　", "\t", "e\u0301"];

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

    static void Run(int seed, int columns, params (string Path, string Text)[] settings)
    {
        var random = new Random(seed);
        using var app = new TestApp(columns, 14, [.. settings, ("a.cs", "class 日本\n{\n    // とても長い行 with ﾊﾟﾝ and 𠮟る and 👨‍👩‍👧 family\n\tvoid M()\n\t{\n\t\tf(\"が\");\n\t}\n}\n")]);
        app.Workbench.ShowSidebar(false);
        app.Open("a.cs");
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
