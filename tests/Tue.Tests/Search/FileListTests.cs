using Tue.Files;
using Tue.Tests.SourceControl;

namespace Tue.Tests.Search;

[TestClass]
public class FileListTests
{
    readonly string _root = Directory.CreateTempSubdirectory("tue-").FullName;

    [TestCleanup]
    public void Cleanup() => FileOperations.Delete(_root);

    [TestMethod]
    [DataRow(false, false, ".gitignore,.hidden/a.txt", "log.txt,obj/o.txt")]
    [DataRow(true, false, "", "log.txt,obj/o.txt")]
    [DataRow(false, true, ".gitignore,.hidden/a.txt", "")]
    [DataRow(true, true, "", "")]
    public async Task Leaves_out_what_the_settings_say(bool showHidden, bool showIgnored, string hidden, string ignored)
    {
        string[] files = [".gitignore", ".hidden/a.txt", "log.txt", "obj/o.txt", "src/deep/日本 語.txt", "z.txt"];
        foreach (var file in files) Write(file, file == ".gitignore" ? "log.txt\nobj/\n" : "x");
        TestGit.Run(_root, "init", "-q");
        var expected = files.Except(hidden.Split(',')).Except(ignored.Split(','));
        Assert.AreSequenceEqual(expected.Order(StringComparer.Ordinal), (await FileList.ReadAsync(_root, showHidden, showIgnored)).Names.Order(StringComparer.Ordinal));
    }

    [TestMethod]
    public async Task Works_without_git_and_without_files()
    {
        Assert.IsEmpty((await FileList.ReadAsync(_root, false, false)).Names);
        Write("a/b.txt", "x");
        Assert.AreSequenceEqual(["a/b.txt"], (await FileList.ReadAsync(_root, false, false)).Names);
    }

    void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_root, path))!);
        File.WriteAllText(Path.Combine(_root, path), text);
    }
}
