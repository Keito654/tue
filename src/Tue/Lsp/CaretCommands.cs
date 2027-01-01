using Tue.App;
using Tue.Editing;
using Tue.Markdown;
using Tue.Text;
using XenoAtom.Terminal;

namespace Tue.Lsp;

sealed class CaretCommands
{
    readonly Workbench _workbench;
    readonly LanguageServers _servers;
    readonly PlacesPanel _references;
    RowList? _box;

    public CaretCommands(Workbench workbench, LanguageServers servers)
    {
        (_workbench, _servers) = (workbench, servers);
        Add("editor.hover", "型と説明を表示", "ctrl+k ctrl+i|ctrl+k i", Hover);
        Add("editor.goToDefinition", "定義へ移動", "f12", editor => Find(editor, "definition", "定義"));
        Add("editor.openDefinitionToSide", "定義を横に開く", "ctrl+k f12|ctrl+k ctrl+f12", editor => Find(editor, "definition", "定義", aside: true));
        Add("editor.goToImplementation", "実装へ移動", "ctrl+f12", editor => Find(editor, "implementation", "実装"));
        Add("editor.goToTypeDefinition", "型の定義へ移動", "ctrl+k shift+d", editor => Find(editor, "typeDefinition", "型の定義"));
        Add("editor.findReferences", "参照を検索", "shift+f12|shift+alt+f12", editor => Find(editor, "references", "参照"));
        _references = new PlacesPanel(workbench, "references", "参照", "「参照を検索」で見つかった場所がここに残ります");
        workbench.BottomPanels.Add(_references);
        workbench.Commands.Add("panel.references", "参照のパネル", null, Scope.App, () => workbench.ShowPanel(_references));
        workbench.CaretMoved += () => { if (_box is { } box && workbench.ActiveEditor is { } editor && editor.Popup == box) editor.ClosePopup(); };

        void Add(string id, string title, string keys, Action<EditorView> run) => workbench.Commands.Add(id, title, keys, Scope.Editor, () => run(workbench.ActiveEditor!));
    }

    void Hover(EditorView editor)
    {
        const int widest = 68;
        var at = editor.Caret;
        MarkdownRow[] problems = [.. editor.Document.Problems.Where(p => p.Span.Start <= at && at <= p.Span.End).OrderBy(p => p.Severity).SelectMany(p => TextWrap.Lines(p.Source.Length > 0 ? $"{p.Message} ({p.Source})" : p.Message, widest).Select(line => new MarkdownRow(line, [new(0, line.Length, XenoAtom.Terminal.UI.Style.None.WithForeground(p.Severity.ColorOf()))], 0)))];
        _box = null;
        if (problems.Length > 0) Show(problems);
        var first = _box;
        if (_servers.Get(editor.Document, "hover", isQuiet: problems.Length > 0) is not { } known) return;
        _workbench.Ask(editor, known.Server.HoverAsync(known.Uri, at), hover =>
        {
            // The user closed the box with the problems before the answer came.
            if (first is not null && editor.Popup != first) return;
            var text = hover.Text.Trim();
            if (text.Length > 0) Show([.. problems, .. problems.Length > 0 ? [new MarkdownRow("", [], 0)] : (MarkdownRow[])[], .. hover.IsMarkdown ? MarkdownLayout.Render(text, widest) : TextWrap.Lines(text, widest).Select(line => new MarkdownRow(line, [], 0))]);
            else if (first is null) _workbench.Info("ここには説明がありません");
        });

        void Show(IReadOnlyList<MarkdownRow> rows)
        {
            var code = new CodeColors(_workbench.Post, () => _box?.Redraw());
            code.Read(rows);
            var box = _box = new RowList
            {
                IsPopup = true,
                Count = () => rows.Count, Draw = (buffer, row, area, style) => buffer.Write(area.X + 1, area.Y, rows[row].Text, style, _workbench.Settings.Editor.SyntaxHighlight ? code.SpansOf(rows[row]) : rows[row].Spans),
                Pressed = (_, _) => editor.ClosePopup(), IsClickable = _ => false,
                Key = e =>
                {
                    if (rows.Count > editor.Popup!.Bounds.Height && editor.Popup.Scroll(e.Key)) return true;
                    editor.ClosePopup();
                    return e.Key == TerminalKey.Escape;
                },
            };
            editor.ShowPopup(box, at, rows.Max(row => CellText.Width(row.Text, 4)) + 2, new(LongestList: 12, IsAbove: true));
        }
    }

    void Find(EditorView editor, string feature, string name, bool aside = false)
    {
        if (_servers.Get(editor.Document, feature) is not { } known) return;
        _workbench.Ask(editor, known.Server.FindAsync(feature, known.Uri, editor.Caret), found =>
        {
            found = [.. found.Distinct().OrderBy(place => place.Path, StringComparer.Ordinal).ThenBy(place => place.Span.Start)];
            if (found.Count == 0) { _workbench.Info($"{name}が見つかりませんでした"); return; }
            if (found.Count == 1 && feature != "references") { Jump(found[0]); return; }
            var texts = found.Select(place => _workbench.FindDocument(place.Path)?.Buffer is { } open ? open[Math.Min(place.Span.Start.Line, open.LineCount - 1)] : null).ToArray();
            _workbench.Ask(editor, Task.Run(() => Read(found, texts)), lines =>
            {
                ListRow[] rows = [.. found.Zip(lines, (place, line) => _workbench.RowOf(place, line.Trim(), Palette.Muted, () => Jump(place)))];
                if (feature == "references") _references.Show(rows);
                Picker.Show(_workbench, $"{name} ({found.Count} 件)", "ファイル名や行の内容で絞り込み", rows);
            });
        });

        void Jump(Location to) => _workbench.JumpTo(to.Path, to.Span.Start, aside);
    }

    string[] Read(IReadOnlyList<Location> places, string?[] texts)
    {
        var files = new Dictionary<string, IReadOnlyList<string>>();
        return [.. places.Zip(texts, (place, text) => text ?? LinesOf(place.Path).ElementAtOrDefault(place.Span.Start.Line) ?? "")];

        IReadOnlyList<string> LinesOf(string path)
        {
            if (files.TryGetValue(path, out var lines)) return lines;
            try { return files[path] = TextFile.Load(path, _workbench.Settings.Editor.Encoding).Lines; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return files[path] = []; }
        }
    }
}
