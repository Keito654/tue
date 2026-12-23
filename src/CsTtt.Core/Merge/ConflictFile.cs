using System.Text;
using CsTtt.Text;

namespace CsTtt.Merge;

/// <summary>The three versions of a file with conflicts as text.</summary>
/// <remarks>A branch may have converted the file, for example from Shift_JIS to UTF-8. Git then mixes lines of both encodings in the working tree.</remarks>
public sealed class ConflictFile
{
    sealed class Version(byte[] bytes, List<string> lines, TextFormat format)
    {
        public List<string> Lines => lines;
        public TextFormat Format => format;
        /// <summary>Null when the version does not tell, because it has only ASCII.</summary>
        public TextEncoding? Encoding { get; } = format.Encoding != TextEncoding.Utf8Bom && Ascii.IsValid(bytes) ? null : format.Encoding;
        public string? NewLine => lines.Count > 1 ? format.NewLine : null;
    }

    readonly Version? _base;
    readonly Version _current;
    readonly Version _incoming;

    ConflictFile(Version? @base, Version current, Version incoming) => (_base, _current, _incoming) = (@base, current, incoming);

    public IReadOnlyList<string> Base => _base?.Lines ?? [""];
    public IReadOnlyList<string> Current => _current.Lines;
    public IReadOnlyList<string> Incoming => _incoming.Lines;

    /// <param name="base">Null when both sides added the file.</param>
    /// <returns>Null when a version is not text.</returns>
    public static ConflictFile? From(byte[]? @base, byte[] current, byte[] incoming)
    {
        // The versions of a large file have nearly all lines in common, so each line is kept once.
        var known = new HashSet<string>();
        return Read(current) is { } a && Read(incoming) is { } b && (@base is null ? null : Read(@base)) is var c && (@base is null || c is not null) ? new(c, a, b) : null;

        Version? Read(byte[] bytes)
        {
            if (TextFile.Decode(bytes) is not var (lines, format)) return null;
            for (var i = 0; i < lines.Count; i++) if (!known.Add(lines[i]) && known.TryGetValue(lines[i], out var line)) lines[i] = line;
            return new(bytes, lines, format);
        }
    }

    /// <summary>Reads the file in the working tree and decides how the result is stored.</summary>
    /// <param name="file">Null when there is no file. The lines are null then, too.</param>
    /// <param name="whenAscii">The encoding when nothing tells one.</param>
    /// <returns>Null when the file is not text.</returns>
    public (List<string>? Lines, TextFormat Format)? Read(byte[]? file, TextEncoding whenAscii)
    {
        // One side may have converted the file. That is a change like any other.
        var encoding = ThreeWayMerge.Pick(_base?.Encoding, _current.Encoding, _incoming.Encoding);
        var newLine = ThreeWayMerge.Pick(_base?.NewLine, _current.NewLine, _incoming.NewLine);
        if (file is null) return (null, new(newLine ?? "\n", encoding ?? whenAscii));
        if (Decode(file) is not var (lines, hasOwnLines)) return null;

        // The user may have stored the file in another way. That counts unless git mixed the versions in it.
        if (TextFile.Decode(file) is var (_, stored))
        {
            if (Agree(v => v.NewLine) && lines.Count > 1) newLine = stored.NewLine;
            // A conflict in the first line hides the byte order mark.
            if (Agree(v => v.Encoding) && hasOwnLines && (encoding, stored.Encoding) is not (TextEncoding.Utf8Bom, TextEncoding.Utf8)) encoding = stored.Encoding;
        }
        return (lines, new(newLine ?? "\n", encoding ?? whenAscii));
    }

    IEnumerable<Version> Versions => _base is null ? [_current, _incoming] : [_current, _incoming, _base];
    bool Agree<T>(Func<Version, T?> property) => Versions.Select(property).Where(value => value is not null).Distinct().Count() <= 1;

    /// <summary>Reads each line in the encoding of the version that it came from.</summary>
    /// <returns>Also whether there are lines with Japanese text that come from no version.</returns>
    (List<string> Lines, bool HasOwn)? Decode(byte[] file)
    {
        if (file.Contains((byte)0)) return null;
        // Bytes that are not UTF-8 are rejected quickly, unlike those that are not Shift_JIS, so UTF-8 comes first.
        var versions = Versions.Select(v => (v.Format.Encoding, Lines: v.Lines.ToHashSet())).OrderBy(v => v.Encoding == TextEncoding.ShiftJis).ToArray();
        var (lines, hasOwn) = (new List<string>(), false);
        for (var start = 0; start <= file.Length;)
        {
            var end = Array.IndexOf(file, (byte)'\n', start) is >= 0 and var at ? at : file.Length;
            var raw = file.AsSpan(start, end - start);
            if (end < file.Length && raw is [.., (byte)'\r']) raw = raw[..^1];
            start = end + 1;
            if (Find(raw) is { } known) { lines.AddRange(known); continue; }
            if (TextFile.Decode(raw.ToArray()) is not var (own, _)) return null;
            hasOwn |= !Ascii.IsValid(raw) && !TextFile.IsConflictLabel(own[0]);
            lines.AddRange(own);
        }
        return (lines, hasOwn);

        List<string>? Find(ReadOnlySpan<byte> raw)
        {
            foreach (var (encoding, known) in versions)
            {
                if (TextFile.Decode(raw, encoding) is not var (text, _) || !text.TrueForAll(known.Contains)) continue;
                for (var i = 0; i < text.Count; i++) if (known.TryGetValue(text[i], out var line)) text[i] = line;
                return text;
            }
            return null;
        }
    }
}
