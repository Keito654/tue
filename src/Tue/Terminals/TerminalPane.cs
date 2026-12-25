using System.Text;
using Tue.App;
using Tue.Editing;
using Tue.Settings;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;
using XTerm.Buffer;
using XTerm.Common;
using XTerm.Input;
using XTerm.Selection;

namespace Tue.Terminals;

sealed class TerminalPane : Visual, ICursorProvider, IHasScope, ITakesText
{
    readonly Workbench _workbench;
    readonly TerminalSession _session;
    readonly State<int> _version = new(0);
    (int X, int Y)? _pressed;
    bool _reportedFocus;

    public TerminalPane(Workbench workbench)
    {
        _workbench = workbench;
        Gate = new TextGate(this, Type, OnKey);
        _session = new TerminalSession(workbench.Settings.Terminal, workbench.Root, workbench.Post);
        _session.Changed += Redraw;
        _session.TitleChanged += () => Retitled?.Invoke();
        _session.Ended += error => { if (error is not null) workbench.Error(error); Ended?.Invoke(); };
        workbench.Closing += StopAndWait;
        workbench.SettingsChanged += Fit;
        Focusable = true;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
    }

    public TextGate Gate { get; }
    public Scope Scope => Scope.Terminal;
    public string Title => _session.Title;
    public Action? Retitled { get; set; }
    public Action? Ended { get; set; }
    public Func<IEnumerable<MenuItem>> OwnerMenu { get; set; } = () => [];

    public async void Stop()
    {
        _workbench.SettingsChanged -= Fit;
        await _session.Stop().ConfigureAwait(false);
        _workbench.Post(() => _workbench.Closing -= StopAndWait);
    }

    void StopAndWait() => _session.Stop().Wait(TimeSpan.FromSeconds(1));

    XTerm.Terminal Screen => _session.Screen;
    void Redraw() => _version.Value++;
    /// <summary>Changes with everything that the terminal shows.</summary>
    public int Version => _version.Value;

    protected override void OnTextInput(TextInputEventArgs e) => Gate.OnText(e);

    protected override void OnPaste(PasteEventArgs e)
    {
        Paste(e.Text);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e) => Gate.OnKey(e);

    void OnKey(KeyEventArgs e)
    {
        e.Handled = true;
        var shift = e.Modifiers.HasFlag(TerminalModifiers.Shift);
        switch (e.Key, e.Char)
        {
            case (TerminalKey.PageUp, _) when shift && !Screen.IsAlternateBufferActive: Scroll(-Screen.Rows / 2); break;
            case (TerminalKey.PageDown, _) when shift && !Screen.IsAlternateBufferActive: Scroll(Screen.Rows / 2); break;
            case (_, TerminalChar.CtrlC) when Screen.Selection.HasSelection: CopySelection(); break;
            case (_, TerminalChar.CtrlV) when _workbench.Settings.Terminal.CtrlVPastes: Paste(); break;
            default:
                if (TerminalKeys.Encode(e, Screen) is { } keys) Type(keys);
                else e.Handled = false;
                break;
        }
    }

    void Type(string text)
    {
        ShowInput();
        _session.Type(text);
    }

    public void Paste() => Paste(_workbench.Copied);

    void Paste(string text)
    {
        ShowInput();
        Screen.Paste(text);
    }

    void ShowInput()
    {
        if (Screen.Buffer.IsAtBottom && !Screen.Selection.HasSelection) return;
        Screen.Selection.ClearSelection();
        Screen.ScrollToBottom();
        Redraw();
    }

    void Scroll(int lines)
    {
        Screen.ScrollLines(lines);
        Redraw();
    }

    public void CopySelection()
    {
        if (!Screen.Selection.HasSelection) return;
        _workbench.Copy(string.Join('\n', Screen.Selection.GetSelectionText().Split('\n').Select(line => line.TrimEnd())));
        Screen.Selection.ClearSelection();
        Redraw();
    }

    bool IsForProgram(PointerEventArgs e) => Screen.MouseTrackingMode != MouseTrackingMode.None && !e.Modifiers.HasFlag(TerminalModifiers.Shift);

    bool Report(PointerEventArgs e, MouseButton button, MouseEventType type)
    {
        if (!IsForProgram(e)) return false;
        var (x, y) = CellAt(e);
        _session.Send(Screen.GenerateMouseEvent(button, x, y, type, TerminalKeys.Modifiers(e.Modifiers)));
        return e.Handled = true;
    }

    (int X, int Y) CellAt(PointerEventArgs e) => (Math.Clamp(e.LocalX - Padding, 0, Screen.Cols - 1), Math.Clamp(e.LocalY, 0, Screen.Rows - 1));

    static MouseButton ButtonOf(PointerEventArgs e) => e.Button switch
    {
        TerminalMouseButton.Left => MouseButton.Left,
        TerminalMouseButton.Middle => MouseButton.Middle,
        TerminalMouseButton.Right => MouseButton.Right,
        _ => MouseButton.None,
    };

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.IsSecondReport() && (IsForProgram(e) || e.Button != TerminalMouseButton.Left)) { e.Handled = true; return; }
        if (Report(e, ButtonOf(e), MouseEventType.Down)) return;
        e.Handled = true;
        if (e.Button == TerminalMouseButton.Right)
        {
            ContextMenu.Show(this, [new MenuItem("コピー", CopySelection), new MenuItem("貼り付け", Paste), MenuItem.Separator(), .. OwnerMenu()], e.UiX, e.UiY);
            return;
        }
        if (e.Button != TerminalMouseButton.Left) return;
        var (x, y) = CellAt(e);
        Screen.Selection.ClearSelection();
        if (e.IsSecondReport()) Screen.Selection.StartSelection(x, y, SelectionMode.Word);
        else _pressed = (x, y);
        Redraw();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_pressed is not { } start)
        {
            Report(e, ButtonOf(e), e.Button == TerminalMouseButton.None ? MouseEventType.Move : MouseEventType.Drag);
            return;
        }
        e.Handled = true;
        if (e.LocalY < 0) Scroll(-1);
        else if (e.LocalY >= Screen.Rows) Scroll(1);
        var (x, y) = CellAt(e);
        if (!Screen.Selection.HasSelection)
        {
            if ((x, y) == start) return;
            Screen.Selection.StartSelection(start.X, start.Y);
        }
        Screen.Selection.UpdateSelection(x, y);
        Redraw();
    }

    protected override void OnPointerReleased(PointerEventArgs e)
    {
        if (_pressed is null) { Report(e, ButtonOf(e), MouseEventType.Up); return; }
        _pressed = null;
        Screen.Selection.EndSelection();
    }

    protected override void OnPointerWheel(PointerEventArgs e)
    {
        var up = e.WheelDelta > 0;
        if (e.WheelDelta == 0 || Report(e, up ? MouseButton.WheelUp : MouseButton.WheelDown, up ? MouseEventType.WheelUp : MouseEventType.WheelDown)) return;
        e.Handled = true;
        if (!Screen.IsAlternateBufferActive) Scroll(up ? -3 : 3);
        else if (Screen.AlternateScroll) _session.Send(string.Concat(Enumerable.Repeat(Screen.GenerateKeyInput(up ? Key.UpArrow : Key.DownArrow), 3)));
    }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);

    protected override void ArrangeCore(in Rectangle r)
    {
        base.ArrangeCore(r);
        _workbench.Post(Fit);
    }

    const int LeastColumns = 2;
    /// <summary>The blank columns on each side. A narrow pane has fewer.</summary>
    int Padding => Math.Clamp((Bounds.Width - LeastColumns) / 2, 0, _workbench.Settings.Terminal.PaddingX);
    int Columns => Bounds.Width - 2 * Padding;

    void Fit()
    {
        if (Bounds.Width > 0 && Bounds.Height > 0) _session.StartOrResize(Math.Max(LeastColumns, Columns), Bounds.Height);
        Redraw();
    }

    /// <summary>The real cursor follows the program even when it hides its own, because the IME opens there.</summary>
    public bool TryGetCursorCell(out int x, out int y)
    {
        var buffer = Screen.Buffer;
        (x, y) = (Bounds.X + Padding + Math.Clamp(buffer.X, 0, Math.Max(0, Columns - 1)), Bounds.Y + buffer.YBase + buffer.Y - buffer.YDisp);
        return HasFocus && y >= Bounds.Y && y < Bounds.Bottom;
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        if (HasFocus != _reportedFocus)
        {
            _reportedFocus = HasFocus;
            _session.Send(Screen.GenerateFocusEvent(HasFocus));
        }
        var screen = Screen;
        var termBuffer = screen.Buffer;
        var lines = termBuffer.Lines;
        var yDisp = termBuffer.YDisp;
        var reversed = screen.ReverseVideo;
        var selection = screen.Selection;
        var hasSelection = selection.HasSelection;
        var inverts = _workbench.Settings.Terminal.SelectionStyle == SelectionStyle.Invert;
        var (left, columns, blank) = (Bounds.X + Padding, Columns, Style.None.WithForeground(Palette.TerminalText).WithBackground(Palette.TerminalBackground));
        var hasLast = false;
        AttributeData lastAttr = default;
        var lastSelected = false;
        Style lastStyle = default;
        for (var y = 0; y < Bounds.Height; y++)
        {
            var line = yDisp + y < lines.Length ? lines[yDisp + y] : null;
            var screenY = Bounds.Y + y;
            for (var x = Bounds.X; x < left; x++) buffer.SetCell(x, screenY, new Rune(' '), blank);
            for (var x = left + columns; x < Bounds.Right; x++) buffer.SetCell(x, screenY, new Rune(' '), blank);
            for (var x = 0; x < columns; x++)
            {
                var cell = line is not null && x < line.Length ? line[x] : BufferCell.Space;
                if (cell.Width == 0) continue;
                var selected = hasSelection && selection.IsCellSelected(x, y);
                Style style;
                if (hasLast && selected == lastSelected && cell.Attributes.Equals(lastAttr)) style = lastStyle;
                else
                {
                    style = StyleOf(cell.Attributes, reversed != (selected && inverts), selected && !inverts);
                    (hasLast, lastAttr, lastSelected, lastStyle) = (true, cell.Attributes, selected, style);
                }
                var content = cell.Content;
                if (cell.Width == 1)
                {
                    if (content is { Length: 1 } && content[0] is >= ' ' and < '\x7f')
                        buffer.SetCell(left + x, screenY, new Rune(content[0]), style);
                    else
                    {
                        buffer.SetCell(left + x, screenY, new Rune(' '), style);
                        if (content is { Length: > 0 } && content != " ")
                            buffer.WriteText(left + x, screenY, CellText.Visible(content), style);
                    }
                }
                else
                {
                    // A few scripts are narrower for the framework than for the emulator, so clear every cell first.
                    for (var i = 0; i < cell.Width && x + i < columns; i++) buffer.SetCell(left + x + i, screenY, new Rune(' '), style);
                    if (content is { Length: > 0 } && content != " " && x + cell.Width <= columns)
                        buffer.WriteText(left + x, screenY, CellText.Visible(content), style);
                }
            }
        }
        if (!termBuffer.IsAtBottom) DrawScrollBar(buffer);
    }

    static Style StyleOf(in AttributeData a, bool reversed, bool selected)
    {
        var text = ColorOf(a.GetFgColorKind(), a.GetFgColor(), Palette.TerminalText);
        var background = ColorOf(a.GetBgColorKind(), a.GetBgColor(), Palette.TerminalBackground);
        if (a.IsInverse() != reversed) (text, background) = (background == Color.Default ? Palette.Popup : background, text);
        var style = Style.None.WithForeground(text).WithBackground(selected ? Palette.TerminalSelection : background);
        if (a.IsBold()) style |= TextStyle.Bold;
        if (a.IsDim()) style |= TextStyle.Dim;
        if (a.IsItalic()) style |= TextStyle.Italic;
        if (a.IsUnderline()) style |= TextStyle.Underline;
        if (a.IsBlink()) style |= TextStyle.Blink;
        if (a.IsInvisible()) style |= TextStyle.Hidden;
        if (a.IsStrikethrough()) style |= TextStyle.Strikethrough;
        return style;
    }

    static Color ColorOf(ColorMode kind, int value, Color standard) => kind switch
    {
        ColorMode.Palette16 or ColorMode.Palette256 => value < Palette.Ansi.Length ? Palette.Ansi[value] : Color.Indexed256(value),
        ColorMode.RGB => Rgb((uint)value),
        _ => standard,
    };

    static Color Rgb(uint rgb) => Color.Rgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    void DrawScrollBar(CellBuffer buffer)
    {
        var (height, total) = (Bounds.Height, Screen.Buffer.Lines.Length);
        var size = Math.Max(1, height * height / total);
        var top = Screen.Buffer.YDisp * (height - size) / Math.Max(1, Screen.Buffer.YBase);
        for (var i = 0; i < height; i++)
            buffer.SetCell(Bounds.Right - 1, Bounds.Y + i, new Rune(' '), Palette.Base.WithBackground(i >= top && i < top + size ? Palette.ScrollThumb : Palette.ScrollTrack));
    }
}
