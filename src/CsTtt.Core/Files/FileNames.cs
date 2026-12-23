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

    /// <summary>The form in which names are compared while filtering.</summary>
    public static string Fold(string name) => Compose(name).ToLowerInvariant();

    /// <summary>Whether two absolute paths lead to one file. macOS and Windows find a file under other spellings than the stored one, and git reports が in another form than macOS stores it.</summary>
    public static bool IsSame(string a, string b) => a == b || !OperatingSystem.IsLinux() && Fold(a) == Fold(b) && AsStored(a) == AsStored(b);

    /// <summary>An absolute path in the spelling that the file system lists.</summary>
    public static string AsStored(string path)
    {
        if (OperatingSystem.IsLinux() || !Path.Exists(path) || Path.GetDirectoryName(path) is not { } folder) return path;
        folder = AsStored(folder);
        var (name, stored) = (Path.GetFileName(path), "");
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(folder).Select(entry => Path.GetFileName(entry)))
            {
                if (entry == name) return Path.Combine(folder, name);
                if (Fold(entry) == Fold(name)) stored = entry;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* A folder may be entered without being listed. */ }
        return Path.Combine(folder, stored.Length > 0 ? stored : name);
    }
}
