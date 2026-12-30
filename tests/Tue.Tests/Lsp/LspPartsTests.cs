using System.Diagnostics;
using System.Text.Json;
using Tue.Lsp;
using Tue.Settings;
using Tue.Text;

namespace Tue.Tests.Lsp;

[TestClass]
public class LspPartsTests
{
    static string Here(string path) => Path.GetFullPath(OperatingSystem.IsWindows() ? "C:" + path : path);

    [TestMethod]
    [DataRow("/a/b.cs", "/a/b.cs")]
    [DataRow("/a b/100%/#1/日本語.cs", "/a%20b/100%25/%231/%E6%97%A5%E6%9C%AC%E8%AA%9E.cs")]
    [DataRow("/a/𠮟る+(1)&x=y.cs", "/a/%F0%A0%AE%9F%E3%82%8B%2B%281%29%26x%3Dy.cs")]
    public void Paths_survive_as_addresses(string path, string address)
    {
        var uri = DocumentUri.From(Here(path));
        Assert.AreEqual((OperatingSystem.IsWindows() ? "file:///c%3A" : "file://") + address, uri);
        Assert.AreEqual(Here(path), DocumentUri.ToPath(uri));
    }

    [TestMethod]
    public void Addresses_in_the_forms_of_other_programs_are_understood()
    {
        if (OperatingSystem.IsWindows())
        {
            foreach (var uri in (string[])["file:///C:/a%20b/c.cs", "file:///c:/a b/c.cs", "file:///c%3A/a%20b/c.cs", "FILE:///C%3a/a%20b//c.cs"]) Assert.AreEqual(@"C:\a b\c.cs", DocumentUri.ToPath(uri));
            Assert.AreEqual("file://server/share/a%20b.cs", DocumentUri.From(@"\\server\share\a b.cs"));
            Assert.AreEqual(@"\\server\share\a b.cs", DocumentUri.ToPath("file://server/share/a%20b.cs"));
        }
        else Assert.AreEqual("/a b/c.cs", DocumentUri.ToPath("file:///a b/c.cs"));
        foreach (var uri in (string[])["csharp:/metadata/x.cs", "untitled:1", "", "file://", "file:///%00"]) Assert.IsNull(DocumentUri.ToPath(uri), uri);
    }

    [TestMethod]
    public void Programs_come_only_from_absolute_folders_and_must_be_runnable()
    {
        var root = Directory.CreateTempSubdirectory("tue-").FullName;
        var (before, name) = (Programs.SearchPath, OperatingSystem.IsWindows() ? "tool.cmd" : "tool");
        try
        {
            foreach (var folder in (string[])["plain", "good", "later"]) Directory.CreateDirectory(Path.Combine(root, folder));
            Directory.CreateDirectory(Path.Combine(root, "plain", "tool.exe"));
            File.WriteAllText(Path.Combine(root, "plain", "tool"), "");
            foreach (var folder in (string[])["good", "later"])
            {
                File.WriteAllText(Path.Combine(root, folder, name), "");
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(Path.Combine(root, folder, name), UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }
            var good = Path.Combine(root, "good", name);
            Programs.SearchPath = string.Join(Path.PathSeparator, ["", ".", "good", Path.Combine(root, "missing"), Path.Combine(root, "plain"), Path.Combine(root, "good"), Path.Combine(root, "later")]);
            Assert.AreEqual(good, Programs.Find("tool"));
            Assert.AreEqual(good, Programs.Find(Path.Combine(root, "good", "tool")));
            Assert.IsNull(Programs.Find("other"));
            Assert.IsNull(Programs.Find(Path.Combine("good", "tool")));
            Programs.SearchPath = $".{Path.PathSeparator}good";
            Assert.IsNull(Programs.Find("tool"));
        }
        finally { Programs.SearchPath = before; Directory.Delete(root, true); }
    }

    [TestMethod]
    public void A_broken_link_on_the_path_does_not_hide_a_program_behind_it()
    {
        var root = Directory.CreateTempSubdirectory("tue-").FullName;
        var (before, name) = (Programs.SearchPath, OperatingSystem.IsWindows() ? "tool.cmd" : "tool");
        try
        {
            var (broken, later) = (Path.Combine(root, "broken"), Path.Combine(root, "later"));
            Directory.CreateDirectory(broken);
            Directory.CreateDirectory(later);
            try { File.CreateSymbolicLink(Path.Combine(broken, name), Path.Combine(root, "nowhere", name)); }
            catch (Exception e) when (OperatingSystem.IsWindows() && e is IOException or UnauthorizedAccessException)
            {
                Assert.Inconclusive("Links need a privilege on Windows.");
            }
            var good = Path.Combine(later, name);
            File.WriteAllText(good, "");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(good, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            Programs.SearchPath = string.Join(Path.PathSeparator, [broken, later]);
            Assert.AreEqual(good, Programs.Find("tool"));
        }
        finally { Programs.SearchPath = before; Directory.Delete(root, true); }
    }

    [TestMethod]
    [DataRow("7.0.2", "tsc")]
    [DataRow("7.1.0-dev.20261201.1", "tsc")]
    [DataRow("10.0.0", "tsc")]
    [DataRow("6.0.3", "typescript-language-server")]
    [DataRow("", "typescript-language-server")]
    public async Task TypeScript_itself_is_the_server_unless_it_is_too_old(string version, string expected)
    {
        var root = Directory.CreateTempSubdirectory("tue-").FullName;
        var before = Programs.SearchPath;
        try
        {
            foreach (var program in (string[])["tsc", "typescript-language-server"])
            {
                var path = Path.Combine(root, OperatingSystem.IsWindows() ? program + ".cmd" : program);
                File.WriteAllText(path, OperatingSystem.IsWindows() ? $"@echo Version {version}\r\n" : $"#!/bin/sh\necho \"Version {version}\"\n");
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }
            Programs.SearchPath = root;
            var found = await ServerCatalog.FindAsync(Merged("{}").Servers.Where(server => server.LanguageOf("a.ts") is not null), root);
            Assert.AreEqual(expected, found?.Definition.Name);
            // Who names a program in the settings knows what it is.
            found = await ServerCatalog.FindAsync(Merged("""{ "tsc": { "command": ["tsc", "--lsp", "--stdio"] } }""").Servers.Where(server => server.LanguageOf("a.ts") is not null), root);
            Assert.AreEqual("tsc", found?.Definition.Name);
        }
        finally { Programs.SearchPath = before; await DeleteAsync(root); }
    }

    /// <summary>Tries again while a program that was just stopped still holds the folder that it ran in. Windows does not let go of it at once.</summary>
    static async Task DeleteAsync(string folder)
    {
        const int sharingViolation = unchecked((int)0x80070020);
        for (var since = Stopwatch.StartNew(); ; await Task.Delay(50))
        {
            try { Directory.Delete(folder, true); return; }
            catch (IOException e) when (e.HResult == sharingViolation && since.Elapsed < TimeSpan.FromSeconds(5)) { }
        }
    }

    static (IReadOnlyList<ServerDefinition> Servers, string? Error) Merged(string servers)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "lsp": { "servers": {{servers}} } }""");
        try
        {
            var (settings, error) = SettingsFile.Load(path);
            Assert.IsNull(error);
            return ServerCatalog.Merge(settings!.Lsp);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void Settings_replace_the_parts_of_a_built_in_server_that_they_state()
    {
        var (servers, error) = Merged("""{ "csharp-ls": {}, "pyright": { "env": { "PYTHONPATH": "/src", "EMPTY": "" }, "settings": { "python": { "analysis": { "typeCheckingMode": "strict" } } } }, "mine": { "command": ["my-server", "--x"], "languages": { ".MY": "my", "Makefile": "make" } } }""");
        Assert.IsNull(error);
        Assert.AreEqual("csharp-ls", servers.First(s => s.LanguageOf("a.cs") is not null).Name);
        var pyright = servers.Single(s => s.Name == "pyright");
        CollectionAssert.AreEqual(new[] { "pyright-langserver", "--stdio" }, pyright.Command.ToArray());
        Assert.AreEqual("python", pyright.LanguageOf("/x/a.PY"));
        Assert.AreEqual("/src", pyright.Env!["PYTHONPATH"]);
        Assert.AreEqual("", pyright.Env["EMPTY"]);
        Assert.IsTrue(pyright.RunsLike(pyright with { Env = new Dictionary<string, string> { ["EMPTY"] = "", ["PYTHONPATH"] = "/src" } }));
        Assert.IsFalse(pyright.RunsLike(pyright with { Env = new Dictionary<string, string> { ["PYTHONPATH"] = "/other", ["EMPTY"] = "" } }));
        Assert.IsFalse(pyright.RunsLike(pyright with { Env = null }));
        Assert.AreEqual("strict", (string?)ServerCatalog.Section(pyright.Settings, "python.analysis")!["typeCheckingMode"]);
        Assert.IsNull(ServerCatalog.Section(pyright.Settings, "python.missing.deep"));
        var mine = servers.Single(s => s.Name == "mine");
        Assert.IsNull(mine.Env);
        Assert.IsTrue(mine.RunsLike(mine with { Env = new Dictionary<string, string>() }));
        Assert.AreEqual("my", mine.LanguageOf("a.my"));
        Assert.AreEqual("make", mine.LanguageOf("/x/Makefile"));
        Assert.IsNull(mine.LanguageOf("Makefile.txt"));
    }

    [TestMethod]
    [DataRow("""{ "x": null }""")]
    [DataRow("""{ "x": {} }""")]
    [DataRow("""{ "x": { "command": ["x"] } }""")]
    [DataRow("""{ "x": { "languages": { ".x": "x" } } }""")]
    [DataRow("""{ "x": { "command": [], "languages": { ".x": "x" } } }""")]
    [DataRow("""{ "x": { "command": [null], "languages": { ".x": "x" } } }""")]
    [DataRow("""{ "x": { "command": ["./x"], "languages": { ".x": "x" } } }""")]
    [DataRow("""{ "x": { "command": ["x"], "languages": { ".x": null } } }""")]
    [DataRow("""{ "x": { "command": ["x"], "languages": {} } }""")]
    [DataRow("""{ "x": { "command": ["x"], "languages": { ".x": "x" }, "env": { "": "1" } } }""")]
    [DataRow("""{ "x": { "command": ["x"], "languages": { ".x": "x" }, "env": { "A": null } } }""")]
    [DataRow("""{ "pyright": { "env": { "": "1" } } }""")]
    [DataRow("""{ "pyright": { "env": { "A": null } } }""")]
    [DataRow("""{ "pyright": { "settings": 1 } }""")]
    public void A_wrong_entry_is_left_out_and_explained(string servers)
    {
        var (merged, error) = Merged(servers);
        Assert.Contains("lsp.servers.", error!);
        Assert.IsFalse(merged.Any(s => s.Name == "x"));
        Assert.IsTrue(merged.Any(s => s.Name == "roslyn"));
    }

    static TextEdit Edit(int line, int from, int toLine, int to, string text) => new(new(new(line, from), new(toLine, to)), text);

    static string Applied(string text, params TextEdit[] edits)
    {
        var buffer = new TextBuffer(text);
        TextEdits.Apply(buffer, default, TextEdits.Fit(buffer.Lines, edits));
        var result = buffer.GetText();
        buffer.Undo();
        Assert.AreEqual(text, buffer.GetText(), "one undo step");
        return result;
    }

    [TestMethod]
    public void Edits_apply_in_any_order()
    {
        Assert.AreEqual("AB\n日bc", Applied("a\nbc", Edit(1, 0, 1, 0, "日"), Edit(0, 0, 0, 1, "AB")));
        Assert.AreEqual("12x", Applied("a", Edit(0, 0, 0, 1, "x"), Edit(0, 0, 0, 0, "1"), Edit(0, 0, 0, 0, "2")));
        Assert.AreEqual("x\n", Applied("a\nb\n", Edit(0, 0, 3, 0, "x\r\n")));
        Assert.AreEqual("a!\nb", Applied("a\nb", Edit(0, 99, 0, 99, "!")));
    }

    [TestMethod]
    public void Edits_that_do_not_fit_are_refused()
    {
        void Refused(string text, params TextEdit[] edits) => Assert.ThrowsExactly<IOException>(() => Applied(text, edits));
        Refused("abc", Edit(0, 0, 0, 2, ""), Edit(0, 1, 0, 3, ""));
        Refused("abc", Edit(2, 0, 2, 0, "x"));
        Refused("abc", Edit(1, 1, 1, 1, "x"));
        Refused("𠮟", Edit(0, 1, 0, 1, "x"));
    }
}
