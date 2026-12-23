using System.Text;

namespace CsTtt.Files;

public static class FileNames
{
    const string Voiced = "うウかきくけこさしすせそたちつてとはひふへほカキクケコサシスセソタチツテトハヒフヘホワヰヱヲゝヽ";
    const string WithDakuten = "ゔヴがぎぐげござじずぜぞだぢづでどばびぶべぼガギグゲゴザジズゼゾダヂヅデドバビブベボヷヸヹヺゞヾ";
    const string HalfVoiced = "はひふへほハヒフヘホ";
    const string WithHandakuten = "ぱぴぷぺぽパピプペポ";

    /// <summary>Joins kana with a separate voicing mark, so が stored as か and ゛ on macOS equals が typed by an IME.</summary>
    /// <remarks>string.Normalize does nothing in this app, because it ships without ICU.</remarks>
    public static string Compose(string name)
    {
        if (!name.AsSpan().ContainsAny('\u3099', '\u309A')) return name;
        var text = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            var (plain, joined) = c switch { '\u3099' => (Voiced, WithDakuten), '\u309A' => (HalfVoiced, WithHandakuten), _ => ("", "") };
            if (text.Length > 0 && plain.IndexOf(text[^1]) is >= 0 and var at) text[^1] = joined[at];
            else text.Append(c);
        }
        return text.ToString();
    }

    public static string Fold(string name) => Compose(name).ToLowerInvariant();

    /// <summary>Whether two absolute paths lead to one file. macOS and Windows find a file under other spellings than the stored one, and git reports が in another form than macOS stores it.</summary>
    public static bool IsSame(string a, string b) => a == b || !OperatingSystem.IsLinux() && Fold(a) == Fold(b) && AsStored(a) == AsStored(b);

    /// <summary>The one absolute path by which the editor knows a file. Its folder has no links and is spelled as the file system lists it. A link to a file stays, because renaming and deleting act on the link.</summary>
    public static string Canonical(string path)
    {
        path = Path.GetFullPath(path);
        return Path.GetDirectoryName(path) is { } folder ? Spelled(Real(folder), Path.GetFileName(path)) : path;
    }

    /// <summary>An absolute path of a folder without links, spelled as the file system lists it.</summary>
    public static string Real(string path)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        if (Path.GetDirectoryName(path) is not { } folder) return Drive(path);
        path = Spelled(Real(folder), Path.GetFileName(path));
        try { return Directory.ResolveLinkTarget(path, returnFinalTarget: true) is { } target ? Real(target.FullName) : path; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return path; }
    }

    /// <summary>An absolute path in the spelling that the file system lists.</summary>
    public static string AsStored(string path) => Path.GetDirectoryName(path) is { } folder ? Spelled(AsStored(folder), Path.GetFileName(path)) : Drive(path);

    /// <summary>Windows takes c: and C: for the same drive, and programs report both.</summary>
    static string Drive(string root) => root is [var letter, ':', ..] ? char.ToUpperInvariant(letter) + root[1..] : root;

    static string Spelled(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        if (OperatingSystem.IsLinux() || !Path.Exists(path)) return path;
        try
        {
            var stored = Directory.EnumerateFileSystemEntries(folder).Select(entry => Path.GetFileName(entry));
            return stored.Contains(name) || stored.FirstOrDefault(entry => Fold(entry) == Fold(name)) is not { } other ? path : Path.Combine(folder, other);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return path; /* A folder may be entered without being listed. */ }
    }
}
