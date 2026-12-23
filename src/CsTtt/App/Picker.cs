using XenoAtom.Terminal;
using XenoAtom.Terminal.UI.Controls;

namespace CsTtt.App;

static class Picker
{
    /// <summary>Shows a list that typing narrows down. The chosen row opens after the dialog has given the focus back.</summary>
    public static void Show(Workbench workbench, string title, string placeholder, IReadOnlyList<ListRow> all)
    {
        Dialog dialog = null!;
        var (rows, screen) = (all, workbench.View.Bounds);
        var input = new InputBox(placeholder);
        var list = new RowList
        {
            Count = () => rows.Count, Draw = (buffer, row, area, style) => rows[row].Draw(buffer, area, style),
            Pressed = (row, e) => { if (e.Button == TerminalMouseButton.Left) Open(row); },
            Placeholder = () => "見つかりませんでした", MinWidth = Math.Clamp(screen.Width - 4, 0, 72), MinHeight = Math.Clamp(screen.Height - 4, 0, 14),
        };
        input.Edited += () =>
        {
            var words = input.Value.Split([' ', '\u3000'], StringSplitOptions.RemoveEmptyEntries);
            rows = [.. all.Where(row => row.Contains(words))];
            list.Select(0);
        };
        input.Intercept = e =>
        {
            if (e.Key != TerminalKey.Enter) return list.Move(e.Key);
            Open(list.Selected);
            return true;
        };
        dialog = workbench.Show(title, new VStack(input, list).Spacing(1));
        list.Select(0);
        workbench.Focus(input);

        void Open(int row)
        {
            if (row < 0) return;
            dialog.Close();
            workbench.Post(rows[row].Open!);
        }
    }
}
