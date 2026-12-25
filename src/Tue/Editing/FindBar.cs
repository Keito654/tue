using System.Text.RegularExpressions;
using Tue.App;
using Tue.Search;
using Tue.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;

namespace Tue.Editing;

sealed class FindBar
{
    const string TooSlow = "時間がかかるため中止しました";

    readonly Func<EditorView?> _editor;
    readonly Action<Visual> _focus;
    readonly InputBox _find;
    readonly InputBox _replace;
    readonly FindBox _box;
    bool _matchCase;
    bool _isWholeWord;
    bool _isRegex;
    (EditorView View, int Version, TextQuery Query)? _scanned;

    public FindBar(Func<EditorView?> editor, Action<Visual> focus)
    {
        (_editor, _focus) = (editor, focus);
        _find = new("検索") { Scope = Scope.Find, Actions = [new(() => "Aa", ToggleCase, () => _matchCase), new(() => "ab", ToggleWholeWord, () => _isWholeWord), new(() => ".*", ToggleRegex, () => _isRegex)] };
        _replace = new("置換") { Scope = Scope.Find, Actions = [new(() => $"{Icons.Replace} 置換", ReplaceOne), new(() => $"{Icons.ReplaceAll} すべて", ReplaceAll)] };
        _find.Edited += () => Search(fromCaret: true);
        _find.Intercept = e => OnKey(e.Key, e.Modifiers, () => Step(e.Modifiers.HasFlag(TerminalModifiers.Shift) ? -1 : 1), _replace);
        _replace.Intercept = e => OnKey(e.Key, e.Modifiers, ReplaceOne, _find);
        _box = new(_find, _replace)
        {
            IsVisible = false, Step = Step, Close = Close,
            CanReplace = () => _editor() is { Document.IsReadOnly: false },
            ToggleReplace = () => { _replace.IsVisible = !_replace.IsVisible; _focus(_replace.IsVisible ? _replace : _find); },
        };
    }

    public Visual View => _box;
    /// <summary>Where the box goes on an area with text.</summary>
    public Rectangle PlaceOn(Rectangle text) => _box.PlaceOn(text);
    public bool MatchesCase => _matchCase;

    TextQuery Query => new(_find.Value, _matchCase, _isRegex, _isWholeWord);

    bool OnKey(TerminalKey key, TerminalModifiers modifiers, Action enter, InputBox other)
    {
        switch (key)
        {
            case TerminalKey.Enter: enter(); return true;
            case TerminalKey.Escape: Close(); return true;
            case TerminalKey.Tab when _replace.IsVisible: _focus(other); return true;
            default: return false;
        }
    }

    public void ToggleCase() { _matchCase = !_matchCase; Search(fromCaret: true); }
    public void ToggleWholeWord() { _isWholeWord = !_isWholeWord; Search(fromCaret: true); }
    public void ToggleRegex() { _isRegex = !_isRegex; Search(fromCaret: true); }

    public void Open(bool replace)
    {
        if (_editor() is not { } editor) return;
        if (editor.SelectedWord is { } word) _find.SetText(word);
        _replace.IsVisible = replace && !editor.Document.IsReadOnly;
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
        _box.Tell("");
        if (_editor() is not { } editor) return;
        if (editor.Document.IsReadOnly) _replace.IsVisible = false;
        if (Scan(editor) && editor.Matches.Count > 0) _box.Tell($"{editor.Matches.Count} 件");
    }

    bool Scan(EditorView editor)
    {
        var state = (editor, editor.Document.Buffer.Version, Query);
        if (_scanned == state) return true;
        _scanned = null;
        var (matcher, error) = Query.Compile(editor.Document.Format.Encoding);
        var matches = matcher?.FindAll(editor.Document.Buffer.Lines);
        editor.SetMatches(matches ?? [], -1);
        _box.Tell(matches is { Count: 0 } && _find.Value.Length > 0 ? "0/0" : "", error is not null ? "正規表現が正しくありません" : matcher is not null && matches is null ? TooSlow : "", isError: true);
        if (matches is null) return false;
        _scanned = state;
        return true;
    }

    void Go(EditorView editor, int index)
    {
        var match = editor.Matches[index];
        editor.GoTo(match.Start, match.End);
        editor.KeepClearOf(_box.Bounds);
        editor.SetMatches(editor.Matches, index);
        _box.Tell($"{index + 1}/{editor.Matches.Count}");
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
        _box.Tell(count is null ? "" : "0/0", count is null ? TooSlow : $"{count} 件を置換しました", isError: count is null);
    }
}
