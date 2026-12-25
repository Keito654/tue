using System.Collections.Concurrent;
using System.Text;
using Tue.Files;
using Tue.Settings;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.App;

/// <summary>A color by its place in the theme. It turns into the color of the current theme when it is used, so rows that are kept until they are drawn hold tones, not colors.</summary>
readonly record struct Tone
{
    static readonly List<string> Paths = [];
    static Color[] _colors = [];
    readonly int _index;

    public Tone(string path)
    {
        _index = Paths.Count;
        Paths.Add(path);
    }

    public static void Resolve(Func<string, Color> colorOf) => _colors = [.. Paths.Select(colorOf)];
    public static implicit operator Color(Tone tone) => _colors[tone._index];
}

/// <summary>Every color and line character on the screen. All of them follow the theme, so nothing may keep a <see cref="Color"/> or a <see cref="Style"/> from here past one drawing.</summary>
static class Palette
{
    public static readonly Tone Text = new("default.fg");
    /// <summary>The background of the terminal itself when editor.transparentBackground is on.</summary>
    public static readonly Tone Background = new("default.bg");
    public static readonly Tone Panel = new("default.bg");
    /// <summary>Never transparent. For what lies over other things, and for text in reversed colors.</summary>
    public static readonly Tone Popup = new(Opaque);
    public static readonly Tone Muted = new("muted.fg");
    public static readonly Tone Accent = new("accent.fg");
    public static readonly Tone Border = new("border.fg");
    public static readonly Tone BorderActive = new("borderActive.fg");
    public static readonly Tone BorderHover = new("borderHover.fg");
    public static readonly Tone ScrollThumb = new("scrollbar.fg");
    public static readonly Tone ScrollTrack = new("scrollbar.bg");

    public static readonly Tone Selection = new("editor.selection.bg");
    public static readonly Tone CurrentLine = new("editor.activeLine.bg");
    public static readonly Tone LineNumber = new("editor.lineNumber.fg");
    public static readonly Tone IndentGuide = new("editor.indentGuide.fg");
    public static readonly Tone IndentGuideActive = new("editor.indentGuideActive.fg");
    public static readonly Tone Match = new("editor.searchMatch.bg");
    public static readonly Tone ActiveMatch = new("editor.searchActive.bg");
    public static readonly Tone Bracket = new("editor.bracketMatch.bg");

    public static readonly Tone Success = new("success.fg");
    public static readonly Tone Warning = new("warning.fg");
    public static readonly Tone Danger = new("danger.fg");
    public static readonly Tone Conflict = new("conflict.fg");
    public static readonly Tone StagedSuccess = new("successStaged.fg");
    public static readonly Tone StagedWarning = new("warningStaged.fg");
    public static readonly Tone StagedDanger = new("dangerStaged.fg");
    public static readonly Tone StagedConflict = new("conflictStaged.fg");
    public static readonly Tone ProblemError = new("editor.diagnostics.error.fg");
    public static readonly Tone ProblemWarning = new("editor.diagnostics.warning.fg");
    public static readonly Tone ProblemInfo = new("editor.diagnostics.info.fg");
    public static readonly Tone ProblemHint = new("editor.diagnostics.hint.fg");

    public static readonly Tone AddedLine = new("diff.added.bg");
    public static readonly Tone AddedText = new("diff.addedText.bg");
    public static readonly Tone AddedMark = new("diff.gutterAdded.fg");
    public static readonly Tone ModifiedMark = new("diff.gutterModified.fg");
    public static readonly Tone RemovedLine = new("diff.deleted.bg");
    public static readonly Tone RemovedText = new("diff.deletedText.bg");
    public static readonly Tone RemovedMark = new("diff.gutterDeleted.fg");
    public static readonly Tone Filler = new("diff.filler.bg");

    public static readonly Tone IconRed = new("fileIcons.red.fg");
    public static readonly Tone IconYellow = new("fileIcons.yellow.fg");
    public static readonly Tone IconGreen = new("fileIcons.green.fg");
    public static readonly Tone IconCyan = new("fileIcons.cyan.fg");
    public static readonly Tone IconBlue = new("fileIcons.blue.fg");
    public static readonly Tone IconMagenta = new("fileIcons.magenta.fg");

    public static readonly Tone SyntaxFunction = new("syntax.function.fg");
    public static readonly Tone SyntaxBuiltin = new("syntax.builtin.fg");
    public static readonly Tone SyntaxVariable = new("syntax.variable.fg");
    public static readonly Tone SyntaxNumber = new("syntax.number.fg");
    public static readonly Tone SyntaxType = new("syntax.type.fg");
    public static readonly Tone SyntaxTag = new("syntax.tag.fg");
    public static readonly Tone SyntaxKeyword = new("syntax.keyword.fg");
    public static readonly Tone SyntaxString = new("syntax.string.fg");
    public static readonly Tone SyntaxComment = new("syntax.comment.fg");

    public static readonly Tone TerminalText = new("terminal.foreground");
    public static readonly Tone TerminalBackground = new("terminal.background");
    public static readonly Tone TerminalSelection = new("terminal.selection");
    /// <summary>The 16 colors that programs in the terminal name by number.</summary>
    public static readonly Tone[] Ansi = [.. ThemeFile.AnsiNames.Select(name => new Tone($"terminal.{name}"))];

    /// <summary>Colors of nested brackets from the outside, to be repeated.</summary>
    public static IReadOnlyList<Color> Brackets { get; private set; } = [];

    public static Style Base => Style.None.WithForeground(Text).WithBackground(Background);
    public static Style PanelBase => Style.None.WithForeground(Text).WithBackground(Panel);
    public static Style PopupBase => Of("dialog.item", isPopup: true);
    public static Style Dim => Style.None.WithForeground(Muted);

    public static Style SidebarHeader => Of("sidebar.header");
    public static Style ActiveTab => Of("tabs.active");
    public static Style InactiveTab => Of("tabs.inactive");
    /// <summary>The tab that the keyboard is on.</summary>
    public static Style FocusedTab => Of("tabs.selected");
    public static Style SelectedRow => Of("sidebar.selected");
    public static Style PopupSelectedRow => Of("dialog.selected", isPopup: true);
    public static Style PopupDim => Of("dialog.muted", isPopup: true);
    public static Style PopupInput => Of("dialog.input", isPopup: true);
    public static Style MenuItem => Of("menu.item");
    public static Style MenuActive => Of("menu.active");
    public static Style StatusBar => Of("statusBar");
    public static Style CommitHeader => Of("commitHeader");
    public static Style Input => Of("input.item");
    public static Style InputPlaceholder => Of("input.placeholder");
    public static Style InputAction => Of("input.action");
    public static Style Button => Of("button.item");
    public static Style ButtonFocused => Of("button.focused");
    public static Style ButtonFilled => Of("button.filled");
    public static Style ButtonInverse => Of("button.inverse");
    public static Style SelectedText => Of("editor.selection");
    public static Style MatchText => Of("editor.searchMatch");
    public static Style ActiveMatchText => Of("editor.searchActive");
    public static Style CollapsedRow => Of("diff.collapsedEmphasis");
    public static Style CollapsedRowHover => Of("diff.collapsedHover");
    public static Style MergeCurrent => Of("diff.current");
    public static Style MergeCurrentMarker => Of("diff.currentMarker");
    public static Style MergeIncoming => Of("diff.incoming");
    public static Style MergeIncomingMarker => Of("diff.incomingMarker");
    public static Style HoverBold => Of("hover.bold", isPopup: true);
    public static Style HoverItalic => Of("hover.italic", isPopup: true);
    public static Style HoverCode => Of("hover.code", isPopup: true);

    /// <summary>What editor.borderStyle draws frames with. <see cref="LineJoints"/> picks the glyph where lines meet.</summary>
    public static LineGlyphs Lines { get; private set; }

    public static ScrollbarGlyphs ScrollbarGlyphs { get; private set; }

    /// <summary>The colors and lines for the controls of the framework.</summary>
    public static Theme Theme { get; private set; } = new();

    public static ThemeFile Source { get; private set; } = ThemeFile.Default;

    const string Opaque = "popup.bg";
    static ConcurrentDictionary<(string Path, bool IsPopup), Style> _styles = [];
    static bool _isTransparent;

    static Palette() => Use(ThemeFile.Default, new());

    public static void Use(ThemeFile theme, AppSettings settings)
    {
        (Source, _isTransparent, ScrollbarGlyphs) = (theme, settings.Editor.TransparentBackground, settings.Appearance.ScrollbarGlyphs);
        Tone.Resolve(ColorOf);
        // Last, because previews of Markdown read styles on another thread, and one made from old colors must not stay.
        _styles = [];
        Brackets = [.. theme.BracketColors.Select(Parse)];
        Lines = LinesOf(settings.Editor.BorderStyle, theme);
        Theme = new()
        {
            Foreground = Text, Background = Background, Surface = Panel, SurfaceAlt = Panel, PopupSurface = Popup,
            ControlFill = BackgroundOf(ButtonFilled), InputFill = BackgroundOf(Input), InputFillFocused = BackgroundOf(Input),
            Border = Border, FocusBorder = Border, Accent = Accent, Primary = Accent, Selection = Selection,
            Success = Success, Warning = Warning, Error = Danger, Muted = Muted, Disabled = Muted, Lines = Lines,
        };
    }

    /// <summary>Gives the controls of the framework below a visual the look of the theme.</summary>
    public static void Dress(Visual root)
    {
        root.Style(Theme);
        root.Style(DialogStyle.Default with { LabelBackgroundStyle = PopupBase | TextStyle.Bold });
        root.Style(ButtonStyle.Default with { Padding = new(1, 0, 1, 0), Normal = Button, Hovered = ButtonFocused, Pressed = ButtonFocused, Focused = ButtonFocused });
    }

    /// <summary>The color of a kind of token by its name in ttt themes, such as "comment".</summary>
    public static Style Syntax(string slot) => Of($"syntax.{slot}", hasBackground: false);

    /// <summary>Text in a selection. It keeps its color unless the theme has one for this.</summary>
    public static Style Select(Style style) => Source["editor.selection.fg"] == "" ? style.WithBackground(Selection) : style | SelectedText;

    /// <summary>A part of a row in its own color. A selected row has one color for all of it, because the theme picked that one to go with the background.</summary>
    public static Style Tint(Style row, Tone color) => color == Text || row == SelectedRow || row == PopupSelectedRow ? row : row.WithForeground(color);

    public static Tone Of(FileState state, bool dimsStaged) => state switch
    {
        FileState.StagedAdded when dimsStaged => StagedSuccess,
        FileState.StagedDeleted when dimsStaged => StagedDanger,
        FileState.StagedModified when dimsStaged => StagedWarning,
        FileState.StagedAdded or FileState.Added => Success,
        FileState.StagedDeleted or FileState.Deleted => Danger,
        FileState.StagedModified or FileState.Modified => Warning,
        FileState.Conflicted => Conflict,
        FileState.Ignored => Muted,
        _ => Text,
    };

    static Color? BackgroundOf(Style style) => style.TryGetBackground(out var color) ? color : null;

    static Style Of(string path, bool isPopup = false, bool hasBackground = true) => _styles.GetOrAdd((path, isPopup), _ =>
    {
        var style = Style.None.WithForeground(Source[path + ".fg"] is { Length: > 0 } color ? Parse(color) : Text);
        var back = Source[path + ".bg"];
        if (back != "" || hasBackground) style = style.WithBackground(back != "" && back != Source["default.bg"] ? Parse(back) : isPopup ? Popup : Background);
        if (Source[path + ".bold"] != "") style |= TextStyle.Bold;
        if (Source[path + ".italic"] != "") style |= TextStyle.Italic;
        return style;
    });

    static Color ColorOf(string path)
    {
        if (path == Opaque) return Parse(Source["default.bg"]);
        // A scroll bar is drawn also when its color is that of the background.
        var isBackground = path.EndsWith(".bg") && path != "scrollbar.bg" || path == "terminal.background";
        return _isTransparent && isBackground && Source[path] == Source["default.bg"] ? Color.Default : Parse(Source[path]);
    }

    public static Color Parse(string color) => Color.Rgb(Convert.ToByte(color[1..3], 16), Convert.ToByte(color[3..5], 16), Convert.ToByte(color[5..7], 16));

    static LineGlyphs LinesOf(BorderLines style, ThemeFile theme) => style switch
    {
        BorderLines.Rounded => LineGlyphs.Rounded,
        BorderLines.Sharp => LineGlyphs.Single,
        BorderLines.Double => LineGlyphs.Double,
        BorderLines.Bold => LineGlyphs.Heavy,
        BorderLines.Ascii => LineGlyphs.Ascii,
        BorderLines.None => Blank,
        _ => LinesOf(theme),
    };

    static LineGlyphs Blank { get; } = Same(new(' '));
    static LineGlyphs Same(Rune r) => new(r, r, r, r, r, r, r, r, r, r, r);

    static LineGlyphs LinesOf(ThemeFile theme)
    {
        Rune Glyph(string name, Rune other) => theme["borders." + name] is { Length: > 0 } line && Rune.TryGetRuneAt(line, 0, out var rune) ? rune : other;
        var (standard, horizontal, vertical) = (LineGlyphs.Single, Glyph("horizontal", LineGlyphs.Single.Horizontal), Glyph("vertical", LineGlyphs.Single.Vertical));
        // Themes rarely name the cross. The set that their lines come from has one.
        foreach (var set in (ReadOnlySpan<LineGlyphs>)[LineGlyphs.Double, LineGlyphs.Heavy, LineGlyphs.Ascii, Blank]) if ((set.Horizontal, set.Vertical) == (horizontal, vertical)) standard = set;
        return new(horizontal, vertical, Glyph("topLeft", standard.TopLeft), Glyph("topRight", standard.TopRight), Glyph("bottomLeft", standard.BottomLeft), Glyph("bottomRight", standard.BottomRight),
            Glyph("topTee", standard.TeeTop), Glyph("bottomTee", standard.TeeBottom), Glyph("leftTee", standard.TeeLeft), Glyph("rightTee", standard.TeeRight), Glyph("cross", standard.Cross));
    }
}
