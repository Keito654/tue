using System.Text;
using CsTtt.Text;

namespace CsTtt.Tests.Text;

[TestClass]
public class TextFileTests
{
    string _folder = "";

    [TestInitialize] public void Create() => _folder = Directory.CreateTempSubdirectory("cs-ttt-").FullName;
    [TestCleanup] public void Delete() => Directory.Delete(_folder, true);

    [TestMethod]
    [DataRow("a\r\nb\r\n", false)]
    [DataRow("日本語\nが\n", true)]
    [DataRow("", false)]
    [DataRow("no newline at the end", false)]
    public void Saving_an_unchanged_file_keeps_every_byte(string text, bool bom)
    {
        var path = Path.Combine(_folder, "a.txt");
        byte[] bytes = [.. bom ? Encoding.UTF8.GetPreamble() : [], .. Encoding.UTF8.GetBytes(text)];
        File.WriteAllBytes(path, bytes);
        var (lines, format, _) = TextFile.Load(path);
        TextFile.Save(path, lines, format);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(path));
    }

    [TestMethod]
    public void Binary_and_other_encodings_are_refused()
    {
        var path = Path.Combine(_folder, "a.bin");
        foreach (var bytes in (byte[][])[[1, 0, 2], [0x93, 0xFA, 0x96, 0x7B]])
        {
            File.WriteAllBytes(path, bytes);
            Assert.ThrowsExactly<NotTextException>(() => TextFile.Load(path));
        }
    }

    [TestMethod]
    public void Saving_keeps_links_and_permissions()
    {
        if (OperatingSystem.IsWindows()) return;
        var (target, link) = (Path.Combine(_folder, "run.sh"), Path.Combine(_folder, "link"));
        File.WriteAllText(target, "old");
        File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.CreateSymbolicLink(link, target);
        TextFile.Save(link, ["new"], TextFormat.Default);
        Assert.AreEqual("new", File.ReadAllText(target));
        Assert.IsNotNull(new FileInfo(link).LinkTarget);
        Assert.IsTrue(File.GetUnixFileMode(target).HasFlag(UnixFileMode.UserExecute));
        Assert.HasCount(2, Directory.GetFileSystemEntries(_folder));
    }
}
