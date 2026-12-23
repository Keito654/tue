using System.Text.Json;
using CsTtt.Settings;

namespace CsTtt.Tests.App;

/// <summary>Keeps docs/reference.md complete.</summary>
[TestClass]
public class ReferenceTests
{
    static string Reference()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "CsTtt.slnx"))) folder = Path.GetDirectoryName(folder)!;
        return File.ReadAllText(Path.Combine(folder, "docs", "reference.md"));
    }

    static void AssertHas(IEnumerable<string> rows)
    {
        var reference = Reference();
        var missing = rows.Where(row => !reference.Contains(row, StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.IsEmpty(missing, $"Missing in docs/reference.md:\n{string.Join('\n', missing)}");
    }

    [TestMethod]
    public void Lists_every_shortcut()
    {
        using var app = new TestApp();
        var commands = app.Workbench.Commands;
        AssertHas(from command in commands.All
                  where !command.Id.StartsWith("menu.")
                  let shortcut = commands.ShortcutOf(command.Id)
                  where shortcut is not null
                  select $"| {shortcut} | {command.LabelMarkup!.TrimEnd('…')} |");
    }

    [TestMethod]
    public void Lists_every_setting_with_its_default()
    {
        using var app = new TestApp();
        app.Workbench.OpenSettings();
        using var defaults = JsonDocument.Parse(app.Text);
        AssertHas(from section in defaults.RootElement.EnumerateObject()
                  from setting in section.Value.EnumerateObject()
                  select $"| `{section.Name}.{setting.Name}` | `{setting.Value.GetRawText()}` |");
    }
}
