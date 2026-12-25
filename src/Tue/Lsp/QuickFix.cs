using Tue.App;
using Tue.Editing;

namespace Tue.Lsp;

/// <summary>Lists what a server offers to do at the caret, such as a fix for a problem, and does what the user chooses.</summary>
sealed class QuickFix
{
    readonly Workbench _workbench;
    readonly LanguageServers _servers;
    readonly Refactoring _refactoring;

    public QuickFix(Workbench workbench, LanguageServers servers, Refactoring refactoring)
    {
        (_workbench, _servers, _refactoring) = (workbench, servers, refactoring);
        workbench.Commands.Add("editor.codeActions", "クイックフィックス…", "ctrl+.|cmd+.|ctrl+k .", Scope.Editor, () => Show(workbench.ActiveEditor!));
    }

    void Show(EditorView editor)
    {
        if (_servers.Get(editor.Document, "codeAction") is not { } known) return;
        var (span, versions) = (editor.Selection.Span, _servers.Versions(known.Server));
        var problems = editor.Document.Problems.Where(problem => problem.Span.Start <= span.End && span.Start <= problem.Span.End);
        _workbench.Ask(editor, known.Server.ActionsAsync(known.Uri, span, problems), actions =>
        {
            if (actions.Count == 0) { _workbench.Info("ここで使えるクイックフィックスはありません"); return; }
            Picker.Show(_workbench, "クイックフィックス", "名前で絞り込み", [.. actions.Select(action => new ListRow((action.Title, Palette.Text)) { Open = () => Run(known.Server, action, versions) })]);
        });
    }

    void Run(LanguageServer server, CodeAction action, IReadOnlyDictionary<Document, int> versions)
    {
        var what = $"「{action.Title}」を実行します。";
        var opening = server.OpenAsync(action);
        _workbench.Start(() => opening, answer =>
        {
            if (answer.Edits.Count > 0) _refactoring.Apply(what, answer.Edits, versions, server, isDone => { if (isDone && answer.Command is { } next) Execute(next); });
            else if (answer.Command is { } command) Execute(command);
            else _workbench.Info("変更する場所が見つかりませんでした");
        });

        void Execute(ServerCommand command)
        {
            var (known, hasEdited) = (_servers.Versions(server), false);
            var running = server.RunAsync(command, (edits, answer) => _refactoring.Apply(what, edits, known, server, isDone =>
            {
                if (isDone) (known, hasEdited) = (_servers.Versions(server), true);
                answer(isDone);
            }));
            _workbench.Start(() => running, _ => { if (!hasEdited) _workbench.Info($"実行しました: {action.Title}"); });
        }
    }
}
