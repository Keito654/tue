using Tue.App;
using static Tue.Tests.Editing.MarkedText;

namespace Tue.Tests.Editing;

[TestClass]
public class LineCommandTests
{
    static void Check(string before, string key, string after)
    {
        using var app = Opened(before, keys: KeyEncoding.Kitty);
        app.Press(key.Split(", "));
        Assert.AreEqual(after, app.Marked(), key);
        while (app.Editor.Document.Buffer.CanUndo) app.Press("ctrl+z");
        Assert.AreEqual(before.Replace("|", "").Replace("^", ""), app.Text, $"Undo of {key}");
    }

    [TestMethod]
    [DataRow("a|b\nc", "shift+alt+up", "a|b\nab\nc")]
    [DataRow("a|b\nc", "shift+alt+down", "ab\na|b\nc")]
    [DataRow("a|b\n^cd|", "shift+alt+down", "ab\na|b\ncd\n^cd|")]
    [DataRow("  ab|\nc", "ctrl+enter", "  ab\n  |\nc")]
    [DataRow("  ab|\nc|", "ctrl+shift+enter", "|\n  ab\n  |\nc")]
    [DataRow("a\nb|b\nc", "ctrl+shift+k", "a\nc|")]
    [DataRow("a|b\ncd", "ctrl+]", "    a|b\ncd")]
    [DataRow("    a|b\n    c|d", "ctrl+[", "a|b\nc|d")]
    [DataRow("a  \nb|b\t\n  ", "ctrl+k ctrl+x", "a\nb|b\n")]
    public void Changes_lines(string before, string key, string after) => Check(before, key, after);

    [TestMethod]
    [DataRow("a|b\ncd\nef", "ctrl+l", "^ab\n|cd\nef")]
    [DataRow("a|b\ncd\nef", "ctrl+l, ctrl+l", "^ab\ncd\n|ef")]
    [DataRow("ab\nc^d\ne|f", "ctrl+l", "ab\n^cd\nef|")]
    [DataRow("a|b\ncd\ne|f", "ctrl+l", "^ab\n|cd\n^ef|")]
    public void Selects_lines(string before, string key, string after) => Check(before, key, after);

    [TestMethod]
    public void Copied_lines_leave_folds_where_they_were()
    {
        using var app = Opened("if {\n    x\n}\ny|");
        app.Press("ctrl+home", "ctrl+k [", "ctrl+end", "shift+alt+down");
        Assert.AreEqual("if {\n    x\n}\ny\ny|", app.Marked());
        Assert.AreEqual(0, app.Editor.Folds.Hiding(1)?.Start);
    }
}
