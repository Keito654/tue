using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Tue.App;
using Tue.Text;

namespace Tue.Tests.App;

[TestClass]
public class SingleInstanceTests
{
    [TestMethod]
    public void Relative_target_with_line_and_column_opens_in_existing_window()
    {
        using var app1 = new TestApp(("sub/a.txt", "first\nsecond"));
        using var host1 = SingleInstance.Host(app1.Workbench);

        var reused = SingleInstance.TryOpenInExisting(app1.Workbench.SettingsPath, app1.PathOf("sub"), ["a.txt:2:3"]);

        Assert.IsTrue(reused);
        app1.WaitFor(() => app1.Workbench.ActiveEditor is not null, "opened sub/a.txt");
        Assert.AreEqual(app1.PathOf(Path.Combine("sub", "a.txt")), app1.Editor.Document.Path);
        Assert.AreEqual("first\nsecond", app1.Text);
        Assert.AreEqual(new Position(1, 2), app1.Editor.Caret);
    }

    [TestMethod]
    public void Deepest_matching_root_receives_forwarded_files()
    {
        using var app1 = new TestApp(("top.txt", "top content"), ("sub/b.txt", "sub content"));
        using var app2 = new ThreadedApp();
        app2.Run(a => a.Workbench.OpenFolder(app1.PathOf("sub")));
        var settingsPath = app1.Workbench.SettingsPath;
        using var host1 = SingleInstance.Host(app1.Workbench, settingsPath);
        using var host2 = app2.Get(a => SingleInstance.Host(a.Workbench, settingsPath));

        Assert.IsTrue(SingleInstance.TryOpenInExisting(settingsPath, app1.Root, ["sub/b.txt"]));
        app2.Run(a => a.WaitFor(() => a.Workbench.ActiveEditor is not null, "opened b.txt in deeper instance"));
        Assert.AreEqual("sub content", app2.Get(a => a.Text));
        Assert.IsNull(app1.Workbench.ActiveEditor);

        Assert.IsTrue(SingleInstance.TryOpenInExisting(settingsPath, app1.PathOf("sub"), ["../top.txt"]));
        app1.WaitFor(() => app1.Workbench.ActiveEditor is not null, "opened top.txt in parent instance");
        Assert.AreEqual("top content", app1.Text);
        Assert.AreEqual("b.txt", app2.Get(a => a.Workbench.ActiveTab!.Title));
    }

    [TestMethod]
    public void Stale_discovery_files_are_cleaned_up_and_do_not_block_live_instances()
    {
        using var app1 = new TestApp(("sub/a.txt", "live text"));
        var settingsPath = app1.Workbench.SettingsPath;
        var instancesDir = Path.Combine(Path.GetDirectoryName(settingsPath)!, "instances");
        Directory.CreateDirectory(instancesDir);

        var deadPidFile = Path.Combine(instancesDir, "99999999-stale.json");
        File.WriteAllText(deadPidFile, $$"""{"pid":99999999,"root":{{JsonSerializer.Serialize(app1.Root)}},"endpoint":"/tmp/nonexistent-tue.sock"}""");

        Assert.IsFalse(SingleInstance.TryOpenInExisting(settingsPath, app1.Root, ["sub/a.txt"]));
        Assert.IsFalse(File.Exists(deadPidFile));

        File.WriteAllText(deadPidFile, $$"""{"pid":99999999,"root":{{JsonSerializer.Serialize(app1.PathOf("sub"))}},"endpoint":"/tmp/nonexistent-tue.sock"}""");
        var brokenSocketFile = Path.Combine(instancesDir, $"{Environment.ProcessId}-broken.json");
        var brokenEndpoint = OperatingSystem.IsWindows() ? "tue-nonexistent-broken" : "/tmp/nonexistent-broken-tue.sock";
        File.WriteAllText(brokenSocketFile, $$"""{"pid":{{Environment.ProcessId}},"root":{{JsonSerializer.Serialize(app1.PathOf("sub"))}},"endpoint":{{JsonSerializer.Serialize(brokenEndpoint)}}}""");

        using var host1 = SingleInstance.Host(app1.Workbench, settingsPath);

        Assert.IsTrue(SingleInstance.TryOpenInExisting(settingsPath, app1.PathOf("sub"), ["a.txt"]));
        Assert.IsFalse(File.Exists(deadPidFile));
        Assert.IsFalse(File.Exists(brokenSocketFile));
        app1.WaitFor(() => app1.Workbench.ActiveEditor is not null, "opened a.txt after cleaning stale records");
        Assert.AreEqual("live text", app1.Text);
    }

    [TestMethod]
    public void Changing_root_updates_the_advertised_folder_and_disposing_unregisters()
    {
        using var app1 = new TestApp(("first/a.txt", "from first"), ("second/b.txt", "from second"));
        app1.Workbench.OpenFolder(app1.PathOf("first"));
        var settingsPath = app1.Workbench.SettingsPath;
        var host1 = SingleInstance.Host(app1.Workbench, settingsPath);

        Assert.IsFalse(SingleInstance.TryOpenInExisting(settingsPath, app1.PathOf("second"), ["b.txt"]));

        app1.Workbench.OpenFolder(app1.PathOf("second"));

        Assert.IsFalse(SingleInstance.TryOpenInExisting(settingsPath, app1.PathOf("first"), ["a.txt"]));
        Assert.IsTrue(SingleInstance.TryOpenInExisting(settingsPath, app1.PathOf("second"), ["b.txt"]));
        app1.WaitFor(() => app1.Workbench.ActiveEditor is not null, "opened b.txt after folder change");
        Assert.AreEqual("from second", app1.Text);

        host1.Dispose();
        Assert.IsFalse(SingleInstance.TryOpenInExisting(settingsPath, app1.PathOf("second"), ["b.txt"]));
    }

    [TestMethod]
    public void Folder_only_switches_root_while_folder_plus_file_keeps_root_and_tie_prefers_most_recent()
    {
        using var app1 = new TestApp(("sub/a.txt", "hello"));
        using var app2 = new ThreadedApp();
        app2.Run(a => a.Workbench.OpenFolder(app1.Root));
        var settingsPath = app1.Workbench.SettingsPath;
        using var host1 = SingleInstance.Host(app1.Workbench, settingsPath);
        using var host2 = app2.Get(a => SingleInstance.Host(a.Workbench, settingsPath));

        Assert.IsTrue(SingleInstance.TryOpenInExisting(settingsPath, app1.Root, ["sub", "sub/a.txt"]));
        app2.Run(a => a.WaitFor(() => a.Workbench.ActiveEditor is not null, "opened sub/a.txt in more recent instance"));
        Assert.AreEqual(app1.Root, app2.Get(a => a.Workbench.Root));
        Assert.IsNull(app1.Workbench.ActiveEditor);

        Assert.IsTrue(SingleInstance.TryOpenInExisting(settingsPath, app1.Root, ["sub"]));
        app2.Run(a => a.WaitFor(() => a.Workbench.Root == app1.PathOf("sub"), "switched folder to sub"));
    }

    [TestMethod]
    public void Resolve_target_keeps_pull_request_urls_and_resolves_relative_positions()
    {
        using var app = new TestApp(("sub/a.cs", "code"));
        const string pr = "https://github.com/octo/app/pull/42";
        Assert.AreEqual(pr, Features.ResolveTarget(app.Root, pr));
        Assert.AreEqual(app.PathOf(Path.Combine("sub", "a.cs")) + ":10:5", Features.ResolveTarget(app.PathOf("sub"), "a.cs:10:5"));
    }

    [TestMethod]
    public void Cli_flags_and_reuse_window_setting_follow_precedence_and_forward_from_child_process()
    {
        Assert.IsTrue(SingleInstance.ShouldReuse(reuseFlag: true, newWindowFlag: false, () => false, targetCount: 0));
        Assert.IsFalse(SingleInstance.ShouldReuse(reuseFlag: false, newWindowFlag: false, () => true, targetCount: 0));
        Assert.IsTrue(SingleInstance.ShouldReuse(reuseFlag: false, newWindowFlag: false, () => true, targetCount: 1));
        Assert.IsFalse(SingleInstance.ShouldReuse(reuseFlag: false, newWindowFlag: false, () => false, targetCount: 1));
        Assert.IsFalse(SingleInstance.ShouldReuse(reuseFlag: true, newWindowFlag: true, () => true, targetCount: 1));

        using var app = new TestApp((".settings/settings.json", """{ "editor": { "reuseWindow": true } }"""), ("sub/a.txt", "line1\nline2"), ("sub/b.txt", "via setting"));
        using var host = SingleInstance.Host(app.Workbench);

        var (helpExit, helpOut) = RunCli(app.Root, "--help");
        Assert.AreEqual(0, helpExit);
        StringAssert.Contains(helpOut, "--reuse, -r");
        StringAssert.Contains(helpOut, "--new-window, -n");

        var (flagExit, _) = RunCli(app.PathOf("sub"), "--config", app.Workbench.SettingsPath, "-r", "a.txt:2:4");
        Assert.AreEqual(0, flagExit);
        app.WaitFor(() => app.Workbench.ActiveEditor is not null, "opened a.txt from child tue -r");
        Assert.AreEqual(new Position(1, 3), app.Editor.Caret);

        var (settingExit, _) = RunCli(app.PathOf("sub"), "--config", app.Workbench.SettingsPath, "b.txt");
        Assert.AreEqual(0, settingExit);
        app.WaitFor(() => app.Workbench.ActiveTab?.Title == "b.txt", "opened b.txt via editor.reuseWindow");
        Assert.AreEqual("via setting", app.Text);
    }

    static (int ExitCode, string Output) RunCli(string workingDirectory, params string[] args)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "tue.exe" : "tue");
        var info = new ProcessStartInfo(exe)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        Assert.IsTrue(process.WaitForExit(10_000), "Child tue process did not exit in time.");
        return (process.ExitCode, output);
    }

    sealed class ThreadedApp : IDisposable
    {
        readonly BlockingCollection<Action> _queue = [];
        readonly Thread _thread;
        TestApp _app = null!;

        public ThreadedApp(params (string Path, string Text)[] files)
        {
            _thread = new Thread(Loop) { IsBackground = true, Name = "SecondTestApp" };
            _thread.Start();
            Run(() => _app = new TestApp(files));
        }

        void Loop()
        {
            foreach (var work in _queue.GetConsumingEnumerable()) work();
        }

        public void Run(Action<TestApp> action) => Run(() => action(_app));

        public T Get<T>(Func<TestApp, T> func)
        {
            T result = default!;
            Run(() => result = func(_app));
            return result;
        }

        void Run(Action action)
        {
            using var done = new ManualResetEventSlim();
            Exception? failure = null;
            _queue.Add(() =>
            {
                try { action(); }
                catch (Exception e) { failure = e; }
                finally { done.Set(); }
            });
            done.Wait();
            if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        public void Dispose()
        {
            try { Run(() => _app.Dispose()); }
            finally
            {
                _queue.CompleteAdding();
                _thread.Join();
                _queue.Dispose();
            }
        }
    }
}
