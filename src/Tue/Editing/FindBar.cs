using System.Text.RegularExpressions;
using Tue.App;
using Tue.Search;
using Tue.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;

namespace Tue.Editing;

sealed class FindBar
{
    const string TooSlow = "時間がかかるため中止しました";

    readonly Func<EditorView?> _editor;
    readonly Action<Visual> _focus;
    readonly InputBox _find = new("検索") { Scope = Scope.Find };
    readonly InputBox _replace = new("置換") { Scope = Scope.Find };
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
            new Chip("Aa", ToggleCase, () => _matchCase),
            new Chip(".*", ToggleRegex, () => _isRegex),
            new Chip("▲", () => Step(-1)), new Chip("▼", () => Step(1)), new Chip("✕", Close));
        _replaceRow = new DockRow(_replace, new Chip("置換", ReplaceOne), new Chip("すべて置換", ReplaceAll));
        View = new VStack(findRow, _replaceRow) { HorizontalAlignment = Align.Stretch, IsVisible = false };
    }

    public Visual View { get; }
    public bool MatchesCase => _matchCase;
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

    public void ToggleCase() { _matchCase = !_matchCase; Search(fromCaret: true); }
    public void ToggleRegex() { _isRegex = !_isRegex; Search(fromCaret: true); }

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

    public void Step(int direction)
    {
        if (_editor() is not { } editor || !Scan(editor) || editor.Matches.Count == 0) return;
        var at = editor.Selection.Span;
        var next = direction > 0
            ? editor.Matches.ToList().FindIndex(m => m.Start >= at.End || m.Start > at.Start && at.IsEmpty)
            : editor.Matches.ToList().FindLastIndex(m => m.End <= at.Start);
        Go(editor, next >= 0 ? next : direction > 0 ? 0 : editor.Matches.Count - 1);
    }

    /// <summary>Goes to another place with the selected text, or with the word at the caret.</summary>
    public void StepToSelected(int direction)
    {
        if (_editor()?.TextToFind is { } text) _find.SetText(_isRegex ? Regex.Escape(text) : text);
        Step(direction);
    }

    /// <summary>Selects every match and goes to the editor, to edit all of them.</summary>
    public void SelectAll()
    {
        if (_editor() is not { } editor || !Scan(editor) || editor.Matches.Count == 0) return;
        editor.SelectMatches();
        _focus(editor);
    }

    void Search(bool fromCaret)
    {
        if (_editor() is not { } editor || !Scan(editor)) return;
        if (editor.Matches.Count == 0 || !fromCaret) return;
        var next = editor.Matches.ToList().FindIndex(m => m.Start >= editor.Selection.Span.Start);
        Go(editor, Math.Max(0, next));
    }

    /// <summary>Marks the matches in the document that is shown now.</summary>
    public void OnEditorChanged()
    {
        if (!View.IsVisible || _editor() == _scanned?.View) return;
        _scanned?.View.SetMatches([], -1);
        _scanned = null;
        _status.Value = "";
        if (_editor() is { } editor && Scan(editor) && editor.Matches.Count > 0) _status.Value = $"{editor.Matches.Count} 件";
    }

    bool Scan(EditorView editor)
    {
        var state = (editor, editor.Document.Buffer.Version, Query);
        if (_scanned == state) return true;
        _scanned = null;
        var (matcher, error) = Query.Compile(editor.Document.Format.Encoding);
        var matches = matcher?.FindAll(editor.Document.Buffer.Lines);
        editor.SetMatches(matches ?? [], -1);
        _status.Value = error is not null ? "正規表現が正しくありません" : matcher is not null && matches is null ? TooSlow : matches is { Count: 0 } ? "0 件" : "";
        if (matches is null) return false;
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

    public void ReplaceOne()
    {
        if (_editor() is not { } editor || editor.Document.IsReadOnly || Query.Compile(editor.Document.Format.Encoding).Matcher is not { } matcher || !Scan(editor)) return;
        var span = editor.Selection.Span;
        if (editor.Matches.Contains(span) && ReplacementOf(span) is { } text)
            editor.Edit((buffer, selections) => buffer.Edit(selections, () => Selection.At(buffer.Replace(span, text))));
        Step(1);

        string? ReplacementOf(TextSpan match)
        {
            try { return matcher.Replacements(editor.Document.Buffer[match.Start.Line], _replace.Value).FirstOrDefault(r => r.Start == match.Start.Column && r.End == match.End.Column).Text; }
            catch (RegexMatchTimeoutException) { return null; }
        }
    }

    public void ReplaceAll()
    {
        if (_editor() is not { } editor || editor.Document.IsReadOnly || Query.Compile(editor.Document.Format.Encoding).Matcher is not { } matcher) return;
        var count = matcher.ReplaceAll(editor.Document.Buffer, _replace.Value);
        editor.Select(editor.Selections);
        Scan(editor);
        _status.Value = count is null ? TooSlow : $"{count} 件を置換";
    }
}
