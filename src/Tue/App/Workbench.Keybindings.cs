using System.Text.Json;
using Tue.Settings;

namespace Tue.App;

sealed partial class Workbench
{
    public event Action? KeybindingsChanged;

    void ReloadKeybindings()
    {
        var (keys, error) = KeybindingsFile.Load(KeybindingsPath);
        // Whoever breaks the file while editing it keeps the keys to repair it with.
        if (error is not null) { Error(error); return; }
        var problems = Commands.Load(keys);
        if (problems.Count > 0) Error($"keybindings.json: {problems[0]}{(problems.Count > 1 ? $" (ほか {problems.Count - 1} 件)" : "")}");
        KeybindingsChanged?.Invoke();
    }

    public void OpenKeybindings()
    {
        try { KeybindingsFile.EnsureExists(KeybindingsPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(e.Message); return; }
        OpenFile(KeybindingsPath);
    }

    /// <summary>Gives a command other keys and writes them to keybindings.json. An empty list takes its keys away, and null brings the default ones back.</summary>
    public bool SetKeys(string id, IReadOnlyList<Shortcut>? keys)
    {
        if (keys is not null && keys.SequenceEqual(Commands[id].DefaultKeys)) keys = null;
        try { KeybindingsFile.Set(KeybindingsPath, id, keys?.Select(key => key.ToString()).ToArray()); }
        catch (JsonException e) { Error($"keybindings.json を読めないため、変更できません: {e.Message}"); return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(e.Message); return false; }
        ReloadKeybindings();
        ReloadChangedFiles(byOthers: false);
        return true;
    }
}
