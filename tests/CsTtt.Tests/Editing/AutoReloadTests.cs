using CsTtt.Tests.SourceControl;

namespace CsTtt.Tests.Editing;

[TestClass]
public class AutoReloadTests
{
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
