using Tue.App;
using Tue.Editing;
using Tue.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Input;

namespace Tue.Lsp;

sealed class Completion
{
    /// <summary>One question to the server about one word, and later its answer. What the user types in the word filters the answer.</summary>
    /// <param name="After">The rest of the line behind the caret. With the start of the word it tells whether the user is still at the same place.</param>
    /// <param name="Asks">What was typed to get a list, or null for a word and for the command.</param>
    sealed record Request(EditorView Editor, OpenDocument Known, int Version, Position At, int Start, string Before, string After, string? Asks, bool IsCommand)
    {
        public IReadOnlyList<CompletionItem> Items { get; set; } = [];
        public bool IsIncomplete { get; set; }

        public string Line => Editor.Document.Buffer[Editor.Caret.Line];
        public string Word => Line[Start..Editor.Caret.Column];

        public bool IsHere => Editor.Selection.IsEmpty && Editor.Caret is var caret && caret.Line == At.Line && caret.Column >= Start && Line[caret.Column..] == After
            && Line.StartsWith(Before, StringComparison.Ordinal) && Words.Name(Line, caret.Column).Start <= Start && (Word.Length > 0 || Asks is not null || IsCommand);

        /// <summary>What an item replaces now. The server knew only what was typed until it was asked.</summary>
        public TextSpan SpanOf(CompletionItem item)
        {
            var caret = Editor.Caret;
            var (start, end) = item.Span is { } span && span.Start.Line == At.Line && span.End.Line == At.Line && span.Start <= At && span.End >= At && span.End.Column <= At.Column + After.Length
                ? (span.Start.Column, span.End.Column - At.Column + caret.Column) : (Start, caret.Column);
            return new(caret with { Column = Math.Min(start, caret.Column) }, caret with { Column = end });
        }

        /// <summary>Whether the text has the letters of what the user typed, at its start as typed (0) or in another case (1), or somewhere in the same order (2).</summary>
        public int? RankOf(CompletionItem item)
        {
            var typed = Line.AsSpan(SpanOf(item).Start.Column..Editor.Caret.Column);
            if (item.FilterText.AsSpan().StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return item.FilterText.AsSpan().StartsWith(typed) ? 0 : 1;
            var found = 0;
            foreach (var c in item.FilterText) if (found < typed.Length && char.ToUpperInvariant(c) == char.ToUpperInvariant(typed[found])) found++;
            return found == typed.Length ? 2 : null;
        }
    }

    readonly Workbench _workbench;
    readonly LanguageServers _servers;
    Request? _waiting;
    Request? _shown;
    RowList? _list;
    string _word = "";
    (Document Document, Position Start)? _dismissed;

    public Completion(Workbench workbench, LanguageServers servers)
    {
        (_workbench, _servers) = (workbench, servers);
        // Many terminals send a zero for Ctrl+Space.
        workbench.Commands.Add("editor.autocomplete", "補完候補を表示", "ctrl+space|ctrl+i|cmd+i|mac:alt+escape|ctrl+k space", Scope.Editor, () => Ask(workbench.ActiveEditor!, null, isCommand: true));
        workbench.Typed += OnTyped;
        workbench.CaretMoved += OnMoved;
    }

    void OnTyped(EditorView editor, string text)
    {
        var (caret, line) = (editor.Caret, editor.Document.Buffer[editor.Caret.Line]);
        var start = Words.Name(line, caret.Column).Start;
        if (start == caret.Column)
        {
            if (_servers.Get(editor.Document, "completion", isQuiet: true)?.Server.Capabilities.Triggers.Contains(text[^1]) == true) Ask(editor, text[^1..], isCommand: false);
        }
        else
        {
            if (_dismissed != (editor.Document, caret with { Column = start })) _dismissed = null;
            if (_dismissed is null && !char.IsAsciiDigit(line[start]) && _waiting is null && _shown is null or { IsIncomplete: true }) Ask(editor, null, isCommand: false);
        }
    }

    void OnMoved()
    {
        if (_waiting is { } waiting && !IsHere(waiting)) _waiting = null;
        if (_shown is not { } shown) return;
        if (_list is not null && shown.Editor.Popup != _list || !IsHere(shown)) Close();
        else if (shown.Word != _word) Show(shown);

        bool IsHere(Request request) => request.Editor == _workbench.ActiveEditor && request.IsHere;
    }

    void Close()
    {
        if (_list is not null && _shown!.Editor.Popup == _list) _shown.Editor.ClosePopup();
        (_waiting, _shown, _list) = (null, null, null);
    }

    void Ask(EditorView editor, string? typed, bool isCommand)
    {
        if (_servers.Get(editor.Document, "completion", isQuiet: !isCommand) is not { } known) return;
        var (at, line) = (editor.Caret, editor.Document.Buffer[editor.Caret.Line]);
        var start = Words.Name(line, at.Column).Start;
        var request = _waiting = new(editor, known, known.SentVersion, at, start, line[..start], line[at.Column..], typed, isCommand);
        var question = known.Server.CompleteAsync(known.Uri, at, typed);
        _workbench.Start<CompletionList?>(async () =>
        {
            try { return await question.ConfigureAwait(false); }
            // Nobody asked for this list, so nobody misses it.
            catch (IOException) when (!isCommand) { return null; }
        }, answer =>
        {
            if (_waiting != request) return;
            _waiting = null;
            if (answer is null || _workbench.Focused != editor || !request.IsHere) return;
            if (isCommand && answer.Items.Count == 0) _workbench.Info("候補がありません");
            (request.Items, request.IsIncomplete, _shown) = (answer.Items, answer.IsIncomplete, request);
            Show(request);
            if (answer.IsIncomplete && editor.Caret != at) Ask(editor, null, isCommand);
        });
    }

    void Show(Request request)
    {
        const int widest = 58, longestDetail = 34;
        _word = request.Word;
        CompletionItem[] items = [.. from item in request.Items let rank = request.RankOf(item) where rank is not null orderby rank select item];
        if (items.Length == 0) { request.Editor.ClosePopup(); _list = null; return; }
        ListRow[] rows = [.. items.Select(item => new ListRow(("  ", Palette.Text), (item.Label, Palette.Text)) { Right = [(CellText.Fit(item.Detail.Length > 0 ? item.Detail : item.Kind.NameOf(), longestDetail), Palette.SyntaxComment)] })];
        RowList list = null!;
        list = _list = new RowList
        {
            IsPopup = true, Count = () => rows.Length, Draw = (buffer, row, area, style) =>
            {
                rows[row].Draw(buffer, area, style);
                var (icon, color) = items[row].Kind.LookOf();
                buffer.Write(area.X + 1, area.Y, Icons.OfCompletion(icon), style.WithForeground(color));
            },
            Pressed = (row, e) => { if (row >= 0 && e.Button == TerminalMouseButton.Left) Accept(request, items[row]); },
            Key = e =>
            {
                if (e.Modifiers != TerminalModifiers.None) return false;
                if (list.Move(e.Key)) return true;
                if (e.Key == TerminalKey.Escape)
                {
                    _dismissed = (request.Editor.Document, request.At with { Column = request.Start });
                    Close();
                    return true;
                }
                if (e.Key is not (TerminalKey.Enter or TerminalKey.Tab) || list.Selected < 0) return false;
                var chosen = items[list.Selected];
                // The word is complete, so the user means the new line.
                if (e.Key == TerminalKey.Enter && list.Selected == 0 && request.Editor.Document.Buffer.GetText(request.SpanOf(chosen)) == chosen.Text) { Close(); return false; }
                Accept(request, chosen);
                return true;
            },
        };
        request.Editor.ShowPopup(list, request.At with { Column = request.Start }, Math.Min(widest, rows.Max(row => row.Width) + 3), new(TextStart: 3));
        // Enter after a space must stay a new line, even though some servers send a list then.
        if (request.Word.Length > 0 || request.IsCommand || request.Asks == ".") list.Select(0);
    }

    void Accept(Request request, CompletionItem item)
    {
        Close();
        var (editor, server) = (request.Editor, request.Known.Server);
        var resolved = item.Additional is null && server.Capabilities.ResolvesItems ? server.ResolveAsync(item) : null;
        editor.Edit((buffer, selections) =>
        {
            var (caret, span) = (selections.Main.Caret, request.SpanOf(item));
            var (left, right) = (buffer.GetText(new(span.Start, caret)), buffer.GetText(new(caret, span.End)));
            return buffer.EditEach(selections, s => Selection.At(buffer.Replace(WordAt(s), item.Text)));

            // The other carets take the item as well, but only replace the text that the list was made for.
            TextSpan WordAt(Selection s)
            {
                var ((line, column), text) = (s.Caret, buffer[s.Caret.Line]);
                var isSame = s.IsEmpty && text.AsSpan(0, column).EndsWith(left) && text.AsSpan(column).StartsWith(right);
                return isSame ? new(new(line, column - left.Length), new(line, column + right.Length)) : s.Span;
            }
        });
        if (item.Additional is { Count: > 0 } additional) Add(additional);
        if (resolved is not null) _workbench.Start(() => resolved, answer => Add(answer.Additional ?? []));

        void Add(IReadOnlyList<TextEdit> edits)
        {
            if (edits.Count == 0) return;
            var mapped = edits.Select(edit => (Start: _servers.Map(editor.Document, request.Version, edit.Span.Start), End: _servers.Map(editor.Document, request.Version, edit.Span.End), edit.Text)).ToArray();
            if (mapped.Any(edit => edit.Start is null || edit.End is null)) throw new IOException("候補に付いていた変更 (using や import など) を追加できませんでした");
            var fitting = TextEdits.Fit(editor.Document.Buffer.Lines, mapped.Select(edit => new TextEdit(new(edit.Start!.Value, edit.End!.Value), edit.Text)));
            editor.Edit((buffer, selections) => buffer.EditAround(selections, () => TextEdits.Apply(buffer, editor.Caret, fitting)));
        }
    }
}
