using System.Text;
using Tue.Text;

namespace Tue.Editing;

/// <summary>Brackets and quotes that come in pairs while typing. The rules are those of ttt.</summary>
sealed partial class EditorView
{
    /// <summary>With more carets than this, moving every pair along with every edit would make typing slow.</summary>
    const int MostPairs = 1000;

    /// <summary>The closers that were put in automatically. Any other one in the text belongs to the user, so typing or deleting never treats it as part of a pair.</summary>
    readonly List<(Position Open, Position Close, string Closer)> _pairs = [];

    static string? CloserOf(string opener) => opener switch { "(" => ")", "[" => "]", "{" => "}", "\"" or "'" => opener, _ => null };

    bool Closes(string closer) => Settings().AutoClosing is var settings && (closer is "\"" or "'" ? settings.Quotes : settings.Brackets) && (settings.PlainText || Document.Highlighter.HasLanguage);

    /// <summary>Puts in what was typed. Keys that a slow connection delivers together do the same as one by one.</summary>
    void Insert(string text)
    {
        foreach (var key in KeysOf(text)) InsertKey(key);
    }

    /// <summary>Splits a text before and after every character that can do more than go into the text, and where typing starts a new undo step.</summary>
    IEnumerable<string> KeysOf(string text)
    {
        var start = 0;
        for (var (at, end) = (0, 0); at < text.Length; at = end)
        {
            end = CellText.Next(text, at);
            var element = text[at..end];
            var isAlone = element is ")" or "]" or "}" || CloserOf(element) is not null || SurroundingOf(element) is not null;
            var isWordStart = at > 0 && text[at - 1] is ' ' or '\t' && text[at] is not (' ' or '\t');
            if (at > start && (isAlone || isWordStart)) yield return text[start..(start = at)];
            if (isAlone) yield return text[at..(start = end)];
        }
        if (start < text.Length) yield return text[start..];
    }

    void InsertKey(string text)
    {
        var surrounding = _selections.All(s => s.IsEmpty) ? null : SurroundingOf(text);
        // The lines after the first edit are not read again yet when its neighbors get theirs, so this is known before.
        var closer = CloserOf(text) is { } known && _selections.Count <= MostPairs && Closes(known) ? known : null;
        var closes = closer is null ? null : _selections.Select(s => s.IsEmpty && IsPlaceForPair(s.Caret, text)).ToArray();
        var skips = false;
        Edit((buffer, selections) => LineEdits.Type(buffer, selections, text, Document.Indentation, Settings().AutoDedent, isStep: surrounding is not null, special: (selection, i) =>
        {
            if (!selection.IsEmpty) return surrounding is null ? null : Surround(buffer, selection, text, surrounding);
            var at = selection.Caret;
            if (SkippableAt(at, text) is >= 0 and var pair)
            {
                _pairs.RemoveAt(pair);
                skips = true;
                return Selection.At(at with { Column = at.Column + 1 });
            }
            if (closes?[i] != true) return null;
            buffer.Replace(selection.Span, text + closer);
            var inside = at with { Column = at.Column + 1 };
            _pairs.Add((at, inside, closer!));
            return Selection.At(inside);
        }));
        if (skips) Buffer.SealTyping();
    }

    static Selection Surround(TextBuffer buffer, Selection selection, string opener, string closer)
    {
        var (start, end) = selection.Span;
        buffer.Replace(TextSpan.At(end), closer);
        var first = buffer.Replace(TextSpan.At(start), opener);
        var last = end.Line == start.Line ? end with { Column = end.Column + opener.Length } : end;
        return selection.Caret == start ? new(last, first) : new(first, last);
    }

    string? SurroundingOf(string opener) => Settings().AutoSurroundIn(Document.LanguageId) is not { Enabled: true } settings ? null
        : opener == "`" ? opener
        : CloserOf(opener) ?? settings.ExtraPairs.LastOrDefault(pair => pair[0] == opener)?[1];

    int SkippableAt(Position at, string closer)
        => _pairs.Count == 0 || !Settings().AutoClosing.SkipClosing || closer is "\"" or "'" && IsEscaped(at) ? -1
        : _pairs.FindLastIndex(pair => pair.Close == at && pair.Closer == closer && Closes(closer));

    bool IsPlaceForPair(Position at, string opener)
    {
        var line = Buffer[at.Line];
        if (at.Column < line.Length && !char.IsWhiteSpace(line[at.Column]) && line[at.Column] is not (')' or ']' or '}')) return false;
        if (opener is "\"" or "'")
        {
            Rune.DecodeLastFromUtf16(line.AsSpan(0, at.Column), out var before, out _);
            if (IsEscaped(at) || Rune.IsLetterOrDigit(before) || before.Value == '_') return false;
        }
        return Settings().AutoClosing.InStrings || Document.Highlighter.IsInString(at.Line, at.Column) == false;
    }

    bool IsEscaped(Position at)
    {
        var before = Buffer[at.Line].AsSpan(0, at.Column);
        return (before.Length - before.TrimEnd('\\').Length) % 2 == 1;
    }

    /// <summary>What Backspace deletes at a caret.</summary>
    TextSpan DoomedBefore(Position caret)
        => _pairs.Count > 0 && Settings().AutoClosing.DeletePairs && _pairs.Exists(pair => pair.Close == caret && pair.Open == caret with { Column = caret.Column - 1 } && Closes(pair.Closer))
            ? new(caret with { Column = caret.Column - 1 }, caret with { Column = caret.Column + 1 })
            : new(Backward(caret), caret);

    void MovePairs(TextChange change)
    {
        // What others do to the text, such as a reload, may only look like a pair.
        if (!_editing) { _pairs.Clear(); return; }
        for (var i = _pairs.Count - 1; i >= 0; i--)
        {
            if (Moved(_pairs[i].Open) is { } open && Moved(_pairs[i].Close) is { } close) _pairs[i] = _pairs[i] with { Open = open, Close = close };
            else _pairs.RemoveAt(i);
        }

        Position? Moved(Position p) => p < change.Old.Start ? p : p < change.Old.End ? null
            : p.Line == change.Old.End.Line ? new(change.NewEnd.Line, change.NewEnd.Column + p.Column - change.Old.End.Column)
            : p with { Line = p.Line + change.LineDelta };
    }
}
