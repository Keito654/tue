using CsTtt.App;
using CsTtt.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;

namespace CsTtt.Editing;

sealed partial class EditorView
{
    const int LongestPopup = 12;

    readonly State<RowList?> _popup = new(null);
    Position _popupAt;
    int _popupWidth;

    /// <summary>
    /// A list over the text, whose <see cref="RowList.Key"/> sees every key first. The popups of the framework take the focus,
    /// and then what the user types or composes with an IME would go to the wrong place.
    /// </summary>
    public RowList? Popup { get => _popup.Value; private set => _popup.Value = value; }

    public void ShowPopup(RowList popup, Position at, int width)
    {
        ClosePopup();
        (Popup, _popupAt, _popupWidth) = (popup, at, width);
        AttachChild(popup);
        Redraw();
    }

    public void ClosePopup()
    {
        if (Popup is not { } popup) return;
        Popup = null;
        DetachChild(popup);
        Redraw();
    }

    protected override int ChildrenCount => Popup is null ? 0 : 1;
    protected override Visual GetChild(int index) => Popup!;

    void ArrangePopup(in Rectangle view)
    {
        if (Popup is not { } popup) return;
        _ = _version.Value;
        var y = view.Y + Rows.RowOf(_popupAt.Line) - _topRow;
        var (above, below) = (y - view.Y, view.Bottom - y - 1);
        var wanted = Math.Min(popup.Count(), LongestPopup);
        var isBelow = wanted <= below || below >= above;
        var height = Math.Min(wanted, isBelow ? below : above);
        if (!HasFocus || above < 0 || below < 0 || height <= 0)
        {
            popup.Arrange(new(view.X, view.Y, 0, 0));
            BindingManager.Current.RunAfterTracking(ClosePopup);
            return;
        }
        var width = Math.Min(_popupWidth, view.Width - 1);
        // One cell to the left, so that the text of the list starts below the text of the line.
        var x = view.X + GutterWidth - 1 + CellText.CellAt(Buffer[_popupAt.Line], _popupAt.Column, TabSize) - _leftCell;
        popup.Arrange(new(Math.Clamp(x, view.X, view.Right - 1 - width), isBelow ? y + 1 : y - height, width, height));
    }
}
