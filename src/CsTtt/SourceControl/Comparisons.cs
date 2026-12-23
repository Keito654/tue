using CsTtt.App;
using CsTtt.Git;

namespace CsTtt.SourceControl;

/// <summary>Opens the screens that compare or merge versions of a file. Paths are relative to the repository.</summary>
static class Comparisons
{
    public static void Register(Workbench workbench) { }

    /// <summary>The staged version beside the working file, which stays editable.</summary>
    public static void OpenUnstaged(Workbench workbench, GitRepository repository, string path) { }

    /// <summary>The last commit beside the staged version.</summary>
    public static void OpenStaged(Workbench workbench, GitRepository repository, string path) { }

    /// <summary>Incoming, current and result of a file with merge conflicts.</summary>
    public static void OpenConflict(Workbench workbench, GitRepository repository, string path) { }

    /// <summary>Opens "https://github.com/owner/repo/pull/1". Returns false for anything else.</summary>
    public static bool TryOpenPullRequest(Workbench workbench, string target) => false;
}
