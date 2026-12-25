using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;

namespace Tue.App;

interface IHasMenu
{
    void OpenMenu();
}

sealed partial class Workbench
{
    public Func<EditorView, IEnumerable<string?>> CodeMenu { get; set; } = _ => [];

    void ShowMenu(EditorView editor, int x, int y)
    {
        Focus(editor);
        string?[] code = [.. CodeMenu(editor)];
        IEnumerable<string?> ids = editor.Document.IsReadOnly
            ? ["editor.copy", null, "editor.selectAll", null, "search.find", "editor.goToLine"]
            : ["editor.undo", "editor.redo", null, "editor.cut", "editor.copy", "editor.paste", null, "editor.selectAll", null, "search.find", "search.replace", "editor.goToLine"];
        ContextMenu.Show(editor, Entries([.. code, .. code.Length > 0 ? [null] : (string?[])[], .. ids]), x, y);
    }

    void ShowMenuOfFocus()
    {
        for (var visual = Focused; visual is not null; visual = visual.Parent)
        {
            if (visual is not IHasMenu owner) continue;
            owner.OpenMenu();
            return;
        }
    }

    public void TogglePanel(IPanel panel)
    {
        if (Sidebar is { IsVisible: true, HasFocusWithin: true } && Sidebar.Current == panel) FocusMain();
        else ShowPanel(panel);
    }
}
