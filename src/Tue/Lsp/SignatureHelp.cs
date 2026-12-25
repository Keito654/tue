using Tue.App;
using Tue.Editing;
using Tue.Text;

namespace Tue.Lsp;

/// <summary>Shows how to call the function whose arguments the user writes, like ttt: typing keeps it up to date, and moving the caret in any other way closes it.</summary>
sealed class SignatureHelp
{
    readonly Workbench _workbench;
    readonly LanguageServers _servers;
    readonly Debounce _pause;
    /// <summary>Where the hint is shown or asked for. Null at other times.</summary>
    EditorView? _editor;
    (Position Caret, int Version) _seen;
    /// <summary>The latest question that has no answer yet.</summary>
    object? _waiting;

    public SignatureHelp(Workbench workbench, LanguageServers servers)
    {
        (_workbench, _servers, _pause) = (workbench, servers, new(workbench, 100));
        workbench.Commands.Add("editor.signatureHelp", "引数の説明を表示", "ctrl+shift+space|shift+cmd+space|ctrl+k shift+i", Scope.Editor, () => Ask(workbench.ActiveEditor!, null, isCommand: true));
        workbench.Typed += OnTyped;
        workbench.CaretMoved += OnMoved;
        workbench.ActiveEditorChanged += () => { if (workbench.ActiveEditor != _editor) Close(); };
    }

    void OnTyped(EditorView editor, string text)
    {
        if (!_workbench.Settings.Autocomplete.SignatureHelp) return;
        if (_servers.Get(editor.Document, "signatureHelp", isQuiet: true)?.Server.Capabilities is not { } server) return;
        // Fast typing arrives as one text.
        foreach (var c in text.Reverse())
        {
            if (c == ')') { Close(); return; }
            if (!server.SignatureTriggers.Contains(c) && !(_editor == editor && server.SignatureRetriggers.Contains(c))) continue;
            Ask(editor, c.ToString(), isCommand: false);
            return;
        }
    }

    void OnMoved()
    {
        if (_editor is not { } editor) return;
        var now = (editor.Caret, editor.Document.Buffer.Version);
        // The user closed the hint with Escape, or moved away.
        if (editor != _workbench.ActiveEditor || editor.CallHint is null && _waiting is null || now.Version == _seen.Version && now != _seen) { Close(); return; }
        if (now != _seen) _pause.Run(() => Ask(editor, null, isCommand: false));
        _seen = now;
    }

    void Close()
    {
        if (_editor is { } editor) editor.CallHint = null;
        (_editor, _waiting) = (null, null);
        _pause.Cancel();
    }

    void Ask(EditorView editor, string? typed, bool isCommand)
    {
        if (_servers.Get(editor.Document, "signatureHelp", isQuiet: !isCommand) is not { } known) { Close(); return; }
        _pause.Cancel();
        var (at, id) = (editor.Caret, new object());
        (_editor, _seen, _waiting) = (editor, (at, editor.Document.Buffer.Version), id);
        var question = known.Server.SignatureAsync(known.Uri, at, typed, isShown: editor.CallHint is not null);
        _workbench.Start<(Signature? Signature, string? Problem)>(async () =>
        {
            try { return (await question.ConfigureAwait(false), null); }
            catch (Exception e) when (e is IOException or OperationCanceledException) { return (null, e.Message); }
        }, answer =>
        {
            if (_waiting != id) return;
            _waiting = null;
            if (answer.Problem is { } problem)
            {
                // The next letter asks again, and until then the old hint is better than none.
                if (isCommand) _workbench.Error(problem);
                return;
            }
            var isHere = _workbench.Focused == editor && editor.Caret.Line == at.Line && editor.Caret >= at;
            if (!isHere || answer.Signature is null) Close();
            if (isHere && answer.Signature is { } signature) editor.CallHint = (signature.Label, signature.Parameter);
            else if (isCommand) _workbench.Info("ここで呼び出す関数の説明はありません");
        });
    }
}
