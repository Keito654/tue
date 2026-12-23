using CsTtt.App;

namespace CsTtt.Lsp;

static class LspFeature
{
    public static void Register(Workbench workbench)
    {
        var servers = new LanguageServers(workbench);
        ProblemCommands.Register(workbench, servers);
        workbench.DescribeLanguage = document => $"{document.Highlighter.LanguageName} {servers.Describe(document)}".Trim();
        workbench.LanguageClicked += () => { if (workbench.ActiveEditor is { } editor && servers.ProblemOf(editor.Document) is { } problem) workbench.Report("言語サーバーのエラー", problem); };
    }
}
