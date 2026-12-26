using Tue.App;
using Tue.Editing;
using Tue.Settings;

namespace Tue.Tests.App;

[TestClass]
public class IconTests
{
    static readonly AppearanceSettings NerdFont = new() { Icons = IconSet.NerdFont };

    [TestCleanup]
    public void Reset() => Icons.Use(new());

    [TestMethod]
    [DataRow("Program.CS", "\U000F031B")]
    [DataRow("app.ts", "\uE628")]
    [DataRow("app.test.ts", "\uF499")]
    [DataRow("package.json", "\uE71E")]
    [DataRow(".gitignore", "\uE702")]
    [DataRow("読んで.日本語", "\uF4A5")]
    public void A_file_has_the_icon_of_its_name_or_its_ending(string name, string glyph)
    {
        Icons.Use(NerdFont);
        Assert.AreEqual(glyph, Icons.OfFile(name)?.Glyph);
        Icons.Use(new());
        Assert.IsNull(Icons.OfFile(name));
    }

    [TestMethod]
    public void A_folder_shows_whether_it_is_open_unless_its_name_has_an_icon()
    {
        Icons.Use(NerdFont);
        Assert.AreNotEqual(Icons.OfFolder("src", isOpen: true), Icons.OfFolder("src", isOpen: false));
        Assert.AreEqual(Icons.OfFolder("Docs", isOpen: true), Icons.OfFolder("docs", isOpen: false));
    }

    [TestMethod]
    public void An_override_wins_over_both_sets_and_the_rest_stays()
    {
        foreach (var icons in Enum.GetValues<IconSet>())
        {
            Assert.IsNull(Icons.Use(new() { Icons = icons, Overrides = new() { ["chevron-right"] = "»" } }));
            Assert.AreEqual("»", Icons.ChevronRight);
            Assert.AreEqual("✕", Icons.Close);
        }
    }

    [TestMethod]
    [DataRow("close", "ab")]
    [DataRow("close", "日")]
    [DataRow("close", "")]
    [DataRow("close", "\n")]
    public void An_override_that_would_break_the_layout_is_named_and_not_used(string name, string glyph)
    {
        StringAssert.Contains(Icons.Use(new() { Overrides = new() { ["no-such-icon"] = "x", [name] = glyph } }), $": {name} ");
        Assert.AreEqual("✕", Icons.Close);
    }

    [TestMethod]
    public void Every_icon_takes_one_cell()
    {
        foreach (var icons in Enum.GetValues<IconSet>())
        {
            Icons.Use(new() { Icons = icons });
            foreach (var field in typeof(Icons).GetFields()) Assert.AreEqual(1, CellText.WidthOf(field.GetValue(null)!.ToString()), field.Name);
        }
        using var file = new StreamReader(typeof(Icons).Assembly.GetManifestResourceStream("file-icons.txt")!);
        foreach (var line in file.ReadToEnd().Split('\n').Where(line => line.Length > 0 && line[0] is not ('#' or '[')))
            Assert.AreEqual(1, CellText.WidthOf(char.ConvertFromUtf32(Convert.ToInt32(line.Split(' ')[0], 16))), line);
    }
}
