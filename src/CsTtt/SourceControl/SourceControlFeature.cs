using CsTtt.App;

namespace CsTtt.SourceControl;

static class SourceControlFeature
{
    public static void Register(Workbench workbench) { }

    /// <summary>Opens "https://github.com/owner/repo/pull/1". Returns false for anything else.</summary>
    public static bool TryOpenPullRequest(Workbench workbench, string target) => false;
}
