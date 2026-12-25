using Tue.App;
using static Tue.Tests.Editing.MarkedText;

namespace Tue.Tests.Editing;

[TestClass]
public class FoldCommandTests
{
    const string Text = "a\n  b\n    c\n    d\n  e\n    f\n\ng\n  h\n    i";

    static TestApp At(int line, int column = 0)
    {
        var app = Opened(Text, keys: KeyEncoding.Kitty);
        app.Editor.GoTo(new(line, column));
        return app;
    }

    /// <summary>The first characters of the lines that show.</summary>
    static string Shown(TestApp app) => string.Concat(Enumerable.Range(0, app.Editor.Rows.Count).Select(row => app.Editor.Document.Buffer[app.Editor.Rows[row]].Trim()));

    [TestMethod]
    [DataRow(2, "ctrl+shift+[", "abefghi")]
    [DataRow(2, "ctrl+shift+[, ctrl+shift+[", "aghi")]
    [DataRow(2, "ctrl+shift+[, ctrl+shift+[, ctrl+shift+[", "aghi")]
    [DataRow(2, "ctrl+shift+[, ctrl+shift+]", "abcdefghi")]
    [DataRow(0, "ctrl+k ctrl+0, ctrl+shift+]", "abeg")]
    [DataRow(1, "ctrl+k ctrl+l", "abefghi")]
    [DataRow(1, "ctrl+k ctrl+l, ctrl+k ctrl+l", "abcdefghi")]
    [DataRow(0, "ctrl+k ctrl+[, ctrl+shift+]", "abeghi")]
    [DataRow(0, "ctrl+k ctrl+0, ctrl+k ctrl+]", "abcdefg")]
    [DataRow(0, "ctrl+k ctrl+shift+l, ctrl+shift+]", "abeghi")]
    [DataRow(0, "ctrl+k ctrl+shift+l, ctrl+k ctrl+shift+l", "abcdefghi")]
    [DataRow(0, "ctrl+k ctrl+0", "ag")]
    [DataRow(0, "ctrl+k ctrl+0, ctrl+k ctrl+j", "abcdefghi")]
    [DataRow(7, "ctrl+k ctrl+1", "aghi")]
    [DataRow(0, "ctrl+k 2", "abegh")]
    [DataRow(2, "ctrl+k ctrl+2", "abcdegh")]
    [DataRow(0, "ctrl+k ctrl+3", "abcdefghi")]
    public void Folds_and_unfolds(int line, string keys, string shown)
    {
        using var app = At(line);
        app.Press(keys.Split(", "));
        Assert.AreEqual(shown, Shown(app).Replace("\n", ""));
    }

    [TestMethod]
    public void Every_selection_folds_its_region()
    {
        using var app = Opened("a\n  b\nc\n  d|\ne\n  f|", keys: KeyEncoding.Kitty);
        app.Press("ctrl+shift+[");
        Assert.AreEqual("abce", Shown(app));
        app.Press("ctrl+shift+]");
        Assert.AreEqual("abcdef", Shown(app));
    }

    [TestMethod]
    public void Deep_and_long_texts_fold_at_once()
    {
        using var app = Opened(string.Join('\n', Enumerable.Range(0, 20_000).Select(i => new string(' ', i % 200) + "x")), keys: KeyEncoding.Kitty);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        app.Press("ctrl+k ctrl+7", "ctrl+k ctrl+0", "ctrl+k ctrl+j");
        app.Press("ctrl+end", "ctrl+shift+[", "ctrl+k ctrl+[");
        Assert.IsLessThan(3000, watch.ElapsedMilliseconds);
    }
}
