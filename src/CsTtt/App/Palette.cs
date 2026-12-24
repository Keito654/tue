using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;

namespace CsTtt.App;

static class Palette
{
    static Color Hex(uint rgb) => Color.Rgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    public static readonly Color Text = Hex(0xD4D4D4);
    public static readonly Color Background = Hex(0x1E1E1E);
    public static readonly Color Panel = Hex(0x252526);
    public static readonly Color Popup = Hex(0x323237);
    public static readonly Color Border = Hex(0x3C3C3C);
    public static readonly Color Accent = Hex(0x4FA6ED);
    public static readonly Color Muted = Hex(0x858585);
    public static readonly Color Selection = Hex(0x264F78);
    public static readonly Color CurrentLine = Hex(0x2A2D2E);
    public static readonly Color Match = Hex(0x613214);
    public static readonly Color ActiveMatch = Hex(0x9E6A03);
    public static readonly Color Bracket = Hex(0x4B5563);
    public static readonly Color Success = Hex(0x89D185);
    public static readonly Color Warning = Hex(0xE2C08D);
    public static readonly Color Danger = Hex(0xF14C4C);
    public static readonly Color Conflict = Hex(0xC586C0);
    public static readonly Color AddedLine = Hex(0x203424);
    public static readonly Color AddedText = Hex(0x2F6F3A);
    public static readonly Color RemovedLine = Hex(0x3D2222);
    public static readonly Color RemovedText = Hex(0x7D2E2E);
    public static readonly Color Filler = Hex(0x262626);

    public static readonly Style Base = Style.None.WithForeground(Text).WithBackground(Background);
    public static readonly Style PanelBase = Style.None.WithForeground(Text).WithBackground(Panel);
    public static readonly Style PopupBase = Style.None.WithForeground(Text).WithBackground(Popup);
    public static readonly Style Dim = Style.None.WithForeground(Muted);

    public static readonly Theme Theme = new()
    {
        Foreground = Text, Background = Background, Surface = Panel, SurfaceAlt = Background, PopupSurface = Panel,
        InputFill = Border, InputFillFocused = Border, Border = Border, FocusBorder = Accent, Accent = Accent, Primary = Accent,
        Selection = Selection, Success = Success, Warning = Warning, Error = Danger, Muted = Muted, Disabled = Muted,
    };
}
