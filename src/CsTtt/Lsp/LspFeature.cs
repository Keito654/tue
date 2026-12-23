using CsTtt.App;
using CsTtt.Editing;

namespace CsTtt.Lsp;

static class LspFeature
{
    /// <summary>Hands in an answer about the caret, unless the user went on before it came.</summary>
    public static void Ask<T>(this Workbench workbench, EditorView editor, Task<T> question, Action<T> then)
    {
        var (caret, version) = (editor.Caret, editor.Document.Buffer.Version);
        workbench.Start(() => question, answer => { if (workbench.Focused == editor && editor.Caret == caret && editor.Document.Buffer.Version == version) then(answer); });
    }

    public static void Register(Workbench workbench)
    {
        var servers = new LanguageServers(workbench);
        ProblemCommands.Register(workbench, servers);
        _ = new CaretCommands(workbench, servers);
        _ = new Completion(workbench, servers);
        workbench.DescribeLanguage = document => $"{document.Highlighter.LanguageName} {servers.Describe(document)}".Trim();
        workbench.LanguageClicked += () => { if (workbench.ActiveEditor is { } editor && servers.ProblemOf(editor.Document) is { } problem) workbench.Report("言語サーバーのエラー", problem); };
    }
}
