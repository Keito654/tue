using Tue.App;
using Tue.Editing;

namespace Tue.Tests.App;

[TestClass]
public class OverlayTests
{
    [TestMethod]
    public void A_dialog_keeps_its_wide_characters_when_the_explorer_changes()
    {
        using var app = new TestApp(120, 30, ("a.txt", ""));
        for (var length = 24; length <= 35; length++)
        {
            var message = new string('名', length);
            app.Workbench.Choose(message, ("変更", () => { }));
            app.WaitFor(() => app.Screen.Contains(message), "the dialog");
            app.Write($"{length}.txt", "");
            app.Workbench.NotifyFilesChanged();
            app.WaitFor(() => app.Screen.Contains($"{length}.txt"), "the new file");
            Assert.Contains(message, app.Screen);
            app.Press("escape");
            app.WaitFor(() => !app.Screen.Contains(message), "the dialog to close");
        }
    }

    [TestMethod]
    public void A_list_over_the_text_keeps_the_wide_characters_beside_it()
    {
        using var app = new TestApp(("a.txt", "abcdef\n漢字漢字漢字漢字\n漢字漢字漢字漢字\n漢字漢字漢字漢字"));
        app.Open("a.txt");
        var list = new RowList { IsPopup = true, Count = () => 2, Draw = (buffer, row, area, style) => CellText.Write(buffer, area.X + 1, area.Y, $"item {row}", style) };
        app.Editor.ShowPopup(list, new(0, 5), 8);
        app.Tick();
        Assert.Contains("漢 │ item 0", app.Screen);
        list.Select(1);
        app.Tick();
        Assert.Contains("漢 │ item 0", app.Screen);
        Assert.Contains("漢 │ item 1", app.Screen);
    }
}
