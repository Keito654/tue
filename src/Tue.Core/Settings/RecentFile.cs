using System.Text.Json;

namespace Tue.Settings;

/// <summary>What the user opened and ran last, the latest first. It is in state.json, where ttt keeps such things too.</summary>
public sealed record Recent
{
    public const int MostCommands = 10;
    public const int MostFiles = 200;

    public string[] RecentCommands { get; init; } = [];
    public string[] RecentFiles { get; init; } = [];
}

public static class RecentFile
{
    public static string PathBeside(string settingsPath) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "state.json");

    /// <summary>A file that cannot be read counts as empty, because only an order depends on it.</summary>
    public static Recent Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJson.Default.Recent) ?? new() : new(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }

    /// <summary>Puts these in front of what the file has now, because another tue may have written to it.</summary>
    public static void Add(string path, IEnumerable<string> commands, IEnumerable<string> files)
    {
        try
        {
            var now = Load(path);
            var next = new Recent
            {
                RecentCommands = [.. commands.Concat(now.RecentCommands).Distinct().Take(Recent.MostCommands)],
                RecentFiles = [.. files.Concat(now.RecentFiles).Distinct().Take(Recent.MostFiles)],
            };
            if (next.RecentCommands.SequenceEqual(now.RecentCommands) && next.RecentFiles.SequenceEqual(now.RecentFiles)) return;
            SettingsFile.Replace(path, JsonSerializer.SerializeToUtf8Bytes(next, SettingsJson.Default.Recent));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
