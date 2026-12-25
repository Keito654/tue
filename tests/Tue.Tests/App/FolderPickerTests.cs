using Tue.App;
using Tue.Files;
using Tue.Settings;

namespace Tue.Tests.App;

[TestClass]
public class FolderPickerTests
{
    static readonly (string, string)[] Files = [("src/app/main.go", ""), ("src/api/a.go", ""), ("docs/日本語/a.md", ""), (".git/HEAD", ""), ("a.txt", "one")];

    static TestApp Started(string recent = "[]")
        => new(100, 30, root => File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(root, ".settings")).FullName, "state.json"), $$"""{ "recentFolders": {{recent.Replace("ROOT", root.Replace("\\", "\\\\"))}} }"""), Files);

    [TestMethod]
    public void A_folder_can_be_chosen_without_typing_a_whole_path()
    {
        using var app = Started();
        app.Press("ctrl+o");
        foreach (var name in (string[])["..", "docs", "src", ".git"]) app.Find($"│  {name} ");
        app.Type("src");
        Assert.Contains("src を開く", app.Screen);
        // Tab goes on inside, and the names there are looked for by any part of them.
        app.Press("tab");
        app.Type("pp");
        Assert.DoesNotContain("│  api ", app.Screen);
        app.Press("tab", "enter");
        Assert.AreEqual(app.PathOf("src/app"), app.Workbench.Root);
        app.Press("ctrl+o", "right");
        app.ClickOn("..  ");
        app.Tick();
        Assert.AreEqual(app.PathOf("src"), app.Workbench.Root);
    }

    [TestMethod]
    public void Any_path_can_be_typed_and_also_leads_to_a_file()
    {
        using var app = Started();
        app.Press("ctrl+o");
        app.Type(app.PathOf("docs/日本語"));
        app.Press("enter");
        Assert.AreEqual(app.PathOf("docs/日本語"), app.Workbench.Root);
        app.Press("ctrl+o");
        app.Type("../../a.txt");
        app.Press("enter");
        Assert.AreEqual("one", app.Text);
        app.Press("ctrl+o");
        app.Type("no such folder/x");
        Assert.Contains("見つかりませんでした", app.Screen);
        app.Press("enter", "escape");
        Assert.AreEqual(app.PathOf("docs/日本語"), app.Workbench.Root);
    }

    [TestMethod]
    public void Folders_that_were_opened_before_come_first()
    {
        using var app = Started("""["ROOT/docs", "ROOT/gone"]""");
        app.Press("ctrl+o");
        Assert.DoesNotContain("gone", app.Screen);
        app.Press("enter");
        Assert.AreEqual(app.PathOf("docs"), app.Workbench.Root);
        // A part of the name finds them from anywhere, and the one from before is one Enter away.
        app.Press("ctrl+o");
        app.Type(Path.GetFileName(app.Root)[2..]);
        Assert.Contains("最近", app.Screen);
        app.Press("escape", "ctrl+o", "enter");
        Assert.AreEqual(app.Root, app.Workbench.Root);
        app.Press("ctrl+q");
        CollectionAssert.AreEqual(new[] { app.Root, app.PathOf("docs"), app.PathOf("gone") }, RecentFile.Load(app.PathOf(".settings/state.json")).RecentFolders);
    }
}
