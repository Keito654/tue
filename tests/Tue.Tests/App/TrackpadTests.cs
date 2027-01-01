namespace Tue.Tests.App;

[TestClass]
public class TrackpadTests
{
    const int Up = 64, Down = 65, Left = 66, Right = 67;

    [TestMethod]
    [DataRow("explorer", "05.txt")]
    [DataRow("editor", "line 5")]
    [DataRow("tabs", "01.txt")]
    [DataRow("settings", "[x]")]
    [DataRow("menu", "コマンドパレット")]
    public void Fingers_that_drift_sideways_do_not_scroll(string place, string under)
    {
        using var app = new TestApp(100, 14, [.. Enumerable.Range(0, 40).Select(i => ($"{i:00}.txt", string.Concat(Enumerable.Range(0, 100).Select(line => $"line {line}\n"))))]);
        switch (place)
        {
            case "explorer": app.Press("ctrl+k e"); break;
            case "editor": app.Open("00.txt"); break;
            case "tabs":
                app.Workbench.Commands["sidebar.toggle"].Run();
                for (var i = 0; i < 20; i++) app.Open($"{i:00}.txt");
                app.Open("00.txt");
                break;
            case "settings": app.Press("ctrl+k ,"); break;
            case "menu": app.Press("alt+v"); break;
        }
        var (x, y) = app.Find(under);
        var start = app.Screen;
        string After(int report)
        {
            app.Type($"\e[<{report};{x + 1};{y + 1}M");
            return app.Screen;
        }

        var scrolled = After(Down);
        Assert.AreNotEqual(start, scrolled);
        Assert.AreEqual(scrolled, After(Left));
        Assert.AreEqual(scrolled, After(Right));
        Assert.AreEqual(start, After(Up));
    }
}
