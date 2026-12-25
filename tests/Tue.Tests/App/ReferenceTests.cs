using System.Text.Json;
using Tue.App;
using Tue.Settings;

namespace Tue.Tests.App;

[TestClass]
public class ReferenceTests
{
    public static string Repository
    {
        get
        {
            var folder = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(folder, "Tue.slnx"))) folder = Path.GetDirectoryName(folder)!;
            return folder;
        }
    }

    internal static void AssertHas(IEnumerable<string> rows)
    {
        var reference = File.ReadAllText(Path.Combine(Repository, "docs", "reference.md"));
        var missing = rows.Where(row => !reference.Contains(row, StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.IsEmpty(missing, $"Missing in docs/reference.md:\n{string.Join('\n', missing)}");
    }

    [TestMethod]
    public void Lists_every_shortcut()
    {
        var (others, mac) = (CommandsOf(isMac: false), CommandsOf(isMac: true));
        AssertHas(from command in others.All
                  where !command.Id.StartsWith("menu.")
                  let onMac = mac[command.Id].DefaultKeys
                  let keys = command.DefaultKeys.Union(onMac).ToArray()
                  where keys.Length > 0
                  let withCtrl = from key in keys
                                 where !key.First.Cmd
                                 select key.Shown + (!onMac.Contains(key) ? " (macOS 以外)" : !command.DefaultKeys.Contains(key) ? " (macOS)" : "")
                  let withCmd = from key in keys where key is { First.Cmd: true, Second: null } select key.Shown
                  select $"| {string.Join("、", withCtrl)} | {string.Join("、", withCmd)}{(withCmd.Any() ? " " : "")}| {command.Title.TrimEnd('…')} |");
    }

    /// <summary>The commands with the default keys of macOS, or of the other systems.</summary>
    internal static CommandTable CommandsOf(bool isMac)
    {
        using var app = new TestApp(KeyEncoding.Vt, isMac, 100, 30, _ => { });
        return app.Workbench.Commands;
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
