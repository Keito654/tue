using Tue.App;
using Tue.Editing;

namespace Tue.Lsp;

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
        _ = new SignatureHelp(workbench, servers);
        _ = new QuickFix(workbench, servers, new Refactoring(workbench, servers));
        workbench.Commands.Add("lsp.restart", "言語サーバーを再起動", null, Scope.App, () => { if (workbench.ActiveEditor is { } editor) servers.Restart(editor.Document); });
        workbench.CodeMenu = editor =>
        {
            (string Feature, string Id)[] offers = [("definition", "editor.goToDefinition"), ("typeDefinition", "editor.goToTypeDefinition"), ("implementation", "editor.goToImplementation"), ("references", "editor.findReferences"), ("codeAction", "editor.codeActions"), ("rename", "editor.rename"), ("documentFormatting", "editor.formatDocument"), ("documentRangeFormatting", "editor.formatSelection")];
            var canFormat = workbench.BuiltInFormatter?.CanFormat(editor.Document) == true;
            return offers.Where(offer => servers.Get(editor.Document, offer.Feature, isQuiet: true) is not null
                || canFormat && offer.Feature is "documentFormatting" or "documentRangeFormatting").Select(offer => offer.Id);
        };
        workbench.SymbolsOf = document => servers.Get(document, "documentSymbol", isQuiet: true) is { } known ? known.Server.SymbolsAsync(known.Uri) : Task.FromException<IReadOnlyList<Symbol>>(new IOException(servers.WhyNot(document, "documentSymbol")));
        workbench.DescribeLanguage = document => $"{document.Highlighter.LanguageName} {servers.Describe(document)}".Trim();
        workbench.LanguageClicked += () => { if (workbench.ActiveEditor is { } editor && servers.ProblemOf(editor.Document) is { } problem) workbench.Report("言語サーバーのエラー", problem); };
    }
}
