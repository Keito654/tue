using Tue.App;
using Tue.Editing;
using Tue.Settings;
using Tue.Text;

namespace Tue.Markdown;

static class MarkdownFeature
{
    public static bool IsEditingEnabled(AppSettings settings, Document? document)
        => settings.Markdown.Editing && IsMarkdownFile(document);

    public static bool IsMarkdownFile(Document? document)
        => document is { IsReadOnly: false, Storage: null, Path: { } path } && IsMarkdownExtension(path);

    static bool IsMarkdownSource(Document? document)
        => document is { IsReadOnly: false, Storage: null } && (document.Path is null || IsMarkdownExtension(document.Path));

    static bool IsMarkdownExtension(string path)
        => Path.GetExtension(path).ToLowerInvariant() is ".md" or ".markdown";

    public static void Register(Workbench workbench)
    {
        var external = new ExternalPreview(workbench);
        workbench.Commands.Add("markdown.preview", "Markdown プレビュー", "ctrl+shift+v|shift+cmd+v|ctrl+k shift+v", Scope.App, () =>
        {
            if (workbench.ActiveTab is PreviewTab preview)
            {
                var file = new FileTab(preview.Document, () => workbench.Settings.Editor);
                file.Editor.GoTo(new(preview.SourceLine, 0));
                Open(file);
            }
            else if (FindSource() is var (document, line)) ((PreviewTab)Open(new PreviewTab(workbench, document))).ShowSource(line);
        });
        workbench.Commands.Add("markdown.previewRight", "Markdown プレビューを右に分割して開く", "ctrl+k v", Scope.App, () =>
        {
            var group = workbench.Editors.Active;
            if (FindSource() is not var (document, line)) return;
            if (workbench.Editors.Split(sideBySide: true) is null) { workbench.Error("これ以上は分割できません"); return; }
            ((PreviewTab)workbench.OpenTab(new PreviewTab(workbench, document), focus: false)).ShowSource(line);
            workbench.Editors.Active = group;
            workbench.Editors.FocusActive();
        });
        workbench.Commands.Add("markdown.previewBrowser", "Markdown プレビューをブラウザで開く", "ctrl+k shift+b", Scope.App, () =>
        {
            if (FindSource() is var (document, _)) external.Open(document);
        });

        EditMarkdown("markdown.toggleBold", "Markdown: 太字の切り替え", "ctrl+b|cmd+b", (b, s) => MarkdownEdits.ToggleInline(b, s, InlineStyle.Bold));
        EditMarkdown("markdown.toggleItalic", "Markdown: 斜体の切り替え", "ctrl+i|cmd+i|alt+i", (b, s) => MarkdownEdits.ToggleInline(b, s, InlineStyle.Italic));
        EditMarkdown("markdown.toggleStrikethrough", "Markdown: 取り消し線の切り替え", "alt+s", (b, s) => MarkdownEdits.ToggleInline(b, s, InlineStyle.Strikethrough));
        EditMarkdown("markdown.toggleCodeSpan", "Markdown: インラインコードの切り替え", null, (b, s) => MarkdownEdits.ToggleInline(b, s, InlineStyle.Code));
        EditMarkdown("markdown.headingUp", "Markdown: 見出しレベルを上げる", "ctrl+shift+]|alt+cmd+]|ctrl+k shift+]", (b, s) => MarkdownEdits.ChangeHeading(b, s, 1));
        EditMarkdown("markdown.headingDown", "Markdown: 見出しレベルを下げる", "ctrl+shift+[|alt+cmd+[|ctrl+k shift+[", (b, s) => MarkdownEdits.ChangeHeading(b, s, -1));
        EditMarkdown("markdown.toggleTaskList", "Markdown: タスクリストの切り替え", "alt+c", MarkdownEdits.ToggleTaskList);
        EditMarkdown("markdown.toggleList", "Markdown: リスト形式の切り替え", null, MarkdownEdits.ToggleList);
        EditMarkdown("markdown.renumberLists", "Markdown: 番号付きリストの番号を振り直す", null, MarkdownEdits.RenumberLists);
        MarkdownCommand("markdown.formatTable", "Markdown: テーブルを整形", null, editor =>
        {
            var (changed, found) = (false, false);
            editor.Edit((b, s) =>
            {
                var result = MarkdownTable.FormatAtSelection(b, s, WidthOf(editor));
                (changed, found) = (result.Changed, result.Found);
                return result.Selections;
            });
            workbench.Info(!found ? "カーソルの位置にテーブルがありません" : changed ? "テーブルを整形しました" : "テーブルはすでに整形されています");
        });

        workbench.BuiltInFormatter = new(document => IsEditingEnabled(workbench.Settings, document), FormatMarkdown);

        void EditMarkdown(string id, string title, string? keys, Func<TextBuffer, Selections, Selections> edit)
            => MarkdownCommand(id, title, keys, editor => editor.Edit(edit));

        void MarkdownCommand(string id, string title, string? keys, Action<EditorView> action)
            => workbench.Commands.Add(id, title, keys, Scope.Editor, () =>
            {
                if (!workbench.Settings.Markdown.Editing) workbench.Info("設定 markdown.editing をオンにすると使えます");
                else if (workbench.ActiveEditor is { } editor && IsMarkdownSource(editor.Document)) action(editor);
                else workbench.Info("Markdown のファイルを開いているときに使えます");
            }, when: () => IsEditingEnabled(workbench.Settings, workbench.ActiveEditor?.Document));

        static bool FormatMarkdown(EditorView editor, bool selectionOnly)
        {
            var changed = false;
            editor.Edit((b, s) =>
            {
                var width = WidthOf(editor);
                var result = selectionOnly ? MarkdownTable.FormatRange(b, s, width) : MarkdownTable.FormatDocument(b, s, width);
                changed = result.Changed;
                return result.Selections;
            });
            return changed;
        }

        static Func<string, int> WidthOf(EditorView editor)
        {
            var tabSize = Math.Max(1, editor.Document.Indentation.Size);
            return text => CellText.Width(text, tabSize);
        }

        Tab Open(Tab tab)
        {
            var editors = workbench.Editors;
            if (editors.Groups.OrderBy(group => group != editors.Active).FirstOrDefault(group => group.Tabs.Any(t => t.Key == tab.Key)) is { } group) editors.Active = group;
            return workbench.OpenTab(tab);
        }

        (Document Document, int Line)? FindSource()
        {
            switch (workbench.ActiveTab)
            {
                case PreviewTab preview: return (preview.Document, preview.SourceLine);
                case { Document: { } document, Editor: { } editor } when IsMarkdownSource(document): return (document, editor.Caret.Line);
                default: workbench.Info("Markdown のファイルを開いているときに使えます"); return null;
            }
        }
    }
}
