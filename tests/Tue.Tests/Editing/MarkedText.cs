using Tue.App;
using Tue.Text;

namespace Tue.Tests.Editing;

/// <summary>An editor whose selections are written in the text, with | at every caret and ^ at the other end of a selection.</summary>
static class MarkedText
{
    public static TestApp Opened(string marked, string? settings = null, KeyEncoding keys = KeyEncoding.Vt, string path = "a.cs")
    {
        var carets = new List<Selection>();
        Position? anchor = null;
        string[] lines = [.. marked.Split('\n').Select((line, y) =>
        {
            var text = "";
            foreach (var c in line)
            {
                var at = new Position(y, text.Length);
                if (c == '^') anchor = at;
                else if (c == '|') (carets, anchor) = ([.. carets, new(anchor ?? at, at)], null);
                else text += c;
            }
            return text;
        })];
        var app = new TestApp(keys, [(path, string.Join('\n', lines)), .. settings is null ? [] : ((string, string)[])[(".settings/settings.json", settings)]]);
        app.Open(path);
        if (carets.Count > 0) app.Select([.. carets]);
        return app;
    }

    public static string Marked(this TestApp app)
    {
        var marks = app.Editor.Selections.SelectMany(s => s.IsEmpty ? [(At: s.Caret, Mark: "|")] : ((Position At, string Mark)[])[(s.Anchor, "^"), (s.Caret, "|")]).ToList();
        return string.Join('\n', app.Editor.Document.Buffer.Lines.Select((line, y) =>
        {
            foreach (var (at, mark) in marks.Where(m => m.At.Line == y).OrderByDescending(m => m.At.Column)) line = line.Insert(at.Column, mark);
            return line;
        }));
    }

    public static void Select(this TestApp app, params Selection[] selections)
    {
        app.Editor.Select(Selections.Of(selections, 0));
        app.Tick();
    }
}
