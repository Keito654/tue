using System.Text;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace CsTtt.Text;

public sealed class NotTextException(string path) : IOException($"{Path.GetFileName(path)} は UTF-8 か Shift_JIS のテキストではないため開けません");

/// <summary>The text has a character that its encoding lacks. Nothing was written.</summary>
public sealed class NotEncodableException(int line, string character) : IOException($"{line + 1} 行目の「{character}」は Shift_JIS にない文字です");

public enum TextEncoding
{
    [JsonStringEnumMemberName("utf-8")] Utf8,
    [JsonStringEnumMemberName("utf-8-bom")] Utf8Bom,
    [JsonStringEnumMemberName("shift_jis")] ShiftJis,
}

/// <summary>How a text file is stored: everything needed to write it back unchanged.</summary>
public sealed record TextFormat(string NewLine, TextEncoding Encoding)
{
    public static TextFormat Default { get; } = new("\n", TextEncoding.Utf8);
    public string NewLineName => NewLine == "\r\n" ? "CRLF" : "LF";
    public string EncodingName => NameOf(Encoding);
    public static string NameOf(TextEncoding encoding) => encoding switch { TextEncoding.Utf8Bom => "UTF-8 BOM", TextEncoding.ShiftJis => "Shift_JIS", _ => "UTF-8" };
}

/// <summary>Identifies one state of a file on disk, to notice changes made by other programs.</summary>
public readonly record struct FileStamp(DateTime Written, long Size)
{
    public static FileStamp? Of(string path) => new FileInfo(path) is { Exists: true } info ? new(info.LastWriteTimeUtc, info.Length) : null;
}

public static class TextFile
{
    static readonly UTF8Encoding Utf8 = new(false, throwOnInvalidBytes: true);

    /// <summary>Reads a file and detects how it is stored.</summary>
    /// <param name="whenAscii">Files with only ASCII are the same in every encoding. This one is used once other characters are added.</param>
    /// <exception cref="NotTextException">The file is binary or in another encoding.</exception>
    public static (List<string> Lines, TextFormat Format, FileStamp? Stamp) Load(string path, TextEncoding whenAscii)
        => Load(path, bytes => whenAscii == TextEncoding.ShiftJis && Ascii.IsValid(bytes) ? Decode(bytes, whenAscii) : Decode(bytes));

    /// <summary>Reads a file whose encoding is known, for text that looks like more than one.</summary>
    /// <exception cref="NotTextException">The file is not in this encoding.</exception>
    public static (List<string> Lines, TextFormat Format, FileStamp? Stamp) LoadAs(string path, TextEncoding encoding) => Load(path, bytes => Decode(bytes, encoding));

    static (List<string> Lines, TextFormat Format, FileStamp? Stamp) Load(string path, Func<byte[], (List<string> Lines, TextFormat Format)?> decode)
    {
        var stamp = FileStamp.Of(path);
        var (lines, format) = decode(File.ReadAllBytes(path)) ?? throw new NotTextException(path);
        return (lines, format, stamp);
    }

    /// <summary>Returns null when the bytes are binary or in another encoding. Shift_JIS text is almost never valid UTF-8, so trying UTF-8 first tells them apart.</summary>
    public static (List<string> Lines, TextFormat Format)? Decode(byte[] bytes)
        => Decode(bytes, bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? TextEncoding.Utf8Bom : TextEncoding.Utf8) ?? Decode(bytes, TextEncoding.ShiftJis);

    /// <summary>Returns null when the bytes are not in this encoding.</summary>
    public static (List<string> Lines, TextFormat Format)? Decode(ReadOnlySpan<byte> bytes, TextEncoding encoding)
    {
        if (encoding != TextEncoding.ShiftJis && bytes.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[3..];
        if (bytes.Contains((byte)0) || encoding != TextEncoding.ShiftJis && !System.Text.Unicode.Utf8.IsValid(bytes)) return null;
        var lines = new List<string>();
        var (crlf, lf) = (0, 0);
        try
        {
            while (true)
            {
                // Both encodings use the bytes of line breaks for nothing else.
                var at = bytes.IndexOf((byte)'\n');
                if (at < 0) break;
                var line = bytes[..at];
                if (line.EndsWith("\r"u8)) { crlf++; line = line[..^1]; } else lf++;
                AddLine(lines, line, encoding);
                bytes = bytes[(at + 1)..];
            }
            AddLine(lines, bytes, encoding);
        }
        catch (DecoderFallbackException) { return null; }
        return (lines, new TextFormat(crlf > lf ? "\r\n" : "\n", encoding));
    }

    static void AddLine(List<string> lines, ReadOnlySpan<byte> bytes, TextEncoding encoding)
    {
        var text = bytes.IsEmpty ? "" : encoding == TextEncoding.ShiftJis && !IsConflictLabel(bytes) ? ShiftJis.Decode(bytes) : Utf8.GetString(bytes);
        // A lone CR is an old Mac line break. Kept inside a line it would corrupt the screen.
        if (text.Contains('\r')) lines.AddRange(text.Split('\r'));
        else lines.Add(text);
    }

    /// <summary>Git writes branch names and commit subjects into conflicts as UTF-8, whatever the encoding of the file.</summary>
    static bool IsConflictLabel(ReadOnlySpan<byte> line)
        => (line.StartsWith("<<<<<<< "u8) || line.StartsWith(">>>>>>> "u8) || line.StartsWith("||||||| "u8)) && System.Text.Unicode.Utf8.IsValid(line);

    public static bool IsConflictLabel(string line)
        => line.StartsWith("<<<<<<< ", StringComparison.Ordinal) || line.StartsWith(">>>>>>> ", StringComparison.Ordinal) || line.StartsWith("||||||| ", StringComparison.Ordinal);

    /// <summary>The labels of complete conflicts. They stay in UTF-8, while other text that starts like a label, such as a quoted mail, does not.</summary>
    static HashSet<int> ConflictLabels(IReadOnlyList<string> lines)
    {
        var labels = new HashSet<int>();
        var (open, hasMiddle) = (new List<int>(), false);
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i] == "=======") hasMiddle = open.Count > 0;
            if (!IsConflictLabel(lines[i])) continue;
            if (lines[i][0] == '<') (open, hasMiddle) = ([i], false);
            else if (open.Count > 0) open.Add(i);
            if (lines[i][0] != '>') continue;
            if (hasMiddle) labels.UnionWith(open);
            (open, hasMiddle) = ([], false);
        }
        return labels;
    }

    /// <summary>Writes text in its format.</summary>
    /// <exception cref="NotEncodableException">The encoding lacks a character.</exception>
    public static void Write(Stream stream, IReadOnlyList<string> lines, TextFormat format)
    {
        if (format.Encoding == TextEncoding.Utf8Bom) stream.Write(Encoding.UTF8.Preamble);
        var newLine = Encoding.UTF8.GetBytes(format.NewLine);
        var labels = format.Encoding == TextEncoding.ShiftJis ? ConflictLabels(lines) : [];
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0) stream.Write(newLine);
            try { stream.Write(format.Encoding == TextEncoding.ShiftJis && !labels.Contains(i) ? ShiftJis.Encode(lines[i]) : Encoding.UTF8.GetBytes(lines[i])); }
            catch (EncoderFallbackException e) { throw new NotEncodableException(i, e.CharUnknownHigh != 0 ? new string([e.CharUnknownHigh, e.CharUnknownLow]) : e.CharUnknown.ToString()); }
        }
    }

    /// <summary>Writes atomically: readers see either the old file or the whole new one.</summary>
    /// <exception cref="NotEncodableException">The encoding lacks a character. The file is as before.</exception>
    public static FileStamp? Save(string path, IReadOnlyList<string> lines, TextFormat format)
    {
        // Write through a link instead of replacing it with a regular file.
        var target = new FileInfo(path).LinkTarget is null ? Path.GetFullPath(path) : File.ResolveLinkTarget(path, returnFinalTarget: true)!.FullName;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temp = Path.Combine(Path.GetDirectoryName(target)!, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024))
            {
                Write(stream, lines, format);
                stream.Flush(flushToDisk: true);
            }
            if (!OperatingSystem.IsWindows() && File.Exists(target)) File.SetUnixFileMode(temp, File.GetUnixFileMode(target));
            File.Move(temp, target, overwrite: true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
        return FileStamp.Of(target);
    }
}
