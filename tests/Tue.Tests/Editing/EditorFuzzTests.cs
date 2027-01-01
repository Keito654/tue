using Tue.App;
using Tue.Editing;
using Tue.Tests.SourceControl;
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
        "ctrl+d", "ctrl+k ctrl+d", "ctrl+k a", "ctrl+alt+up", "ctrl+alt+up", "ctrl+alt+up", "ctrl+alt+down", "ctrl+alt+down", "ctrl+alt+down", "ctrl+u", "shift+alt+i", "escape", "ctrl+c",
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
            if (app.Editor.Selections.Count > 1) several++;
            AssertInOrder(app.Editor, $"After: {trail}");
        }
        Assert.IsGreaterThan(100, several, "There were hardly ever several carets.");
        while (app.Editor.Document.Buffer.CanUndo) app.Press("ctrl+z");
        StringAssert.StartsWith(app.Text, "class 日本\n{\n    // とても長い行");
    }

    static readonly string[] Pastes = ["\e[200~p\nq\e[201~", "\e[200~1\r\n2\r\n\e[201~", "\e[200~\n\e[201~"];
    static readonly string[] Switches = ["editor.wordWrap", "editor.showTrailingNewline", "editor.fullLineSelection", "editor.autoClosing.brackets", "editor.autoClosing.quotes"];
    static readonly string[] BlockKeys = ["ctrl+shift+alt+up", "ctrl+shift+alt+down", "ctrl+shift+alt+pageup", "ctrl+shift+alt+pagedown", "ctrl+shift+alt+left", "ctrl+shift+alt+right"];
    static readonly string[] OnlyMoving = ["editor.moveLineUp", "editor.moveLineDown", "editor.sortLinesAsc"];

    [TestMethod]
    [DataRow(31)]
    [DataRow(32)]
    public void Commands_leave_two_views_of_a_text_right(int seed)
    {
        using var app = Opened(90);
        app.Press("ctrl+\\");
        RunCommands(app, seed, [.. app.Workbench.Editors.Tabs.Select(tab => tab.Editor!)], Switches);
    }

    [TestMethod]
    [DataRow(45)]
    [DataRow(47)]
    [DataRow(48)]
    public void Commands_leave_a_diff_right(int seed)
    {
        static string Lines(Func<int, string> line) => string.Concat(Enumerable.Range(1, 30).Select(line));
        using var app = Repo.Create(("a.cs", Lines(i => $"line {i}\n")));
        app.Write("a.cs", Lines(i => i is 5 or 20 ? $"new {i}\n\tf(\"が\");\n" : i == 12 ? "" : $"line {i}\n"));
        app.Workbench.ShowSidebar(false);
        RunCommands(app, seed, [.. app.Unstaged("a.cs").Panes.OfType<EditorView>()], ["diff.toggleUnified", "diff.toggleContext", "editor.wordWrap"]);
    }

    /// <param name="layouts">The commands and settings that change which rows show. They come often, because a bug needs them in the middle of something.</param>
    static void RunCommands(TestApp app, int seed, EditorView[] views, string[] layouts)
    {
        var random = new Random(seed);
        T Any<T>(IReadOnlyList<T> all) => all[random.Next(all.Count)];
        var commands = app.Workbench.Commands.All.Where(c => c.Scope == Scope.Editor).OrderBy(c => c.Id, StringComparer.Ordinal).ToArray();
        var (editable, log) = (views[^1], new List<string>());
        var buffer = editable.Document.Buffer;
        string Text() => string.Join('\n', buffer.Lines);
        var start = Text();
        app.Workbench.Focus(editable);
        for (var i = 0; i < 400; i++)
        {
            if (buffer.Lines.Sum(line => line.Length) > 3000) { log.Add("undo all"); while (buffer.CanUndo) editable.Undo(); }
            var before = buffer.Lines.ToArray();
            string step;
            try
            {
                switch (random.Next(16))
                {
                    case 0: Log("focus"); app.Workbench.Focus(Any(views)); app.Tick(); break;
                    case 1: Log(Any(Texts)); app.Type(step); break;
                    case 2: Log(Any(Pastes)); app.Type(step); break;
                    case 3 or 4: Log(Any(Keys)); app.Press(step); break;
                    case 5: Log(Any(CaretKeys)); app.Press(step); break;
                    case 6 or 7 or 8: Log(Any(BlockKeys)); app.Press(step); break;
                    case 9: Log(Drag()); app.Type(step); break;
                    case 10 or 11 or 12:
                        Log(Any(layouts));
                        if (step.StartsWith("diff.")) app.Workbench.Commands[step].Run(); else app.Workbench.ChangeSettings((step, random.Next(2) == 0));
                        app.Workbench.Focus(Any(views));
                        app.Tick();
                        break;
                    default: Log(Any(commands).Id); app.Workbench.Commands[step].Run(); app.Tick(); break;
                }
            }
            catch (Exception e) { throw new AssertFailedException(Trail(), e); }

            if (app.Workbench.Focused is not EditorView) { app.Press("escape"); app.Workbench.Focus(editable); app.Tick(); }
            foreach (var view in views) AssertInOrder(view, Trail());
            if (OnlyMoving.Contains(step)) CollectionAssert.AreEquivalent(before, buffer.Lines.ToArray(), Trail());

            void Log(string what) => log.Add(step = what);
        }
        while (buffer.CanRedo) editable.Redo();
        var end = Text();
        while (buffer.CanUndo) editable.Undo();
        Assert.AreEqual(start, Text(), Trail());
        while (buffer.CanRedo) editable.Redo();
        Assert.AreEqual(end, Text(), Trail());

        string Trail() => $"Seed {seed}, after {log.Count} steps: {string.Join(" | ", log.TakeLast(8)).Replace("\e", "^[").Replace("\n", "⏎")}";

        string Drag()
        {
            var (area, button) = (app.Editor.Bounds, Any([0, 8, 8, 12, 1, 4]));
            string At(int kind, char end) => $"\e[<{kind};{area.X + random.Next(area.Width) + 1};{area.Y + random.Next(area.Height) + 1}{end}";
            return At(button, 'M') + (random.Next(2) == 0 ? At(button + 32, 'M') : "") + At(button, 'm');
        }
    }

    static void AssertInOrder(EditorView view, string message)
    {
        var (buffer, selections) = (view.Document.Buffer, view.Selections);
        Assert.AreEqual(Selections.Of([.. selections], selections.MainIndex), selections, message);
        foreach (var place in selections.SelectMany(s => (Position[])[s.Anchor, s.Caret]))
        {
            Assert.AreEqual(buffer.Clamp(place), place, message);
            Assert.AreEqual(place.Column, CellText.Snap(buffer[place.Line], place.Column, forward: true), message);
        }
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
        var wraps = settings.Length > 0;
        var log = new List<string>();
        for (var i = 0; i < 700; i++)
        {
            if (random.Next(3) == 0) { var text = Texts[random.Next(Texts.Length)]; log.Add(text); app.Driver.SendRaw(text); app.Tick(); }
            else { var key = Keys[random.Next(Keys.Length)]; log.Add(key); app.Press(key); }

            var trail = string.Join(' ', log.TakeLast(6));
            Assert.IsTrue(app.Cursor.HasValue, $"No cursor after: {trail}\n{app.Screen}");
            Assert.AreEqual(!wraps && WidestShown(app.Editor) >= app.Editor.TextWidth, HasBottomBar(app), $"After: {trail}\n{app.Screen}");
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

    static int WidestShown(EditorView view) => Enumerable.Range(0, view.Rows.Count).Max(row => CellText.Width(view.Document.Buffer[view.Rows[row]], view.Document.Indentation.Size));

    static bool HasBottomBar(TestApp app) => app.Editor.Bounds is var area && Enumerable.Range(area.X, area.Width).Any(x => app.Driver.Screen[x, area.Bottom - 1].Text == "▄");
}
