using System.ComponentModel;
using System.Diagnostics;
using CsTtt.Git;

namespace CsTtt.Files;

public static class FileManager
{
    /// <summary>Opens a folder, or the folder that a file is in, in the file manager of the system.</summary>
    /// <exception cref="IOException">The path is gone, or the file manager did not start.</exception>
    public static async Task OpenAsync(string path)
    {
        if (!Path.Exists(path)) throw new FileNotFoundException($"見つかりません: {path}", path);
        var isFolder = Directory.Exists(path);
        if (OperatingSystem.IsWindows())
        {
            // The full path, because Windows looks in the current folder first. That may hold anything.
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            // One string, because explorer.exe wants the quotes after the comma. Its exit code is 1 even on success.
            try { Process.Start(explorer, isFolder ? $"\"{path}\"" : $"/select,\"{path}\"").Dispose(); }
            catch (Win32Exception e) { throw new IOException($"ファイルマネージャーで開けません: {e.Message}", e); }
            return;
        }
        var folder = isFolder ? path : Path.GetDirectoryName(path)!;
        // Without -R, macOS would start a folder such as Foo.app.
        var result = OperatingSystem.IsMacOS()
            ? await Cli.RunAsync("/usr/bin/open", folder, ["-R", path]).ConfigureAwait(false)
            : await Cli.RunAsync("xdg-open", folder, [folder]).ConfigureAwait(false);
        if (!result.Ok) throw new IOException($"ファイルマネージャーで開けません: {result.Message}");
    }
}
