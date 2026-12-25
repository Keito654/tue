using Tue.Settings;
using Tue.Text;
using XenoAtom.Ansi;
using XenoAtom.Terminal;

namespace Tue.App;

sealed partial class Workbench
{
    // These draw 24-bit color also where COLORTERM is missing, as it is over SSH.
    static readonly string[] TruecolorTerminals = ["xterm-ghostty", "ghostty", "xterm-kitty", "kitty", "wezterm", "alacritty", "foot", "foot-extra", "contour", "rio"];

    (string Name, FileStamp? Stamp) _themeFile;
    ThemeFile _theme = ThemeFile.Default;

    string ThemeFolder => Path.Combine(Path.GetDirectoryName(SettingsPath)!, "themes");

    /// <summary>The names that the setting "theme" takes.</summary>
    public IReadOnlyList<string> ThemeNames => ThemeFile.Names(ThemeFolder);

    /// <summary>Views that keep styled text make it anew.</summary>
    public event Action? ThemeChanged;

    /// <summary>Shows a theme without saving it. Null goes back to the theme of the settings.</summary>
    public void PreviewTheme(string? name)
    {
        if (UseTheme(name ?? Settings.Theme) is { } error) Error(error);
    }

    /// <summary>Keeps the look as it is when the theme cannot be read.</summary>
    string? UseTheme(string name)
    {
        var file = (name, FileStamp.Of(Path.Combine(ThemeFolder, name + ".json")));
        string? error = null;
        if (file != _themeFile)
        {
            (var theme, error) = ThemeFile.Load(ThemeFolder, name);
            if (theme is not null) (_themeFile, _theme) = (file, theme);
        }
        Palette.Use(_theme, Settings);
        Palette.Dress(View);
        // Together these reach every row of the window, so what lies over them is drawn again too.
        _menuBar.Redraw();
        _frame.Redraw();
        _status.Redraw();
        ThemeChanged?.Invoke();
        return error;
    }

    /// <summary>Says nothing to the terminal while its own shape is to stay.</summary>
    void UseCursorStyle(CursorStyle style)
    {
        var shape = style switch
        {
            CursorStyle.Block => AnsiCursorStyle.BlinkingBlock,
            CursorStyle.Underline => AnsiCursorStyle.BlinkingUnderline,
            CursorStyle.Bar => AnsiCursorStyle.BlinkingBar,
            _ => AnsiCursorStyle.Default,
        };
        if (_app?.Terminal.Cursor is { } cursor && cursor.Style != shape) cursor.Style = shape;
    }

    public static TerminalOptions TerminalOptions(ColorDepth depth)
    {
        var isTruecolor = depth == ColorDepth.Truecolor
            || depth == ColorDepth.Auto && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("COLORTERM")) && TruecolorTerminals.Contains(Environment.GetEnvironmentVariable("TERM"), StringComparer.OrdinalIgnoreCase);
        // On Unix the library never uses more colors than it finds, and this is where it looks.
        if (isTruecolor) Environment.SetEnvironmentVariable("COLORTERM", "truecolor");
        return new()
        {
            WindowsVtInputDecoder = TerminalWindowsVtInputDecoderMode.Enabled,
            PreferredColorLevel = depth == ColorDepth.Palette ? TerminalColorLevel.Color256 : TerminalColorLevel.TrueColor,
        };
    }
}
