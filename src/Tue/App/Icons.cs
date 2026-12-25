using System.Text;
using Tue.Editing;
using Tue.Settings;

namespace Tue.App;

/// <summary>A character of the interface by its name in ttt. Like a <see cref="Tone"/> it becomes the one that the settings ask for when it is used.</summary>
readonly record struct Icon
{
    static readonly List<(string Name, string Plain, string Nerd)> Known = [];
    static string[] _glyphs = [];
    readonly int _index;

    public Icon(string name, string plain, string? nerd = null)
    {
        _index = Known.Count;
        Known.Add((name, plain, nerd ?? plain));
    }

    public static IEnumerable<string> Names => Known.Select(icon => icon.Name);

    /// <returns>An error to show, when an override cannot be used.</returns>
    public static string? Resolve(AppearanceSettings settings)
    {
        var glyphs = Known.Select(icon => settings.Icons == IconSet.NerdFont ? icon.Nerd : icon.Plain).ToArray();
        var refused = new List<string>();
        foreach (var (name, glyph) in settings.Overrides)
        {
            // Settings of ttt can name icons that only ttt has.
            if (Known.FindIndex(icon => icon.Name == name) is not (>= 0 and var index)) continue;
            // Rows and tabs count on one cell for each icon.
            if (glyph.EnumerateRunes().Count() == 1 && CellText.WidthOf(glyph) == 1 && !char.IsControl(glyph[0])) glyphs[index] = glyph;
            else refused.Add($"{name} \"{glyph}\"");
        }
        _glyphs = glyphs;
        return refused.Count == 0 ? null : $"appearance.overrides の記号は半角1文字で書いてください: {string.Join("、", refused)}";
    }

    public static implicit operator string(Icon icon) => _glyphs[icon._index];
    public static implicit operator Rune(Icon icon) => Rune.GetRuneAt(icon, 0);
    public override string ToString() => this;
}

/// <summary>Every icon on the screen. They follow the settings, so nothing may keep the text of one past one drawing.</summary>
static class Icons
{
    public static readonly Icon ChevronRight = new("chevron-right", "›", "\uEAB6");
    public static readonly Icon ChevronDown = new("chevron-down", "⌄", "\uEAB4");
    public static readonly Icon ChevronLeft = new("chevron-left", "‹", "\uEAB5");
    public static readonly Icon ChevronUp = new("chevron-up", "⌃", "\uEAB7");
    public static readonly Icon ArrowLeft = new("arrow-left", "‹", "\uEB6F");
    public static readonly Icon ArrowRight = new("arrow-right", "›", "\uEB70");
    public static readonly Icon Close = new("close", "✕");
    public static readonly Icon Dirty = new("dirty", "●");
    public static readonly Icon Lock = new("lock", "⚿", "\uEA75");
    public static readonly Icon More = new("more", "⋮");
    public static readonly Icon Ellipsis = new("ellipsis", "⋯");
    public static readonly Icon Add = new("add", "+");
    public static readonly Icon Remove = new("remove", "−");
    public static readonly Icon Discard = new("discard", "✕");
    public static readonly Icon Replace = new("replace", "⟳", "\uEB3D");
    public static readonly Icon ReplaceAll = new("replace-all", "⟳", "\uEB3C");
    public static readonly Icon Branch = new("branch", "⎇", "\uE702");
    public static readonly Icon GitMerge = new("git-merge", "⎇", "\uF419");
    public static readonly Icon Commit = new("commit", "●", "\uEAFC");

    public static readonly Icon PanelExplorer = new("panel-explorer", "⌂", "\uEAF0");
    public static readonly Icon PanelSearch = new("panel-search", "⌕", "\uEA6D");
    public static readonly Icon PanelChanges = new("panel-changes", "⎇", "\uEA68");
    /// <summary>ttt shows pull requests in the panel for changes and has no icon for them.</summary>
    public static readonly Icon PanelPullRequest = new("panel-pull-request", "⇄", "\uEA64");

    public static readonly Icon Function = new("function", "ƒ", "\uEA8C");
    public static readonly Icon Class = new("class", "◆", "\uEB5B");
    public static readonly Icon Interface = new("interface", "◇", "\uEB61");
    public static readonly Icon Module = new("module", "▤", "\uEA8B");
    public static readonly Icon Field = new("field", "▪", "\uEB5F");
    public static readonly Icon Constant = new("constant", "●", "\uEB5D");
    public static readonly Icon Variable = new("variable", "●", "\uEA88");
    public static readonly Icon String = new("string", "§", "\uEB8D");
    public static readonly Icon Keyword = new("keyword", "■", "\uEB62");
    public static readonly Icon Snippet = new("snippet", "■", "\uEB66");
    public static readonly Icon Symbol = new("symbol", "•", "\uEB63");

    static bool _hasFileIcons;

    static Icons() => Use(new());

    /// <returns>An error to show, when an override cannot be used.</returns>
    public static string? Use(AppearanceSettings settings)
    {
        _hasFileIcons = settings.Icons == IconSet.NerdFont;
        return Icon.Resolve(settings);
    }

    /// <summary>Without a font for icons all kinds of completions look the same and only their color differs.</summary>
    public static string OfCompletion(Icon kind) => _hasFileIcons ? kind : "■";

    /// <summary>The icon for a kind of file, or null when the settings ask for none.</summary>
    public static FileIcon? OfFile(string name) => _hasFileIcons ? FileIcon.OfFile(name) : null;

    public static FileIcon? OfFolder(string name, bool isOpen) => _hasFileIcons ? FileIcon.OfFolder(name, isOpen) : null;
}

readonly record struct FileIcon(string Glyph, Tone Color)
{
    static readonly FileIcon File = new("\uF4A5", Palette.Text);
    static readonly FileIcon Folder = new("\uE5FF", Palette.Text);
    static readonly FileIcon OpenFolder = new("\uE5FE", Palette.Text);
    static readonly Dictionary<string, Dictionary<string, FileIcon>> Known = Read();

    /// <summary>A whole name wins over an ending, and a long ending such as "test.ts" over a short one.</summary>
    public static FileIcon OfFile(string name)
    {
        name = name.ToLowerInvariant();
        if (Known["names"].TryGetValue(name, out var icon)) return icon;
        for (var dot = name.IndexOf('.'); dot >= 0; dot = name.IndexOf('.', dot + 1))
            if (Known["endings"].TryGetValue(name[(dot + 1)..], out icon)) return icon;
        return File;
    }

    public static FileIcon OfFolder(string name, bool isOpen)
        => Known["folders"].TryGetValue(name.ToLowerInvariant(), out var icon) ? icon : isOpen ? OpenFolder : Folder;

    static Dictionary<string, Dictionary<string, FileIcon>> Read()
    {
        var sections = new Dictionary<string, Dictionary<string, FileIcon>>();
        var section = new Dictionary<string, FileIcon>();
        using var file = new StreamReader(typeof(FileIcon).Assembly.GetManifestResourceStream("file-icons.txt")!);
        while (file.ReadLine() is { } line)
        {
            if (line.StartsWith('#')) continue;
            if (line.StartsWith('[')) { sections.Add(line[1..^1], section = []); continue; }
            if (line.Split(' ') is not [var glyph, var color, .. var names]) continue;
            var icon = new FileIcon(char.ConvertFromUtf32(Convert.ToInt32(glyph, 16)), color switch
            {
                "red" => Palette.IconRed, "yellow" => Palette.IconYellow, "green" => Palette.IconGreen,
                "cyan" => Palette.IconCyan, "blue" => Palette.IconBlue, "magenta" => Palette.IconMagenta, _ => Palette.Text,
            });
            foreach (var name in names) section.Add(name, icon);
        }
        return sections;
    }
}
