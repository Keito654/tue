using Tue.App;
using Tue.Editing;

namespace Tue.Tests.App;

[TestClass]
public class WindowSizeTests
{
    /// <summary>What can be open, and the keys that go through it.</summary>
    static readonly (string Name, Action<TestApp> Open, string[] Keys)[] States =
    [
        ("editor", _ => { }, ["ctrl+end", "ctrl+home"]),
        ("find", app => { app.Press("ctrl+h"); app.Type("日本"); }, ["enter", "shift+enter"]),
        ("hint", app => app.Editor.CallHint = ("日本語(値: 整数, もう一つの値: 文字列)", (4, 9)), []),
        ("popup", app => app.Editor.ShowPopup(new RowList { IsPopup = true, Count = () => 30, Draw = (buffer, row, area, style) => CellText.Write(buffer, area.X, area.Y, CellText.Fit($"日本語の候補{row}", area.Width), style) }, new(3, 2), 24), []),
        ("split", app => { app.Workbench.Commands["tab.splitRight"].Run(); app.Workbench.Commands["tab.splitDown"].Run(); }, ["ctrl+end"]),
        ("menu", app => app.Press("alt+v"), ["end", "home", "up"]),
        ("settings in a split", app => { app.Press("ctrl+k ,"); app.Workbench.Commands["tab.splitRight"].Run(); }, ["end", "home"]),
        ("submenu", app => app.Press("alt+e", "down", "down", "down", "down", "down", "down", "down", "right"), ["end", "home"]),
        ("palette", app => app.Press("f1"), ["pagedown", "end", "home"]),
        ("keys", app => app.Workbench.Commands["view.keybindings"].Run(), ["pagedown", "end", "home"]),
        ("settings", app => app.Press("ctrl+k ,"), ["end", "home", "down"]),
        ("choice", app => { app.Press("ctrl+k ,"); app.ClickOn("外観"); app.Press("down", "enter"); }, ["end", "home"]),
        ("search", app => { app.Press("ctrl+k f"); app.Type("日本"); app.WaitFor(() => app.Screen.Contains(" 件"), "the matches"); app.Press("down"); }, ["end", "home"]),
        ("problems", app => app.Workbench.Commands["panel.problems"].Run(), []),
        ("problems on the right", app => { app.Workbench.Commands["panel.problems"].Run(); app.Workbench.Commands["panel.dockRight"].Run(); }, []),
        ("question", app => { app.Type("x"); app.Press("ctrl+w"); }, ["right", "left"]),
        ("folders", app => app.Press("ctrl+o"), ["pagedown", "end", "home"]),
        ("folders with a path", app => { app.Press("ctrl+o"); app.Type("日本"); app.Press("tab"); }, ["down", "up"]),
        ("menu by mouse", app => app.ClickOn("表示(V)"), ["end", "home", "up"]),
        ("context menu", app => app.Type("\e[<2;50;8M\e[<2;50;8m"), ["end", "home"]),
    ];

    public static IEnumerable<object[]> Names => States.Select(state => new object[] { state.Name });

    [TestMethod]
    [DynamicData(nameof(Names))]
    public void Any_window_can_be_drawn(string name)
    {
        var (_, open, keys) = States.Single(state => state.Name == name);
        using var app = new TestApp(100, 40, (".settings/settings.json", "{ }"), ("日本語の名前のフォルダ/日本語.md", ""), ("a.txt", string.Concat(Enumerable.Repeat("日本語の文章です。\n", 60))));
        app.Open("a.txt");
        open(app);
        app.Tick();
        var before = app.Screen;
        foreach (var rows in (int[])[40, 24, 12, .. Enumerable.Range(1, 9).Reverse()])
            foreach (var columns in (int[])[100, 80, 40, .. Enumerable.Range(1, 24).Reverse()])
            {
                try
                {
                    app.Resize(columns, rows);
                    app.Press(keys);
                }
                catch (Exception e) { throw new AssertFailedException($"{columns}x{rows}", e); }
                Assert.AreEqual("", app.HalfCharacters, $"{columns}x{rows}\n{app.Screen}");
            }
        app.Resize(100, 40);
        app.Press(keys);
        Assert.Contains("ファイル(F)", app.Screen);
        // A list closes in a window without a row for it, and the keys moved in most of the others.
        if (keys.Length == 0 && name != "popup" || name == "question") Assert.AreEqual(before, app.Screen);
    }
}
