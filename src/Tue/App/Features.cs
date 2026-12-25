using System.Text.RegularExpressions;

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

    [GeneratedRegex(@"^(.+?):(\d{1,9})(?::(\d{1,9}))?$")]
    private static partial Regex PathWithPosition();
}
