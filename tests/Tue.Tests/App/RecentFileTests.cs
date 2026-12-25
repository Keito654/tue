using Tue.Settings;

namespace Tue.Tests.App;

[TestClass]
public class RecentFileTests
{
    [TestMethod]
    public void All_that_end_at_the_same_moment_are_remembered()
    {
        const int windows = 6;
        for (var round = 0; round < 10; round++)
        {
            using var app = new TestApp((".settings/state.json", """{ "recentCommands": ["file.save"], "recentFiles": ["/old/a.txt", "/old/b.txt"] }"""));
            var path = app.PathOf(".settings/state.json");
            using var together = new Barrier(windows);

            Task.WaitAll([.. Enumerable.Range(0, windows).Select(window => Task.Factory.StartNew(() =>
            {
                together.SignalAndWait();
                RecentFile.Add(path, [$"command.{window}"], [$"/new/{window}.txt"], [$"/folder/{window}"]);
            }, TaskCreationOptions.LongRunning))]);

            var recent = RecentFile.Load(path);
            CollectionAssert.AreEquivalent(new[] { "/old/a.txt", "/old/b.txt" }.Concat(Enumerable.Range(0, windows).Select(window => $"/new/{window}.txt")).ToArray(), recent.RecentFiles);
            CollectionAssert.AreEquivalent(Enumerable.Range(0, windows).Select(window => $"/folder/{window}").ToArray(), recent.RecentFolders);
            CollectionAssert.AreEquivalent(Enumerable.Range(0, windows).Select(window => $"command.{window}").Append("file.save").ToArray(), recent.RecentCommands);
            CollectionAssert.AreEqual(new[] { "/old/a.txt", "/old/b.txt" }, recent.RecentFiles[^2..], "What is new comes first.");
            CollectionAssert.AreEqual(new[] { "state.json", "state.json.lock" }, Directory.GetFiles(app.PathOf(".settings")).Select(Path.GetFileName).Order().ToArray());
        }
    }

    [TestMethod]
    public void Everything_is_remembered_while_others_read_the_file()
    {
        using var app = new TestApp((".settings/state.json", "{ }"));
        var path = app.PathOf(".settings/state.json");
        var isDone = false;
        var reading = Task.Factory.StartNew(() =>
        {
            for (; !Volatile.Read(ref isDone); Thread.Sleep(2)) RecentFile.Load(path);
        }, TaskCreationOptions.LongRunning);

        var files = Enumerable.Range(0, 60).Select(i => $"/new/{i}.txt").ToArray();
        foreach (var file in files) RecentFile.Add(path, [], [file], []);
        Volatile.Write(ref isDone, true);
        reading.Wait();

        CollectionAssert.AreEqual(files.Reverse().ToArray(), RecentFile.Load(path).RecentFiles);
    }
}
