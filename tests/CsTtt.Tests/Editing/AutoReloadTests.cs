using CsTtt.Tests.SourceControl;

namespace CsTtt.Tests.Editing;

[TestClass]
public class AutoReloadTests
{
    const string On = """{ "editor": { "autoReload": true } }""", Off = """{ "editor": { "autoReload": false } }""";

    /// <summary>Lets the workbench look at the disk once.</summary>
    static void WaitForTick(TestApp app)
    {
        var ticked = false;
        void Note() => ticked = true;
        app.Workbench.Tick += Note;
        app.WaitFor(() => ticked, "a tick");
        app.Workbench.Tick -= Note;
    }

    [TestMethod]
    public void An_open_file_follows_other_programs_by_default()
    {
        using var app = new TestApp((".settings/settings.json", "{}"), ("a.txt", "one"));
        app.Open("a.txt");
        app.Write("a.txt", "changed");
        app.WaitFor(() => app.Text == "changed", "the open file to follow");
        app.Write("b.tmp", "replaced");
        File.Move(app.PathOf("b.tmp"), app.PathOf("a.txt"), overwrite: true);
        app.WaitFor(() => app.Text == "replaced", "the open file to follow its replacement");
    }

    [TestMethod]
    public void Turned_off_the_file_stays_until_the_setting_is_turned_on()
    {
        using var app = new TestApp((".settings/settings.json", Off), ("a.txt", "one"));
        app.Open("a.txt");
        app.Write("a.txt", "changed");
        WaitForTick(app);
        Assert.AreEqual("one", app.Text);

        app.Open(".settings/settings.json");
        app.Press("ctrl+a");
        app.Driver.SendPaste(On);
        app.Press("ctrl+s", "ctrl+w");
        app.WaitFor(() => app.Text == "changed", "the open file to follow");
    }

    [TestMethod]
    [DataRow(On)]
    [DataRow(Off)]
    public void Unsaved_edits_are_kept_and_the_change_is_reported(string settings)
    {
        using var app = new TestApp((".settings/settings.json", settings), ("a.txt", "one"));
        app.Open("a.txt");
        app.Type("mine ");
        app.Write("a.txt", "changed");
        app.WaitForText("a.txt はディスク上で変更されました");
        Assert.AreEqual("mine one", app.Text);
    }

    [TestMethod]
    public void Turned_off_the_file_stays_when_git_runs_elsewhere()
    {
        using var app = Repo.Create((".settings/settings.json", Off), ("a.txt", "one\n"));
        app.Open("a.txt");
        app.WaitForText("main");
        app.Write("a.txt", "changed\n");
        app.Git("switch", "-qc", "elsewhere");
        app.WaitForText("elsewhere");
        Assert.AreEqual("one\n", app.Text);
    }

    [TestMethod]
    public void Turned_off_the_file_still_follows_what_is_done_here()
    {
        using var app = TestGit.AppWithCommit((".settings/settings.json", Off), ("a.txt", "one\n"));
        app.Write("a.txt", "changed\n");
        app.Open("a.txt");
        app.OpenChanges("M a.txt");
        app.Press("down", "d");
        app.WaitForText("元に戻せません");
        app.Press("enter");
        app.WaitFor(() => app.Text == "one\n", "the open file to follow");
    }

    [TestMethod]
    public void A_file_that_is_still_being_written_is_read_later()
    {
        // Elsewhere a file can be read while another program writes it.
        if (!OperatingSystem.IsWindows()) return;
        using var app = new TestApp(("a.txt", "one"));
        app.Open("a.txt");
        foreach (var text in new[] { "changed", "changed again" })
        {
            using (var writer = new StreamWriter(app.PathOf("a.txt")))
            {
                writer.Write(text);
                writer.Flush();
                app.WaitForText("cannot access");
                app.Workbench.Info("");
                WaitForTick(app);
                Assert.DoesNotContain("cannot access", app.Screen, "The error came twice.");
            }
            app.WaitFor(() => app.Text == text, "the open file to follow");
        }
    }
}
