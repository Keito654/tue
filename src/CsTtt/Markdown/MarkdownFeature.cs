using CsTtt.App;
using CsTtt.Editing;

namespace CsTtt.Markdown;

static class MarkdownFeature
{
    public static void Register(Workbench workbench)
    {
        workbench.Commands.Add("markdown.preview", "Markdown プレビュー", "ctrl+k v", Scope.App, () =>
        {
            if (workbench.ActiveTab is PreviewTab preview)
            {
                var file = new FileTab(preview.Document, () => workbench.Settings.Editor);
                file.Editor.GoTo(new(preview.SourceLine, 0));
                Open(file);
            }
            else if (FindSource() is var (document, line)) ((PreviewTab)Open(new PreviewTab(workbench, document))).ShowSource(line);
        });
        workbench.Commands.Add("markdown.previewRight", "Markdown プレビューを右に分割して開く", null, Scope.App, () =>
        {
            var group = workbench.Editors.Active;
            if (FindSource() is not var (document, line)) return;
            if (workbench.Editors.Split(sideBySide: true) is null) { workbench.Error("これ以上は分割できません"); return; }
            ((PreviewTab)workbench.OpenTab(new PreviewTab(workbench, document), focus: false)).ShowSource(line);
            workbench.Editors.Active = group;
            workbench.Editors.FocusActive();
        });
        workbench.AddMenu("表示(V)", "v", "markdown.preview", "markdown.previewRight");

        // Another pane may show the tab already.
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
                case { Document: { IsReadOnly: false, Storage: null } document, Editor: { } editor } when IsMarkdown(document.Path): return (document, editor.Caret.Line);
                default: workbench.Info("Markdown のファイルを開いているときに使えます"); return null;
            }
        }
    }

    static bool IsMarkdown(string? path) => path is null || Path.GetExtension(path).ToLowerInvariant() is ".md" or ".markdown";
}
