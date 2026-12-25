using Tue.App;
using Tue.Diff;
using Tue.Editing;
using Tue.Files;
using Tue.Text;

namespace Tue.Lsp;

sealed class Refactoring
{
    internal sealed record ClosedFile(string Path, FileStamp? Stamp, TextFormat Format, IReadOnlyList<string> Before, IReadOnlyList<string> After);

    const string Outdated = "その間に変更されたファイルがあるため、変更しませんでした";

    readonly Workbench _workbench;
    readonly LanguageServers _servers;

    public Refactoring(Workbench workbench, LanguageServers servers)
    {
        (_workbench, _servers) = (workbench, servers);
        // The UI library does not know the F2 of the kitty keyboard protocol.
        workbench.Commands.Add("editor.rename", "名前を変更…", "f2|ctrl+k n", Scope.Editor, () => Rename(workbench.ActiveEditor!));
        workbench.Commands.Add("editor.formatDocument", "ドキュメントの整形", "shift+alt+f|ctrl+shift+i", Scope.Editor, () => Format(workbench.ActiveEditor!, "documentFormatting", _ => [null]));
        workbench.Commands.Add("editor.formatSelection", "選択範囲の整形", "ctrl+k ctrl+f", Scope.Editor, () => Format(workbench.ActiveEditor!, "documentRangeFormatting", editor => [.. editor.Selections.Select(s => (TextSpan?)Whole(editor, s))]));
    }

    void Rename(EditorView editor)
    {
        if (_servers.Get(editor.Document, "rename") is null) return;
        var (at, line) = (editor.Caret, editor.Document.Buffer[editor.Caret.Line]);
        var (start, end) = Words.Name(line, at.Column);
        if (start == end) { _workbench.Info("変更する名前の上にカーソルを置いてください"); return; }
        var name = line[start..end];
        _workbench.Prompt("名前を変更", name, to =>
        {
            if (to == name || _servers.Get(editor.Document, "rename") is not { } known) return;
            var versions = _servers.Versions(known.Server);
            _workbench.Start(() => known.Server.RenameAsync(known.Uri, at, to), files => Apply($"{name} を {to} に変更します。", files, versions, known.Server, _ => { }));
        });
    }

    /// <summary>Joins the edits of a file that the server named in two ways.</summary>
    static IReadOnlyList<FileEdit> Merge(IReadOnlyList<FileEdit> files)
        => [.. files.GroupBy(file => FileNames.Canonical(file.Path)).Select(parts => new FileEdit(parts.Key, [.. parts.SelectMany(file => file.Edits).Distinct()]))];

    /// <summary>Makes the edits of a server, in open files as an edit and in the others on the disk.</summary>
    /// <param name="what">Tells the user what is about to happen, before anything on the disk changes.</param>
    /// <param name="versions">Of the open files, when the server was asked. It cannot know about later ones.</param>
    /// <param name="done">Learns whether the edits were made. Only the first call counts.</param>
    public void Apply(string what, IReadOnlyList<FileEdit> edited, IReadOnlyDictionary<Document, int> versions, LanguageServer server, Action<bool> done) => Try(() => Merge(edited), files =>
    {
        var (open, closed) = (new List<(Document Document, int Version, IReadOnlyList<TextEdit> Edits)>(), new List<FileEdit>());
        foreach (var file in files.Where(file => file.Edits.Count > 0))
        {
            if (_workbench.FindDocument(file.Path) is not { } document) { closed.Add(file); continue; }
            // The server read a document that it did not get from us from the disk.
            var isAsSeen = versions.TryGetValue(document, out var version) ? version == document.Buffer.Version : !document.IsDirty && !document.ChangedOnDisk && document.Format.Encoding != TextEncoding.ShiftJis;
            if (!isAsSeen) throw new IOException(Outdated);
            open.Add((document, document.Buffer.Version, TextEdits.Fit(document.Buffer.Lines, file.Edits)));
        }
        if (open.Count + closed.Count == 0) { _workbench.Info("変更する場所が見つかりませんでした"); done(true); return; }
        if (closed.Count == 0) { Finish([]); return; }
        Try(() => closed.ConvertAll(Read), read =>
        {
            var isChosen = false;
            _workbench.Choose($"{what}\n開いていない {read.Count} 個のファイルはディスク上で書き換えます。\nディスク上の変更は元に戻せません。\n\n{string.Join('\n', read.Take(8).Select(file => _workbench.Shown(file.Path)))}{(read.Count > 8 ? "\n…" : "")}",
                [("変更(R)", () => { isChosen = true; Try(() => { Write(read); return read; }, Finish, done); })], closed: () => { if (!isChosen) done(false); });
        }, done);

        void Finish(IReadOnlyList<ClosedFile> written)
        {
            if (open.Any(file => file.Document.Buffer.Version != file.Version))
            {
                Try<bool>(() => throw Undo(written, new IOException(Outdated)), _ => { }, done);
                return;
            }
            foreach (var (document, _, edits) in open)
                TextEdits.Apply(document.Buffer, _workbench.ActiveEditor is { } editor && editor.Document == document ? editor.Caret : edits[0].Span.Start, edits);
            if (written.Count > 0)
            {
                server.NoteChangedFiles(written.Select(file => file.Path));
                _workbench.NotifyFilesChanged();
            }
            _workbench.Info($"{files.Sum(file => file.Edits.Count)} か所を変更しました ({open.Count + written.Count} 個のファイル)");
            done(true);
        }
    }, done);

    /// <summary>Works in the background and goes on with the result. After an error in either part the edits are not made.</summary>
    void Try<T>(Func<T> work, Action<T> then, Action<bool> done)
    {
        _workbench.Start(() => Task.FromResult(Guarded(work)), result => Guarded(() => { then(result); return true; }));

        TResult Guarded<TResult>(Func<TResult> part)
        {
            try { return part(); }
            catch { done(false); throw; }
        }
    }

    static ClosedFile Read(FileEdit file)
    {
        if (!File.Exists(file.Path)) throw new IOException($"{Path.GetFileName(file.Path)} がありません");
        var (lines, format, stamp) = TextFile.Load(file.Path, TextEncoding.Utf8);
        if (format.Encoding == TextEncoding.ShiftJis) throw new IOException($"{Path.GetFileName(file.Path)} は {format.EncodingName} なので、言語サーバーが正しく読めていません。開いてからやり直してください");
        var changed = new TextBuffer([.. lines]);
        TextEdits.Apply(changed, default, TextEdits.Fit(lines, file.Edits));
        return new(file.Path, stamp, format, lines, changed.Lines);
    }

    static void Write(IReadOnlyList<ClosedFile> files)
    {
        foreach (var file in files)
        {
            if (FileStamp.Of(file.Path) != file.Stamp) throw new IOException(Outdated);
            try { File.OpenHandle(TextFile.TargetOf(file.Path), FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose(); }
            catch (UnauthorizedAccessException e) { throw new IOException($"{Path.GetFileName(file.Path)} は書き込み禁止です", e); }
        }
        for (var i = 0; i < files.Count; i++)
        {
            try { TextFile.Save(files[i].Path, files[i].After, files[i].Format); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Undo(files.Take(i + 1), e); }
        }
    }

    /// <summary>Puts back what it can.</summary>
    /// <returns>The error for the user, with the files that stay changed.</returns>
    internal static Exception Undo(IEnumerable<ClosedFile> files, Exception cause)
    {
        var stuck = new List<string>();
        foreach (var file in files)
        {
            try { TextFile.Save(file.Path, file.Before, file.Format); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { stuck.Add(file.Path); }
        }
        return stuck.Count == 0 ? cause : new IOException($"{cause.Message} 元に戻せなかったファイル: {string.Join("、", stuck)}", cause);
    }

    /// <summary>As in VS Code, a caret without a selection stands for its line.</summary>
    static TextSpan Whole(EditorView editor, Selection s) => s.IsEmpty ? new(s.Caret with { Column = 0 }, s.Caret with { Column = editor.Document.Buffer[s.Caret.Line].Length }) : s.Span;

    /// <param name="parts">What to format, or null for the whole text.</param>
    void Format(EditorView editor, string feature, Func<EditorView, TextSpan?[]> parts)
    {
        if (_servers.Get(editor.Document, feature) is not { } known) return;
        var (buffer, version) = (editor.Document.Buffer, editor.Document.Buffer.Version);
        var answers = Task.WhenAll(parts(editor).Select(part => known.Server.FormatAsync(known.Uri, editor.Document.Indentation, part)));
        _workbench.Start(() => answers, edits =>
        {
            if (buffer.Version != version) { _workbench.Info("その間に編集されたため、整形しませんでした"); return; }
            var fitting = TextEdits.Fit(buffer.Lines, edits.SelectMany(part => part).Distinct());
            editor.Edit((_, selections) => Format(buffer, selections, fitting));
            _workbench.Info(buffer.Version == version ? "整形する場所はありませんでした" : "整形しました");
        });
    }

    static Selections Format(TextBuffer buffer, Selections selections, IReadOnlyList<TextEdit> edits)
    {
        if (!edits.Any(edit => selections.Any(s => edit.Span.Start < s.Caret && s.Caret < edit.Span.End)))
            return buffer.EditAround(selections, () => TextEdits.Apply(buffer, selections.Main.Caret, edits));
        // Many servers replace the whole text. The carets would end up at its end.
        var formatted = new TextBuffer([.. buffer.Lines]);
        TextEdits.Apply(formatted, default, edits);
        var hunks = LineDiff.Compute(buffer.Lines, formatted.Lines);
        return buffer.Edit(selections, () =>
        {
            buffer.SetLines(formatted.Lines);
            return selections.Map(s => hunks.Any(hunk => hunk.OldStart <= s.Caret.Line && s.Caret.Line < hunk.OldEnd) ? Selection.At(Moved(s.Caret)) : new(Moved(s.Anchor), Moved(s.Caret)));
        });

        Position Moved(Position p)
        {
            var above = hunks.LastOrDefault(hunk => hunk.OldStart <= p.Line);
            var line = p.Line < above.OldEnd
                ? Math.Max(above.NewStart, Math.Min(above.NewStart + p.Line - above.OldStart, above.NewEnd - 1))
                : p.Line + above.NewEnd - above.OldEnd;
            return buffer.Clamp(p with { Line = line });
        }
    }
}
