using System.Text.RegularExpressions;
using Tue.Files;
using Tue.PullRequests;

namespace Tue.App;

static partial class Features
{
    public static void Register(Workbench workbench)
    {
        Settings.SettingsFeature.Register(workbench);
        HelpFeature.Register(workbench);
        Explorer.ExplorerFeature.Register(workbench);
        Search.SearchFeature.Register(workbench);
        SourceControl.SourceControlFeature.Register(workbench);
        Terminals.TerminalFeature.Register(workbench);
        Markdown.MarkdownFeature.Register(workbench);
        Lsp.LspFeature.Register(workbench);
    }

    public static void Open(Workbench workbench, string target)
    {
        if (SourceControl.Comparisons.TryOpenPullRequest(workbench, target)) return;
        if (!File.Exists(target) && PathWithPosition().Match(target) is { Success: true } match)
            workbench.OpenFile(match.Groups[1].Value)?.GoToCharacter(int.Parse(match.Groups[2].Value) - 1, match.Groups[3].Success ? int.Parse(match.Groups[3].Value) - 1 : 0);
        else workbench.OpenFile(target);
    }

    public static string ResolveTarget(string currentDirectory, string target)
        => TryResolveLocalTarget(currentDirectory, target, out var resolved, out _) ? resolved : target;

    internal static bool TryResolveLocalTarget(string currentDirectory, string target, out string resolvedTarget, out string localPath)
    {
        if (PullRequestAddress.Parse(target) is not null)
        {
            resolvedTarget = target;
            localPath = "";
            return false;
        }
        var expanded = FileNames.ExpandHome(target);
        var whole = FullPathOrNull(currentDirectory, expanded);
        if (whole is not null && (File.Exists(whole) || Directory.Exists(whole)))
        {
            resolvedTarget = whole;
            localPath = whole;
            return true;
        }
        if (PathWithPosition().Match(expanded) is { Success: true } match
            && !(OperatingSystem.IsWindows() && match.Groups[1].Length == 1 && char.IsAsciiLetter(match.Groups[1].ValueSpan[0]))
            && FullPathOrNull(currentDirectory, match.Groups[1].Value) is { } filePath)
        {
            localPath = filePath;
            var suffix = match.Groups[3].Success ? $":{match.Groups[2].Value}:{match.Groups[3].Value}" : $":{match.Groups[2].Value}";
            resolvedTarget = filePath + suffix;
            return true;
        }
        if (whole is not null)
        {
            resolvedTarget = whole;
            localPath = whole;
            return true;
        }
        resolvedTarget = target;
        localPath = "";
        return false;

        static string? FullPathOrNull(string basePath, string path)
        {
            try { return Path.GetFullPath(path, basePath); }
            catch (ArgumentException) { return null; }
        }
    }

    [GeneratedRegex(@"^(.+?):(\d{1,9})(?::(\d{1,9}))?$")]
    private static partial Regex PathWithPosition();
}
