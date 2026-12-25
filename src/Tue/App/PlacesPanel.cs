using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;

namespace Tue.App;

/// <summary>A list of places in files, below the editors. It stays there while the user goes from one place to the next.</summary>
/// <param name="empty">What stands there without any rows.</param>
sealed class PlacesPanel : IPanel
{
    readonly Workbench _workbench;
    readonly RowList _list;
    IReadOnlyList<ListRow> _rows = [];

    public PlacesPanel(Workbench workbench, string id, string title, string empty)
    {
        (_workbench, Id, Title) = (workbench, id, title);
        _list = new RowList
        {
            Count = () => _rows.Count,
            Draw = (buffer, row, area, style) => _rows[row].Draw(buffer, area, style),
            Pressed = (row, e) => { if (row >= 0 && e.Button == TerminalMouseButton.Left) _rows[row].Open?.Invoke(); },
            DoubleClicked = (row, _) => Go(row),
            Key = e =>
            {
                if (e.Key == TerminalKey.Enter) Go(_list!.Selected);
                return e.Key == TerminalKey.Enter;
            },
            Placeholder = () => empty,
        };
    }

    public string Id { get; }
    public string Title { get; }
    public Action? Shown { get; init; }
    public string Note => _rows.Count > 0 ? $"{_rows.Count} 件" : "";
    public Visual View => _list;
    public Visual FocusTarget => _list;
    public void OnShown() => Shown?.Invoke();

    public bool IsShown => _workbench.IsBottomPanelVisible && _workbench.BottomPanels.Current == this;

    public void Show(IReadOnlyList<ListRow> rows)
    {
        _rows = rows;
        _list.Select(_list.Selected, reveal: false);
        _workbench.BottomPanels.Redraw();
    }

    void Go(int row)
    {
        if (row < 0) return;
        _rows[row].Open?.Invoke();
        _workbench.Editors.FocusActive();
    }
}
