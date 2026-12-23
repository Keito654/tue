using CsTtt.App;
using CsTtt.Editing;
using CsTtt.Settings;
using CsTtt.Text;

namespace CsTtt.Search;

/// <summary>Replaces matches in files. Open files are changed in the editor, so that the change can be undone there.</summary>
sealed class Replacer(Workbench workbench)
{
    const string Changed = "検索後に変更されています";

    /// <summary>Replaces what a search found and reports the outcome.</summary>
    /// <param name="only">Replaces just this match instead of the whole files.</param>
    public async void Run(TextQuery query, string template, IReadOnlyList<FileMatches> files, LineMatch? only, Action then)
    {
        var (count, changed, unsaved, skipped) = (0, 0, 0, new List<string>());
        await Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (file, _) =>
        {
            var (replaced, isSaved, problem) = await ReplaceAsync(query, template, file, only).ConfigureAwait(false);
            lock (skipped)
            {
                count += replaced;
                if (problem is not null) skipped.Add($"{Path.GetFileName(file.Path)} ({problem})");
                else { changed++; if (!isSaved) unsaved++; }
            }
        }).ConfigureAwait(false);
        workbench.Post(() =>
        {
            workbench.NotifyFilesChanged();
            var message = $"{changed} 個のファイルで {count} 件を置換しました{(unsaved > 0 ? $" (未保存 {unsaved} 個)" : "")}";
            if (skipped.Count == 0) workbench.Info(message);
            else workbench.Error($"{skipped.Count} 個のファイルを飛ばしました: {string.Join(", ", skipped.Take(3))}{(skipped.Count > 3 ? " など" : "")}。{message}");
            then();
        });
    }

    async Task<(int Count, bool IsSaved, string? Problem)> ReplaceAsync(TextQuery query, string template, FileMatches file, LineMatch? only)
    {
        try
        {
            var (document, lines, version) = await OnUi(() => workbench.FindDocument(file.Path) is { } d ? (d, d.Buffer.Lines.ToList(), d.Buffer.Version) : (null, [], 0)).ConfigureAwait(false);
            var (format, stamp) = (TextFormat.Default, default(FileStamp?));
            if (document is null) (lines, format, stamp) = TextFile.Load(file.Path, workbench.Settings.Editor.Encoding);

            // Asking again on the text at hand is what keeps files safe that changed since the search.
            var found = await Ripgrep.ReplacementsAsync(query, template, lines).ConfigureAwait(false);
            var isAsShown = found.Take(file.Matches.Count).Select(r => r.Match).SequenceEqual(file.Matches) && (file.IsCut || found.Count == file.Matches.Count);
            if (only is not null) isAsShown = (found = found.FindAll(r => r.Match == only)).Count == 1;
            if (!isAsShown) return (0, true, Changed);

            var edits = Ripgrep.Edits(lines, found).ToList();
            if (document is not null) return await OnUi(() => Apply(document, version, edits, found.Count)).ConfigureAwait(false);
            foreach (var edit in edits) lines[edit.Line] = string.Concat(lines[edit.Line].AsSpan(0, edit.Start), edit.Text, lines[edit.Line].AsSpan(edit.End));
            if (FileStamp.Of(file.Path) != stamp) return (0, true, Changed);
            TextFile.Save(file.Path, lines, format);
            return (found.Count, true, null);
        }
        catch (NotTextException) { return (0, true, "対応していない文字コードです"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (0, true, e.Message); }
    }

    /// <summary>Changes an open file as one undo step. It is saved too, unless it already had changes the user has not saved.</summary>
    static (int Count, bool IsSaved, string? Problem) Apply(Document document, int version, List<LineEdit> edits, int count)
    {
        var save = !document.IsDirty;
        if (document.Buffer.Version != version || save && document.ChangedOnDisk) return (0, true, Changed);
        document.Buffer.Edit(edits[0].Span.Start, () => { foreach (var edit in edits) document.Buffer.Replace(edit.Span, edit.Text); });
        // Only the matches may change, not the end of the file.
        try { if (save) document.Save(new EditorSettings { InsertFinalNewline = false, TrimTrailingWhitespace = false }); }
        catch (NotEncodableException) { save = false; }
        return (count, save, null);
    }

    Task<T> OnUi<T>(Func<T> read)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        workbench.Post(() =>
        {
            try { done.SetResult(read()); }
            catch (Exception e) { done.SetException(e); }
        });
        return done.Task;
    }
}
