using System.Text.Json;
using Tue.App;
using Tue.Settings;

namespace Tue.Tests.App;

[TestClass]
public class ReferenceTests
{
    static string Reference()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Tue.slnx"))) folder = Path.GetDirectoryName(folder)!;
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
        AssertHas(RowsOf(defaults.RootElement, ""));
    }

    [TestMethod]
    public void Lists_every_icon() => AssertHas(Icon.Names.Select(name => $"`{name}`"));

    static IEnumerable<string> RowsOf(JsonElement section, string prefix)
        => section.EnumerateObject().SelectMany(setting => setting.Value is { ValueKind: JsonValueKind.Object } inner && inner.EnumerateObject().Any()
            ? RowsOf(inner, $"{prefix}{setting.Name}.")
            : [$"| `{prefix}{setting.Name}` | `{setting.Value.GetRawText()}` |"]);
}
