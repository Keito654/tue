using System.Text;
using CsTtt.App;
using CsTtt.Editing;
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

namespace CsTtt.Terminals;

/// <summary>Shows a terminal session and sends it keys, text and mouse events.</summary>
sealed class TerminalPane : Visual, ICursorProvider, ITakesRawKeys
{
    // The dark colors of VS Code. The outer terminal's own colors may not be readable on this background.
    static readonly Color[] Ansi = [.. ((uint[])[0x000000, 0xCD3131, 0x0DBC79, 0xE5E510, 0x2472C8, 0xBC3FBC, 0x11A8CD, 0xE5E5E5, 0x666666, 0xF14C4C, 0x23D18B, 0xF5F543, 0x3B8EEA, 0xD670D6, 0x29B8DB, 0xFFFFFF]).Select(Rgb)];

    readonly Workbench _workbench;
    readonly TerminalSession _session;
    readonly TextGate _gate;
    readonly State<int> _version = new(0);
    (int X, int Y)? _pressed;
    bool _reportedFocus;

    public TerminalPane(Workbench workbench)
    {
        _workbench = workbench;
        _gate = new TextGate(this, Type, () => Type("\x7f"));
        _session = new TerminalSession(workbench.Settings.Terminal, workbench.Root, workbench.Post);
        _session.Changed += Redraw;
        _session.TitleChanged += () => Retitled?.Invoke();
        _session.Ended += error => { if (error is not null) workbench.Error(error); Ended?.Invoke(); };
        workbench.Closing += StopAndWait;
        Focusable = true;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
    }

    public string Title => _session.Title;
    /// <summary>Told when the title changed. Belongs to the panel or tab that shows this pane.</summary>
    public Action? Retitled { get; set; }
    /// <summary>Told when the program ended. Belongs to the panel or tab that shows this pane.</summary>
    public Action? Ended { get; set; }
    /// <summary>Entries of the owner for the menu of the right mouse button.</summary>
    public Func<IEnumerable<MenuItem>> OwnerMenu { get; set; } = () => [];

    /// <summary>Ends the program. The app does not exit before that is done.</summary>
    public async void Stop()
    {
        await _session.Stop().ConfigureAwait(false);
        _workbench.Post(() => _workbench.Closing -= StopAndWait);
    }

    void StopAndWait() => _session.Stop().Wait(TimeSpan.FromSeconds(1));

    XTerm.Terminal Screen => _session.Screen;
    void Redraw() => _version.Value++;

    // ---- Keyboard ----

    // Keys that are read together arrive one by one, and then again as one text: "あ", Ctrl+U and "い" end with "あ\x15い".
    // A control character after a letter waits here for that text, so that it is sent once and in its place.
    readonly StringBuilder _together = new();

    protected override void OnTextInput(TextInputEventArgs e)
    {
        var text = e.Text;
        // The text also has the keys that ran a command. Those never came here.
        if (text.Any(char.IsControl)) text = _together.Length > 0 ? _together.ToString() : string.Concat(text.Where(c => !char.IsControl(c)));
        _together.Clear();
        _gate.OnText(new TextInputEventArgs { Text = text });
        e.Handled = true;
    }

    bool WaitsForText(KeyEventArgs e)
    {
        if (e is not { Key: TerminalKey.Unknown, Char: { } c }) return false;
        var isControl = char.IsControl(c);
        if (isControl ? _together.Length == 0 : e.Modifiers != TerminalModifiers.None) return false;
        if (_together.Length == 0) _workbench.Post(SendWaiting);
        _together.Append(c);
        return isControl;
    }

    /// <summary>The text did not come, for example because a command moved the focus.</summary>
    void SendWaiting()
    {
        var keys = string.Concat(_together.ToString().Where(char.IsControl));
        _together.Clear();
        if (keys.Length > 0) Type(keys);
    }

    protected override void OnPaste(PasteEventArgs e)
    {
        Paste(e.Text);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Backspace keeps its place among the other control characters, which the gate does not know.
        if (e.Char != '\x7f' && _gate.OnKey(e)) return;
        e.Handled = true;
        var shift = e.Modifiers.HasFlag(TerminalModifiers.Shift);
        switch (e.Key, e.Char)
        {
            case (TerminalKey.PageUp, _) when shift && !Screen.IsAlternateBufferActive: Scroll(-Screen.Rows / 2); break;
            case (TerminalKey.PageDown, _) when shift && !Screen.IsAlternateBufferActive: Scroll(Screen.Rows / 2); break;
            case (_, TerminalChar.CtrlC) when Screen.Selection.HasSelection: CopySelection(); break;
            // Ctrl+Shift+C with nothing selected must not interrupt the program.
            case (_, TerminalChar.CtrlC) when shift: break;
            case (_, TerminalChar.CtrlV) when shift || _workbench.Settings.Terminal.CtrlVPastes: Paste(_workbench.Copied); break;
            default:
                if (WaitsForText(e)) break;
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

    void Paste(string text)
    {
        ShowInput();
        Screen.Paste(text);
    }

    /// <summary>Goes back to the place where typed text appears.</summary>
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

    void CopySelection()
    {
        if (!Screen.Selection.HasSelection) return;
        _workbench.Copy(string.Join('\n', Screen.Selection.GetSelectionText().Split('\n').Select(line => line.TrimEnd())));
        Screen.Selection.ClearSelection();
        Redraw();
    }

    // ---- Mouse ----

    /// <summary>Gives a mouse event to a program that asked for it. Shift keeps the mouse for selecting text.</summary>
    bool Report(PointerEventArgs e, MouseButton button, MouseEventType type)
    {
        if (Screen.MouseTrackingMode == MouseTrackingMode.None || e.Modifiers.HasFlag(TerminalModifiers.Shift)) return false;
        var (x, y) = CellAt(e);
        _session.Send(Screen.GenerateMouseEvent(button, x, y, type, TerminalKeys.Modifiers(e.Modifiers)));
        return e.Handled = true;
    }

    (int X, int Y) CellAt(PointerEventArgs e) => (Math.Clamp(e.LocalX, 0, Screen.Cols - 1), Math.Clamp(e.LocalY, 0, Screen.Rows - 1));

    static MouseButton ButtonOf(PointerEventArgs e) => e.Button switch
    {
        TerminalMouseButton.Left => MouseButton.Left,
        TerminalMouseButton.Middle => MouseButton.Middle,
        TerminalMouseButton.Right => MouseButton.Right,
        _ => MouseButton.None,
    };

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (Report(e, ButtonOf(e), MouseEventType.Down)) return;
        e.Handled = true;
        if (e.Button == TerminalMouseButton.Right)
        {
            ContextMenu.Show(this, [new MenuItem("コピー", CopySelection), new MenuItem("貼り付け", () => Paste(_workbench.Copied)), MenuItem.Separator(), .. OwnerMenu()], e.UiX, e.UiY);
            return;
        }
        if (e.Button != TerminalMouseButton.Left) return;
        var (x, y) = CellAt(e);
        Screen.Selection.ClearSelection();
        if (e.ClickCount == 2) Screen.Selection.StartSelection(x, y, SelectionMode.Word);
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
        // Dragging past an edge scrolls.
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

    // ---- Drawing ----

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);

    protected override void ArrangeCore(in Rectangle r)
    {
        base.ArrangeCore(r);
        // Parents arrange their children with a temporary size first. The program must see only the final one.
        _workbench.Post(Fit);
    }

    void Fit()
    {
        if (Bounds.Width > 0 && Bounds.Height > 0) _session.Resize(Math.Max(2, Bounds.Width), Bounds.Height);
    }

    /// <summary>The real cursor follows the program even when it hides its own, because the IME opens there.</summary>
    public bool TryGetCursorCell(out int x, out int y)
    {
        var buffer = Screen.Buffer;
        (x, y) = (Bounds.X + Math.Clamp(buffer.X, 0, Math.Max(0, Bounds.Width - 1)), Bounds.Y + buffer.YBase + buffer.Y - buffer.YDisp);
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
        for (var y = 0; y < Bounds.Height; y++)
        {
            var line = Screen.Buffer.YDisp + y < Screen.Buffer.Lines.Length ? Screen.Buffer.Lines[Screen.Buffer.YDisp + y] : null;
            for (var x = 0; x < Bounds.Width; x++) Draw(buffer, x, y, line is not null && x < line.Length ? line[x] : BufferCell.Space);
        }
        if (!Screen.Buffer.IsAtBottom) DrawScrollBar(buffer);
    }

    void Draw(CellBuffer buffer, int x, int y, in BufferCell cell)
    {
        if (cell.Width == 0) return;
        var style = StyleOf(cell.Attributes, Screen.ReverseVideo, Screen.Selection.IsCellSelected(x, y));
        // A few scripts are narrower for the framework than for the emulator, so clear every cell first.
        for (var i = 0; i < cell.Width && x + i < Bounds.Width; i++) buffer.SetCell(Bounds.X + x + i, Bounds.Y + y, new Rune(' '), style);
        if (cell.Content is { Length: > 0 } text && text != " " && x + cell.Width <= Bounds.Width) buffer.WriteText(Bounds.X + x, Bounds.Y + y, CellText.Visible(text), style);
    }

    static Style StyleOf(in AttributeData a, bool reversed, bool selected)
    {
        var text = ColorOf(a.GetFgColorKind(), a.GetFgColor(), Palette.Text);
        var background = ColorOf(a.GetBgColorKind(), a.GetBgColor(), Palette.Background);
        if (a.IsInverse() != reversed) (text, background) = (background, text);
        var style = Style.None.WithForeground(text).WithBackground(selected ? Palette.Selection : background);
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
        ColorMode.Palette16 or ColorMode.Palette256 => value < Ansi.Length ? Ansi[value] : Color.Indexed256(value),
        ColorMode.RGB => Rgb((uint)value),
        _ => standard,
    };

    static Color Rgb(uint rgb) => Color.Rgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    /// <summary>Shown only while looking at older lines, so programs keep the full width.</summary>
    void DrawScrollBar(CellBuffer buffer)
    {
        var (height, total) = (Bounds.Height, Screen.Buffer.Lines.Length);
        var size = Math.Max(1, height * height / total);
        var top = Screen.Buffer.YDisp * (height - size) / Math.Max(1, Screen.Buffer.YBase);
        for (var i = 0; i < height; i++)
            buffer.SetCell(Bounds.Right - 1, Bounds.Y + i, new Rune(' '), Palette.Base.WithBackground(i >= top && i < top + size ? Palette.Muted : Palette.Border));
    }
}
