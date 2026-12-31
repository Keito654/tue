using Tue.App;
using Tue.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.Editing;

sealed partial class EditorView
{
    public readonly record struct PopupLayout(int TextStart = 1, int LongestList = 10, bool IsAbove = false)
    {
        public PopupLayout() : this(1) { }
    }

    readonly State<RowList?> _popup = new(null);
    Position _popupAt;
    int _popupWidth;
    PopupLayout _popupLayout;
    Rectangle _popupBox;

    /// <summary>
    /// A list over the text, whose <see cref="RowList.Key"/> sees every key first. The popups of the framework take the focus,
    /// and then what the user types or composes with an IME would go to the wrong place.
    /// </summary>
    public RowList? Popup { get => _popup.Value; private set => _popup.Value = value; }

    public void ShowPopup(RowList popup, Position at, int width, PopupLayout? layout = null)
    {
        ClosePopup();
        (Popup, _popupAt, _popupWidth, _popupLayout) = (popup, at, width, layout ?? new());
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
        var y = view.Y + Rows.RowOf(_popupAt) - _topRow;
        var (above, below) = (y - view.Y, view.Bottom - y - 1);
        var wanted = Math.Min(popup.Count(), _popupLayout.LongestList) + 2;
        var isBelow = _popupLayout.IsAbove ? wanted > above && below > above : wanted <= below || below >= above;
        var height = Math.Min(wanted, isBelow ? below : above);
        if (!HasFocus || above < 0 || y >= TextBottom || height <= 0)
        {
            _popupBox = default;
            popup.Arrange(new(view.X, view.Y, 0, 0));
            BindingManager.Current.RunAfterTracking(ClosePopup);
            return;
        }
        var frame = height > 2 ? 1 : 0;
        var scrollBar = popup.Count() > height - 2 * frame ? 1 : 0;
        var width = Math.Min(_popupWidth + scrollBar + 2 * frame, view.Width - 1);
        var x = view.X + GutterWidth + CellOf(_popupAt) - LeftCell - _popupLayout.TextStart - frame;
        _popupBox = new(Math.Clamp(x, view.X, view.Right - 1 - width), isBelow ? y + 1 : y - height, width, height);
        popup.Arrange(new(_popupBox.X + frame, _popupBox.Y + frame, width - 2 * frame, height - 2 * frame));
    }

    public (string Text, (int Start, int End) Marked)? CallHint { get; set { if (field != value) { field = value; Redraw(); } } }
    /// <summary>What to do when the user closes the hint.</summary>
    public Action? CallHintClosed { private get; set; }

    void RenderCallHint(CellBuffer buffer)
    {
        if (CallHint is not var (text, marked) || !HasFocus) return;
        const int widest = 76;
        var y = Bounds.Y + Rows.RowOf(Caret) - _topRow;
        var cells = Math.Min(widest, Bounds.Width - 3);
        if (y < Bounds.Y || y >= TextBottom || cells <= 0) return;
        var rows = TextWrap.Rows(text, cells).ToArray();
        var (width, height) = (rows.Max(row => CellText.Width(text.AsSpan(row.Start..row.End), 4)) + 2, rows.Length + 2);
        // A wide character can be wider than all the room there is.
        var x = Math.Max(Bounds.X, Math.Min(Bounds.X + GutterWidth + CaretCell - LeftCell, Bounds.Right - 1 - width));
        if ((Fitting(y - height) ?? Fitting(y + 1)) is not { } box) return;
        buffer.DrawBox(box, Palette.PopupBase);
        foreach (var (i, (start, end)) in rows.Index())
        {
            var (from, to) = (Math.Max(marked.Start, start), Math.Min(marked.End, end));
            buffer.Write(x + 1, box.Y + 1 + i, text[start..end], Palette.PopupBase, from < to ? [new StyledSpan(from - start, to - start, Palette.PopupSelectedRow)] : []);
        }

        Rectangle? Fitting(int top)
        {
            var isFree = Popup is null || top + height <= _popupBox.Y || top >= _popupBox.Bottom;
            return top >= Bounds.Y && top + height <= Bounds.Bottom && isFree ? new(x, top, width, height) : null;
        }
    }

    void RenderPopupBox(CellBuffer buffer)
    {
        if (Popup is not null && _popupBox.Height > 2) buffer.DrawBox(_popupBox, Palette.PopupBase);
    }
}
