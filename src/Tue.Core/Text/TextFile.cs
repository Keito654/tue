using System.Buffers;
using System.Text;
using System.Text.Json.Serialization;
using Tue.Diff;

namespace Tue.Text;

public sealed class NotTextException(string path) : IOException($"{Path.GetFileName(path)} は UTF-8 か Shift_JIS のテキストではないため開けません");

public sealed class NotEncodableException(int line, string character) : IOException($"{line + 1} 行目の「{character}」は Shift_JIS にない文字です");

public enum TextEncoding
{
    [JsonStringEnumMemberName("utf-8")] Utf8,
    [JsonStringEnumMemberName("utf-8-bom")] Utf8Bom,
    [JsonStringEnumMemberName("shift_jis")] ShiftJis,
}

public sealed record TextFormat(string NewLine, TextEncoding Encoding)
{
    public static TextFormat Default { get; } = new("\n", TextEncoding.Utf8);
    /// <summary>Null when the text alone tells every byte of the file.</summary>
    public OriginalLines? Original { get; init; }
    public string NewLineName => Original?.Breaks is not null ? "改行混在" : NewLine switch { "\r\n" => "CRLF", "\r" => "CR", _ => "LF" };
    public string EncodingName => NameOf(Encoding);
    public static string NameOf(TextEncoding encoding) => encoding switch { TextEncoding.Utf8Bom => "UTF-8 BOM", TextEncoding.ShiftJis => "Shift_JIS", _ => "UTF-8" };
}

/// <summary>What a file had that its decoded text does not tell. Saving gives it back to the lines that are still there.</summary>
/// <param name="Breaks">The line break after each line but the last, or null when the file has only one kind.</param>
/// <param name="Bytes">The bytes of lines that Shift_JIS would write in another way, because a character such as ≒ has two codes.</param>
public sealed record OriginalLines(IReadOnlyList<string> Lines, IReadOnlyList<string>? Breaks, IReadOnlyDictionary<int, byte[]> Bytes)
{
    /// <returns>For each line of a later version the line it was here, or -1 for a new one.</returns>
    public int[] SourcesOf(IReadOnlyList<string> later)
    {
        var sources = new int[later.Count];
        Array.Fill(sources, -1);
        var (old, now) = (0, 0);
        foreach (var hunk in LineDiff.Compute(Lines, later))
        {
            Pair(hunk.OldStart - old);
            Pair(Math.Min(hunk.OldCount, hunk.NewCount));
            (old, now) = (hunk.OldEnd, hunk.NewEnd);
        }
        Pair(Lines.Count - old);
        return sources;

        void Pair(int count)
        {
            for (; count > 0; count--) sources[now++] = old++;
        }
    }
}

public readonly record struct FileStamp(DateTime Written, long Size)
{
    public static FileStamp? Of(string path)
    {
        try { return new FileInfo(TextFile.TargetOf(path)) is { Exists: true } info ? new(info.LastWriteTimeUtc, info.Length) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}

public static class TextFile
{
    static readonly UTF8Encoding Utf8 = new(false, throwOnInvalidBytes: true);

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
        RequireRegular(path);
        var (lines, format) = decode(File.ReadAllBytes(path)) ?? throw new NotTextException(path);
        return (lines, format, stamp);
    }

    /// <summary>Returns null when the bytes are binary or in another encoding. Shift_JIS text is almost never valid UTF-8, so trying UTF-8 first tells them apart.</summary>
    /// <param name="like">Another version of the text. Lines that did not change share its strings, which saves most of the memory for a second version.</param>
    public static (List<string> Lines, TextFormat Format)? Decode(byte[] bytes, IReadOnlyList<string>? like = null)
        => Decode(bytes, bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? TextEncoding.Utf8Bom : TextEncoding.Utf8, like) ?? Decode(bytes, TextEncoding.ShiftJis, like);

    /// <summary>Returns null when the bytes are not in this encoding.</summary>
    public static (List<string> Lines, TextFormat Format)? Decode(ReadOnlySpan<byte> bytes, TextEncoding encoding, IReadOnlyList<string>? like = null)
    {
        if (encoding != TextEncoding.ShiftJis && bytes.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[3..];
        if (bytes.Contains((byte)0) || encoding != TextEncoding.ShiftJis && !System.Text.Unicode.Utf8.IsValid(bytes)) return null;
        var lineEstimate = bytes.Count((byte)'\n') + 1;
        if (lineEstimate == 1 && bytes.Contains((byte)'\r')) lineEstimate = bytes.Count((byte)'\r') + 1;
        // Files in conflict are read line by line, so a call for one line allocates no more than it needs.
        var lines = new List<string>(lineEstimate);
        string? firstBreak = null;
        var breakCount = 0;
        List<string>? breaks = null;
        Dictionary<int, byte[]>? kept = null;
        var known = new KnownLines(like ?? [], lineEstimate);
        try
        {
            while (true)
            {
                // Both encodings use the bytes of line breaks for nothing else.
                var at = bytes.IndexOfAny((byte)'\r', (byte)'\n');
                var line = at < 0 ? bytes : bytes[..at];
                if (encoding != TextEncoding.ShiftJis || Ascii.IsValid(line) || IsConflictLabel(line)) lines.Add(known.Decode(line, lines.Count));
                else
                {
                    var text = ShiftJis.Decode(line);
                    lines.Add(known.Find(text, lines.Count) ?? text);
                    if (IsConflictLabel(lines[^1]) || !ShiftJis.MatchesEncoded(lines[^1], line)) (kept ??= [])[lines.Count - 1] = line.ToArray();
                }
                if (at < 0) break;
                bytes = bytes[at..];
                var br = bytes.StartsWith("\r\n"u8) ? "\r\n" : bytes[0] == '\n' ? "\n" : "\r";
                if (breaks is not null) breaks.Add(br);
                else if (firstBreak is null) { firstBreak = br; breakCount = 1; }
                else if (ReferenceEquals(firstBreak, br)) breakCount++;
                else
                {
                    breaks = new List<string>(Math.Max(lineEstimate, breakCount + 1));
                    for (var i = 0; i < breakCount; i++) breaks.Add(firstBreak);
                    breaks.Add(br);
                }
                bytes = bytes[br.Length..];
            }
        }
        catch (DecoderFallbackException) { return null; }
        var newLine = breaks is null ? firstBreak ?? "\n" : MostUsed(breaks);
        var isMixed = breaks is not null;
        return (lines, new TextFormat(newLine, encoding) { Original = isMixed || kept is not null ? new([.. lines], isMixed ? breaks : null, kept ?? []) : null });

        static string MostUsed(List<string> breaks)
        {
            var (crlf, lf) = (0, 0);
            for (var i = 0; i < breaks.Count; i++)
            {
                var b = breaks[i];
                if (b == "\r\n") crlf++;
                else if (b == "\n") lf++;
            }
            return crlf > lf ? "\r\n" : lf == 0 ? "\r" : "\n";
        }
    }

    /// <summary>Finds the string of a line in another version, at the same distance from the start or the end.</summary>
    struct KnownLines(IReadOnlyList<string> lines, int count)
    {
        char[] _buffer = [];

        public string Decode(ReadOnlySpan<byte> utf8, int at)
        {
            if (lines.Count == 0) return utf8.IsEmpty ? "" : Utf8.GetString(utf8);
            if (utf8.IsEmpty) return "";
            if (_buffer.Length < utf8.Length) _buffer = new char[Math.Max(utf8.Length, 256)];
            var text = _buffer.AsSpan(0, Utf8.GetChars(utf8, _buffer));
            return Find(text, at) ?? text.ToString();
        }

        public readonly string? Find(ReadOnlySpan<char> text, int at)
        {
            if (text.IsEmpty) return "";
            var fromEnd = at + lines.Count - count;
            if (at < lines.Count && text.SequenceEqual(lines[at])) return lines[at];
            return fromEnd >= 0 && fromEnd < lines.Count && text.SequenceEqual(lines[fromEnd]) ? lines[fromEnd] : null;
        }
    }

    /// <summary>Git writes branch names and commit subjects into conflicts as UTF-8, whatever the encoding of the file.</summary>
    static bool IsConflictLabel(ReadOnlySpan<byte> line)
        => (line.StartsWith("<<<<<<< "u8) || line.StartsWith(">>>>>>> "u8) || line.StartsWith("||||||| "u8)) && System.Text.Unicode.Utf8.IsValid(line);

    public static bool IsConflictLabel(string line)
        => line.StartsWith("<<<<<<< ", StringComparison.Ordinal) || line.StartsWith(">>>>>>> ", StringComparison.Ordinal) || line.StartsWith("||||||| ", StringComparison.Ordinal);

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

    /// <exception cref="NotEncodableException">The encoding lacks a character.</exception>
    public static void Write(Stream stream, IReadOnlyList<string> lines, TextFormat format)
    {
        var (original, sources) = (format.Original, format.Original?.SourcesOf(lines));
        var labels = format.Encoding == TextEncoding.ShiftJis ? ConflictLabels(lines) : null;
        var buf = ArrayPool<byte>.Shared.Rent(16 * 1024);
        var pos = 0;
        try
        {
            if (format.Encoding == TextEncoding.Utf8Bom) WriteBytes(Encoding.UTF8.Preamble);
            var last = "";
            for (var i = 0; i < lines.Count; i++)
            {
                var isUtf8 = format.Encoding != TextEncoding.ShiftJis || labels!.Contains(i) && !(sources is not null && original!.Bytes.ContainsKey(sources[i]));
                try
                {
                    if (isUtf8) WriteUtf8(lines[i]);
                    else WriteBytes(InShiftJis(i));
                }
                catch (EncoderFallbackException e) { throw new NotEncodableException(i, e.CharUnknownHigh != 0 ? new string([e.CharUnknownHigh, e.CharUnknownLow]) : e.CharUnknown.ToString()); }
                if (i == lines.Count - 1) break;
                var next = sources is not null && original!.Breaks is { } breaks && sources[i] >= 0 && sources[i] < breaks.Count ? breaks[sources[i]] : format.NewLine;
                // Behind a lone \r, the \n of a blank line would read as the second half of one line break.
                if (last == "\r" && next == "\n" && lines[i].Length == 0) next = "\r\n";
                switch (next)
                {
                    case "\n": WriteBytes("\n"u8); break;
                    case "\r\n": WriteBytes("\r\n"u8); break;
                    case "\r": WriteBytes("\r"u8); break;
                    default: WriteUtf8(next); break;
                }
                last = next;
            }
            Flush();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }

        void Flush()
        {
            if (pos == 0) return;
            stream.Write(buf, 0, pos);
            pos = 0;
        }

        void WriteBytes(ReadOnlySpan<byte> data)
        {
            if (data.Length > buf.Length)
            {
                Flush();
                stream.Write(data);
                return;
            }
            if (pos + data.Length > buf.Length) Flush();
            data.CopyTo(buf.AsSpan(pos));
            pos += data.Length;
        }

        void WriteUtf8(string text)
        {
            if (text.Length == 0) return;
            var maxBytes = Encoding.UTF8.GetMaxByteCount(text.Length);
            if (maxBytes <= buf.Length)
            {
                if (pos + maxBytes > buf.Length) Flush();
                pos += Encoding.UTF8.GetBytes(text.AsSpan(), buf.AsSpan(pos));
                return;
            }
            Flush();
            var large = ArrayPool<byte>.Shared.Rent(maxBytes);
            try
            {
                var written = Encoding.UTF8.GetBytes(text.AsSpan(), large);
                stream.Write(large, 0, written);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(large);
            }
        }

        byte[] InShiftJis(int line)
            => sources is not null && original!.Bytes.TryGetValue(sources[line], out var bytes) ? ShiftJis.EncodeLike(lines[line], original.Lines[sources[line]], bytes) : ShiftJis.Encode(lines[line]);
    }

    /// <summary>Writes into the existing file, so that hard links, the owner and extended attributes stay. The file is as before if it has no room to grow.</summary>
    /// <exception cref="NotEncodableException">The encoding lacks a character. The file is as before.</exception>
    public static FileStamp? Save(string path, IReadOnlyList<string> lines, TextFormat format)
    {
        using var content = new MemoryStream();
        Write(content, lines, format);
        var target = TargetOf(path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        RequireRegular(target);
        using (var file = OpenForWriting(target))
        {
            var before = (file.Length, Written: File.GetLastWriteTimeUtc(file.SafeFileHandle));
            var text = content.GetBuffer().AsSpan(0, (int)content.Length);
            // A crash in the middle of writing would leave neither the old nor the new text.
            var copy = before.Length > 0 ? SaveCopy(content) : null;
            if (text.Length > before.Length)
            {
                file.Position = before.Length;
                try { file.Write(text[(int)before.Length..]); }
                catch (IOException)
                {
                    file.SetLength(before.Length);
                    File.SetLastWriteTimeUtc(file.SafeFileHandle, before.Written);
                    if (copy is not null) DeleteQuietly(copy);
                    throw;
                }
            }
            try
            {
                file.Position = 0;
                file.Write(text[..(int)Math.Min(before.Length, text.Length)]);
                file.SetLength(text.Length);
                file.Flush(flushToDisk: true);
            }
            catch (IOException e) when (copy is not null) { throw new IOException($"途中で失敗しました。内容の写しは {copy} にあります。{e.Message}", e); }
            if (copy is not null) DeleteQuietly(copy);
        }
        return FileStamp.Of(target);
    }

    static void DeleteQuietly(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static FileStream OpenForWriting(string path)
    {
        try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite, bufferSize: 0); }
        catch (UnauthorizedAccessException e) { throw new IOException($"{Path.GetFileName(path)} は書き込み禁止です", e); }
    }

    static string SaveCopy(MemoryStream content)
    {
        var path = Path.Combine(Path.GetTempPath(), $"tue-{Guid.NewGuid():N}");
        try
        {
            using var file = CreatePrivate(path);
            content.WriteTo(file);
            file.Flush(flushToDisk: true);
            return path;
        }
        catch (IOException) { DeleteQuietly(path); throw; }
    }

    /// <summary>A new file that other users cannot read, for the folder of temporary files that they may share.</summary>
    public static FileStream CreatePrivate(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(path, options);
    }

    /// <summary>The file that a link leads to, or the path itself.</summary>
    /// <exception cref="IOException">The links go in a circle.</exception>
    public static string TargetOf(string path)
        => new FileInfo(path).LinkTarget is null
            ? Path.GetFullPath(path)
            : File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? Path.GetFullPath(path);

    /// <summary>Reading a named pipe or a device could wait forever.</summary>
    static void RequireRegular(string path)
    {
        if (new FileInfo(TargetOf(path)) is not { Exists: true, Length: 0 } file) return;
        try
        {
            // Opening a pipe only to read waits for a writer. Opening it for both does not.
            // On Windows, Read avoids ERROR_SHARING_VIOLATION on 0-byte files held open for read sharing.
            var access = OperatingSystem.IsWindows() ? FileAccess.Read : FileAccess.ReadWrite;
            using var handle = File.OpenHandle(file.FullName, FileMode.Open, access, FileShare.ReadWrite);
            if (handle.Type == FileHandleType.RegularFile) return;
        }
        catch (UnauthorizedAccessException) { return; }
        throw new IOException($"{Path.GetFileName(path)} は通常のファイルではないため開けません");
    }
}
