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
    public static bool IsSame(string a, string b)
    {
        if (a == b) return true;
        if (OperatingSystem.IsWindows())
            return string.Equals(NormalizeWindows(a), NormalizeWindows(b), StringComparison.OrdinalIgnoreCase);
        return OperatingSystem.IsMacOS() && Fold(a) == Fold(b) && AsStored(a) == AsStored(b);
    }

    public static bool IsSameOrUnder(string path, string folder)
    {
        if (IsSame(path, folder)) return true;
        if (OperatingSystem.IsWindows())
        {
            var p = NormalizeWindows(path);
            var f = NormalizeWindows(folder);
            var prefix = Path.EndsInDirectorySeparator(f) ? f : f + Path.DirectorySeparatorChar;
            return p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
        var pNorm = Path.TrimEndingDirectorySeparator(path);
        var fNorm = Path.TrimEndingDirectorySeparator(folder);
        var sep = Path.EndsInDirectorySeparator(fNorm) ? fNorm : fNorm + Path.DirectorySeparatorChar;
        if (pNorm.StartsWith(sep, StringComparison.Ordinal)) return true;
        if (!OperatingSystem.IsMacOS()) return false;
        if (!Fold(pNorm).StartsWith(Fold(sep), StringComparison.Ordinal)) return false;
        for (var cur = Path.GetDirectoryName(pNorm); cur is not null; cur = Path.GetDirectoryName(cur))
            if (Fold(cur) == Fold(fNorm)) return IsSame(cur, fNorm) || (!Path.Exists(cur) && !Path.Exists(fNorm));
        return false;
    }

    public static string ExpandHome(string path)
    {
        if (path == "~") return HomeDirectory() is { Length: > 0 } home ? home : path;
        if (path.StartsWith("~/", StringComparison.Ordinal) || (OperatingSystem.IsWindows() && path.StartsWith(@"~\", StringComparison.Ordinal)))
        {
            if (HomeDirectory() is not { Length: > 0 } home) return path;
            var rest = OperatingSystem.IsWindows() ? path[2..].TrimStart('/', '\\') : path[2..].TrimStart('/');
            return Path.Combine(home, rest);
        }
        return path;
    }

    static string HomeDirectory()
        => OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("USERPROFILE") is { Length: > 0 } profile
            ? profile
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>The one absolute path by which the editor knows a file. Its folder has no links and is spelled as the file system lists it. A link to a file stays, because renaming and deleting act on the link.</summary>
    public static string Canonical(string path)
    {
        path = Path.GetFullPath(path);
        return Path.GetDirectoryName(path) is { } folder ? Spelled(Real(folder), Path.GetFileName(path)) : NormalizeRoot(path);
    }

    /// <summary>An absolute path of a folder without links, spelled as the file system lists it.</summary>
    public static string Real(string path)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        if (Path.GetDirectoryName(path) is not { } folder) return NormalizeRoot(path);
        path = Spelled(Real(folder), Path.GetFileName(path));
        try { return Directory.ResolveLinkTarget(path, returnFinalTarget: true) is { } target ? Real(target.FullName) : path; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return path; }
    }

    /// <summary>An absolute path in the spelling that the file system lists.</summary>
    public static string AsStored(string path) => Path.GetDirectoryName(path) is { } folder ? Spelled(AsStored(folder), Path.GetFileName(path)) : NormalizeRoot(path);

    /// <summary>Windows takes c: and C: for the same drive, and programs report both.</summary>
    static string NormalizeRoot(string path)
        => OperatingSystem.IsWindows() && path.Length >= 2 && path[1] == ':' && char.IsAsciiLetterLower(path[0])
            ? string.Concat(char.ToUpperInvariant(path[0]).ToString(), path.AsSpan(1))
            : path;

    static string NormalizeWindows(string path)
    {
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
        catch (ArgumentException) { return path; }
    }

    static string Spelled(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        if (OperatingSystem.IsLinux() || !Path.Exists(path)) return path;
        try
        {
            var windows = OperatingSystem.IsWindows();
            var folded = windows ? null : Fold(name);
            string? match = null;
            foreach (var entryPath in Directory.EnumerateFileSystemEntries(folder))
            {
                var entry = Path.GetFileName(entryPath);
                if (entry == name) return path;
                if (match is null && (windows ? string.Equals(entry, name, StringComparison.OrdinalIgnoreCase) : Fold(entry) == folded)) match = entry;
            }
            return match is null ? path : Path.Combine(folder, match);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return path; /* A folder may be entered without being listed. */ }
    }
}
