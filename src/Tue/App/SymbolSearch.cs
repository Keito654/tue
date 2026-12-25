using Tue.Editing;
using Tue.Lsp;
using Tue.Text;

namespace Tue.App;

/// <summary>The symbols of a file for <see cref="QuickOpen"/>. The editor shows where the selected one is, and its caret stays until one is chosen.</summary>
sealed class SymbolSearch
{
    readonly Workbench _workbench;
    readonly Picker _picker;
    readonly EditorView? _editor;
    readonly (int Row, int Cell, IReadOnlyList<TextSpan> Matches, int Match, int Version) _before;
    Func<string, IReadOnlyList<ListRow>> _find = _ => [];
    string _query = "";
    bool _isOpening;

    public SymbolSearch(Workbench workbench, Picker picker)
    {
        (_workbench, _picker, _editor) = (workbench, picker, workbench.ActiveEditor);
        if (_editor is not { } editor) { Nothing = "ファイルを開いていません"; return; }
        _before = (editor.TopRow, editor.LeftCell, editor.Matches, editor.ActiveMatch, editor.Document.Buffer.Version);
        var question = workbench.SymbolsOf(editor.Document);
        workbench.Start(async () =>
        {
            try { return (Symbols: await question.ConfigureAwait(false), Problem: "シンボルが見つかりませんでした"); }
            catch (Exception e) when (e is IOException or OperationCanceledException) { return (Symbols: [], Problem: e is IOException ? e.Message : "シンボルを調べられませんでした"); }
        }, answer =>
        {
            Nothing = answer.Problem;
            _find = Picker.Among([.. answer.Symbols.Select(symbol => RowOf(editor, symbol))], start: "@");
            if (_query != "@") { picker.Refresh(0); return; }
            // As in VS Code, the text does not move before the user does.
            _isOpening = true;
            picker.Refresh(Math.Max(0, answer.Symbols.ToList().FindLastIndex(symbol => symbol.Span.Start <= editor.Caret)));
            _isOpening = false;
        });
    }

    /// <summary>What to say while there is no row.</summary>
    public string Nothing { get; private set; } = "シンボルを調べています…";

    public IReadOnlyList<ListRow> Find(string query) => _find(_query = query);

    public void Show(ListRow? row)
    {
        if (_isOpening) return;
        if (row?.Show is { } show) show(); else Leave();
    }

    /// <summary>Goes back to what the editor showed before.</summary>
    public void Leave()
    {
        ClearMark();
        _editor?.ScrollTo(_before.Row, _before.Cell);
    }

    void ClearMark()
    {
        if (_editor is { } editor && editor.Document.Buffer.Version == _before.Version) editor.SetMatches(_before.Matches, _before.Match); else _editor?.SetMatches([], -1);
    }

    ListRow RowOf(EditorView editor, Symbol symbol)
    {
        var (icon, color) = symbol.Kind.LookOf();
        return new((Icons.OfCompletion(icon) + " ", color), (symbol.Name, Palette.Text))
        {
            Detail = symbol.Container, Right = [("  " + symbol.Kind.NameOf(), Palette.SyntaxComment)],
            Show = () => editor.Preview(symbol.Span, _picker.Bounds),
            Open = () => { ClearMark(); _workbench.JumpTo(editor, symbol.Span.Start); },
        };
    }
}
