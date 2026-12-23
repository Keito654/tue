using System.Text;

namespace CsTtt.Text;

public sealed class NotTextException(string path) : IOException($"{Path.GetFileName(path)} は UTF-8 のテキストではないため開けません");

/// <summary>How a text file is stored: everything needed to write it back unchanged.</summary>
public sealed record TextFormat(string NewLine, bool HasBom)
{
    public static TextFormat Default { get; } = new("\n", false);
    public string NewLineName => NewLine == "\r\n" ? "CRLF" : "LF";
}

/// <summary>Identifies one state of a file on disk, to notice changes made by other programs.</summary>
public readonly record struct FileStamp(DateTime Written, long Size)
{
    public static FileStamp? Of(string path) => new FileInfo(path) is { Exists: true } info ? new(info.LastWriteTimeUtc, info.Length) : null;
}

public static class TextFile
{
    static readonly UTF8Encoding Strict = new(false, throwOnInvalidBytes: true);

    /// <exception cref="NotTextException">The file is binary or not UTF-8.</exception>
    public static (List<string> Lines, TextFormat Format, FileStamp? Stamp) Load(string path)
    {
        var stamp = FileStamp.Of(path);
        var bytes = File.ReadAllBytes(path);
        var (lines, format) = Decode(bytes) ?? throw new NotTextException(path);
        return (lines, format, stamp);
    }

    /// <summary>Returns null when the bytes are binary or not UTF-8.</summary>
    public static (List<string> Lines, TextFormat Format)? Decode(ReadOnlySpan<byte> bytes)
    {
        var hasBom = bytes.StartsWith(Encoding.UTF8.Preamble);
        if (hasBom) bytes = bytes[3..];
        if (bytes.Contains((byte)0)) return null;
        var lines = new List<string>();
        var (crlf, lf) = (0, 0);
        try
        {
            while (true)
            {
                var at = bytes.IndexOf((byte)'\n');
                if (at < 0) break;
                var line = bytes[..at];
                if (line.EndsWith("\r"u8)) { crlf++; line = line[..^1]; } else lf++;
                AddLine(lines, line);
                bytes = bytes[(at + 1)..];
            }
            AddLine(lines, bytes);
        }
        catch (DecoderFallbackException) { return null; }
        return (lines, new TextFormat(crlf > lf ? "\r\n" : "\n", hasBom));
    }

    // A lone CR is an old Mac line break. Kept inside a line it would corrupt the screen.
    static void AddLine(List<string> lines, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Contains((byte)'\r')) lines.AddRange(Strict.GetString(bytes).Split('\r'));
        else lines.Add(bytes.IsEmpty ? "" : Strict.GetString(bytes));
    }

    /// <summary>Writes atomically: readers see either the old file or the whole new one.</summary>
    public static FileStamp? Save(string path, IReadOnlyList<string> lines, TextFormat format)
    {
        // Write through a link instead of replacing it with a regular file.
        var target = new FileInfo(path).LinkTarget is null ? Path.GetFullPath(path) : File.ResolveLinkTarget(path, returnFinalTarget: true)!.FullName;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temp = Path.Combine(Path.GetDirectoryName(target)!, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                using var writer = new StreamWriter(stream, new UTF8Encoding(format.HasBom), 64 * 1024, leaveOpen: true) { NewLine = format.NewLine };
                for (var i = 0; i < lines.Count; i++)
                {
                    if (i > 0) writer.WriteLine();
                    writer.Write(lines[i]);
                }
                writer.Flush();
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
