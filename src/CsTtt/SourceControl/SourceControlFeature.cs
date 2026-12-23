using CsTtt.App;

namespace CsTtt.SourceControl;

static class SourceControlFeature
{
    public static void Register(Workbench workbench) => Comparisons.Register(workbench);
}
