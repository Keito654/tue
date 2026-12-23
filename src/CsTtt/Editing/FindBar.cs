using CsTtt.App;
using CsTtt.Search;
using CsTtt.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;

namespace CsTtt.Editing;

/// <summary>Find and replace for the active editor of one group.</summary>
sealed class FindBar
{
    readonly Func<EditorView?> _editor;
    readonly Action<Visual> _focus;
    readonly InputBox _find = new("検索");
    readonly InputBox _replace = new("置換");
    readonly State<string> _status = new("");
    readonly Visual _replaceRow;
    bool _matchCase;
    bool _isRegex;
    (EditorView View, int Version, TextQuery Query)? _scanned;

    public FindBar(Func<EditorView?> editor, Action<Visual> focus)
    {
        (_editor, _focus) = (editor, focus);
        _find.Edited += () => Search(fromCaret: true);
        _find.Intercept = e => OnKey(e.Key, e.Modifiers, () => Step(e.Modifiers.HasFlag(TerminalModifiers.Shift) ? -1 : 1), _replace);
        _replace.Intercept = e => OnKey(e.Key, e.Modifiers, ReplaceOne, _find);
        var findRow = new DockRow(_find,
            new TextBlock(() => _status.Value),
            new Chip("Aa", () => { _matchCase = !_matchCase; Search(fromCaret: true); }, () => _matchCase),
            new Chip(".*", () => { _isRegex = !_isRegex; Search(fromCaret: true); }, () => _isRegex),
            new Chip("▲", () => Step(-1)), new Chip("▼", () => Step(1)), new Chip("✕", Close));
        _replaceRow = new DockRow(_replace, new Chip("置換", ReplaceOne), new Chip("すべて置換", ReplaceAll));
        View = new VStack(findRow, _replaceRow) { HorizontalAlignment = Align.Stretch, IsVisible = false };
    }

    public Visual View { get; }
    TextQuery Query => new(_find.Value, _matchCase, _isRegex);

    bool OnKey(TerminalKey key, TerminalModifiers modifiers, Action enter, InputBox other)
    {
        switch (key)
        {
            case TerminalKey.Enter: enter(); return true;
            case TerminalKey.Escape: Close(); return true;
            case TerminalKey.Tab when _replaceRow.IsVisible: _focus(other); return true;
            default: return false;
        }
    }

    public void Open(bool replace)
    {
        if (_editor() is not { } editor) return;
        if (editor.SelectedWord is { } word) _find.SetText(word);
        _replaceRow.IsVisible = replace && !editor.Document.IsReadOnly;
        View.IsVisible = true;
        _focus(_find);
        _find.SelectAll();
        Search(fromCaret: true);
    }

    public void Close()
    {
        View.IsVisible = false;
        if (_editor() is not { } editor) return;
        editor.SetMatches([], -1);
        _scanned = null;
        _focus(editor);
    }

    /// <summary>Goes to the next (+1) or previous (-1) match, also while the bar is closed.</summary>
    public void Step(int direction)
    {
        if (_editor() is not { } editor || !Scan(editor) || editor.Matches.Count == 0) return;
        var at = editor.Selection.Span;
        var next = direction > 0
            ? editor.Matches.ToList().FindIndex(m => m.Start >= at.End || m.Start > at.Start && at.IsEmpty)
            : editor.Matches.ToList().FindLastIndex(m => m.End <= at.Start);
        Go(editor, next >= 0 ? next : direction > 0 ? 0 : editor.Matches.Count - 1);
    }

    void Search(bool fromCaret)
    {
        if (_editor() is not { } editor || !Scan(editor)) return;
        if (editor.Matches.Count == 0 || !fromCaret) return;
        var next = editor.Matches.ToList().FindIndex(m => m.Start >= editor.Selection.Span.Start);
        Go(editor, Math.Max(0, next));
    }

    /// <summary>Brings the match list up to date. Returns false when the pattern is empty or not valid.</summary>
    bool Scan(EditorView editor)
    {
        var state = (editor, editor.Document.Buffer.Version, Query);
        if (_scanned == state) return true;
        var (regex, error) = Query.Compile();
        _status.Value = error is null ? "" : "正規表現が正しくありません";
        editor.SetMatches(regex is null ? [] : TextQuery.FindAll(regex, editor.Document.Buffer.Lines), -1);
        if (regex is null) { _scanned = null; return false; }
        if (editor.Matches.Count == 0) _status.Value = "0 件";
        _scanned = state;
        return true;
    }

    void Go(EditorView editor, int index)
    {
        var match = editor.Matches[index];
        editor.GoTo(match.Start, match.End);
        editor.SetMatches(editor.Matches, index);
        _status.Value = $"{index + 1}/{editor.Matches.Count}";
    }

    void ReplaceOne()
    {
        if (_editor() is not { } editor || editor.Document.IsReadOnly || Query.Compile().Regex is not { } regex || !Scan(editor)) return;
        var span = editor.Selection.Span;
        if (editor.Matches.Contains(span) && regex.Match(editor.Document.Buffer[span.Start.Line], span.Start.Column) is { Success: true } match)
            editor.Edit((buffer, _) =>
            {
                var end = span.End;
                buffer.Edit(span.End, () => end = buffer.Replace(span, Query.Replacement(match, _replace.Value)));
                return Selection.At(end);
            });
        Step(1);
    }

    void ReplaceAll()
    {
        if (_editor() is not { } editor || editor.Document.IsReadOnly || Query.Compile().Regex is not { } regex) return;
        var count = Query.ReplaceAll(regex, editor.Document.Buffer, _replace.Value);
        editor.Select(editor.Selection);
        Scan(editor);
        _status.Value = $"{count} 件を置換";
    }
}
