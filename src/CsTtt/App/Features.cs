using System.Text.RegularExpressions;
using CsTtt.Text;

namespace CsTtt.App;

/// <summary>Plugs the features into the workbench. The order here is the order of panels and menu entries.</summary>
static partial class Features
{
    public static void Register(Workbench workbench)
    {
        Explorer.ExplorerFeature.Register(workbench);
        Search.SearchFeature.Register(workbench);
        SourceControl.SourceControlFeature.Register(workbench);
        Terminals.TerminalFeature.Register(workbench);
    }

    /// <summary>Opens a command line argument: a file, a file with a position, or a pull request.</summary>
    public static void Open(Workbench workbench, string target)
    {
        if (SourceControl.SourceControlFeature.TryOpenPullRequest(workbench, target)) return;
        if (!File.Exists(target) && PathWithPosition().Match(target) is { Success: true } match)
            workbench.OpenFile(match.Groups[1].Value, new Position(int.Parse(match.Groups[2].Value) - 1, match.Groups[3].Success ? int.Parse(match.Groups[3].Value) - 1 : 0));
        else workbench.OpenFile(target);
    }

    [GeneratedRegex(@"^(.+?):(\d{1,9})(?::(\d{1,9}))?$")]
    private static partial Regex PathWithPosition();
}
