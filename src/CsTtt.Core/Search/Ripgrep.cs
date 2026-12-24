using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CsTtt.Text;

namespace CsTtt.Search;

/// <summary>What to look for in the files of a folder. The filters are globs separated by commas.</summary>
public sealed record FileQuery(TextQuery Text, string Include = "", string Exclude = "");

/// <summary>One match. <see cref="Preview"/> is the part of the line around it, and the match starts at <see cref="PreviewStart"/> there.</summary>
public sealed record LineMatch(int Line, int Start, int End, string Preview, int PreviewStart)
{
    public int PreviewEnd => Math.Min(Preview.Length, PreviewStart + End - Start);
}

/// <param name="IsCut">True when the file has more matches than were kept.</param>
public sealed record FileMatches(string Path, IReadOnlyList<LineMatch> Matches, bool IsCut);

public readonly record struct LineEdit(int Line, int Start, int End, string Text)
{
    public TextSpan Span => new(new(Line, Start), new(Line, End));
}

public static partial class Ripgrep
{
    const int MaxLines = 100;
    const int MaxMatches = 1000;
    /// <summary>Output lines are cut at this length. ripgrep repeats the whole line of a match, which can be a minified bundle.</summary>
    const int MaxRecord = 16 << 20;
    /// <summary>File names given to ripgrep at a time. Windows allows 32K characters in all.</summary>
    const int MaxArguments = 100;
    const int MaxArgumentLength = 24_000;

    public const string NotInstalled = "ripgrep (rg) が見つかりません。検索には ripgrep が必要です。\n\nmacOS:\n  brew install ripgrep\nUbuntu / Debian:\n  sudo apt install ripgrep\nWindows:\n  winget install BurntSushi.ripgrep.MSVC";

    public const string Unreadable = "読めないファイルがありました";

    /// <summary>Searches a folder and returns each file as soon as it is done. Stop enumerating to stop ripgrep.</summary>
    /// <param name="unsaved">Text to search instead of what is on disk, by absolute path.</param>
    /// <exception cref="IOException">ripgrep is missing, did not accept the query, or could not read some files.</exception>
    public static async IAsyncEnumerable<FileMatches> SearchAsync(string folder, FileQuery query, IReadOnlyDictionary<string, (string Text, TextEncoding Encoding)> unsaved, [EnumeratorCancellation] CancellationToken cancel = default)
    {
        string[] globs = [.. Globs.Split(query.Include).SelectMany(g => new[] { "--glob", NormalizeGlob(g) }), .. Globs.Split(query.Exclude).SelectMany(g => new[] { "--glob", "!" + NormalizeGlob(g) })];
        if (unsaved.Count > 0)
        {
            foreach (var path in (await ListAsync("--files").ConfigureAwait(false)).Select(name => Path.GetFullPath(name, folder)).Where(unsaved.ContainsKey))
                await foreach (var file in FindAsync(folder, query.Text.For(unsaved[path].Encoding), [], ["-"], AsStored(unsaved[path].Text, unsaved[path].Encoding), MaxLines, cancel).ConfigureAwait(false))
                    if (file.Matches.Count > 0 || file.IsCut) yield return file with { Path = path };
        }
        // ripgrep takes text for UTF-8 unless told otherwise. What is not UTF-8 is searched again as Shift_JIS.
        var others = Task.Run(() => ListAsync("--files-with-matches", "--encoding=none", "--line-regexp", "--invert-match", "--regexp=.*"), cancel);
        // One folder that cannot be read fails the whole search, but only at its end. The files after it still count.
        IOException? problem = null;
        await using (var files = FindAsync(folder, query.Text, globs, ["./"], null, MaxLines, cancel).GetAsyncEnumerator(cancel))
        {
            while (await NextAsync(files).ConfigureAwait(false))
                if (!(await others.ConfigureAwait(false)).Contains(files.Current.Path) && Accept(files.Current) is { } found) yield return found;
        }
        foreach (var some in BatchArguments(await others.ConfigureAwait(false)))
            await foreach (var file in FindAsync(folder, query.Text.For(TextEncoding.ShiftJis), ["--encoding=shift_jis"], some, null, MaxLines, cancel).ConfigureAwait(false))
                if (Accept(file) is { } found) yield return found;
        if (problem is not null) throw problem;

        async Task<bool> NextAsync(IAsyncEnumerator<FileMatches> files)
        {
            try { return await files.MoveNextAsync().ConfigureAwait(false); }
            catch (IOException e) { problem = e; return false; }
        }

        async Task<HashSet<string>> ListAsync(params string[] options)
        {
            var names = new HashSet<string>();
            try { await foreach (var name in RunAsync(folder, [.. options, .. globs, "./"], null, cancel).ConfigureAwait(false)) names.Add(Encoding.UTF8.GetString(name.Span).TrimEnd('\r')); }
            catch (IOException) { /* The search itself runs into the same problem and reports it. */ }
            return names;
        }

        FileMatches? Accept(FileMatches file)
            => Path.GetFullPath(file.Path, folder) is var path && !unsaved.ContainsKey(path) && (file.Matches.Count > 0 || file.IsCut) ? file with { Path = path } : null;
    }

    static string NormalizeGlob(string glob) => OperatingSystem.IsWindows() ? glob.Replace('\\', '/') : glob;

    static IEnumerable<string[]> BatchArguments(IEnumerable<string> paths)
    {
        var batch = new List<string>();
        var length = 0;
        foreach (var path in paths)
        {
            var cost = path.Length + 3;
            if (batch.Count > 0 && (batch.Count >= MaxArguments || length + cost > MaxArgumentLength))
            {
                yield return [.. batch];
                batch.Clear();
                length = 0;
            }
            batch.Add(path);
            length += cost;
        }
        if (batch.Count > 0) yield return [.. batch];
    }

    static string AsStored(string text, TextEncoding encoding) => encoding == TextEncoding.ShiftJis ? ShiftJis.AsStored(text) : text;

    /// <summary>Works out how to replace every match in a text.</summary>
    /// <returns>Each match with the text that replaces it, in order.</returns>
    /// <exception cref="IOException">ripgrep failed, or found more in one line than fits in memory.</exception>
    public static async Task<List<(LineMatch Match, string Text)>> ReplacementsAsync(TextQuery query, string template, IReadOnlyList<string> lines, TextEncoding encoding, CancellationToken cancel = default)
    {
        query = query.For(encoding);
        var (folder, text) = (Path.GetTempPath(), AsStored(string.Join('\n', lines), encoding));
        List<LineMatch> matches = [];
        await foreach (var file in FindAsync(folder, query, [], ["-"], text, null, cancel).ConfigureAwait(false)) matches.AddRange(file.Matches);
        if (matches.Count == 0 || !query.IsRegex) return [.. matches.Select(m => (m, template))];

        // With both options ripgrep prints the replacement of each match on a line of its own, and nothing else.
        var texts = new List<string>();
        await foreach (var line in RunAsync(folder, ["--only-matching", "--replace", query.ForRipgrep(template), "--no-line-number", "--no-filename", "--color=never", .. Arguments(query), "-"], text, cancel).ConfigureAwait(false))
            texts.Add(Encoding.UTF8.GetString(line.Span).TrimEnd('\r'));
        if (texts.Count != matches.Count || texts.Exists(t => t.Length >= MaxRecord / 4)) throw new IOException("ripgrep の結果が一致しないため置換できません");
        return [.. matches.Zip(texts)];
    }

    /// <summary>Joins replacements into one edit for each changed line.</summary>
    public static IEnumerable<LineEdit> Edits(IReadOnlyList<string> lines, IEnumerable<(LineMatch Match, string Text)> replacements)
    {
        foreach (var line in replacements.GroupBy(r => r.Match.Line))
        {
            var (text, start, end) = (new StringBuilder(), -1, 0);
            foreach (var (match, replacement) in line)
            {
                if (start < 0) start = match.Start; else text.Append(lines[line.Key], end, match.Start - end);
                text.Append(replacement);
                end = match.End;
            }
            yield return new(line.Key, start, end, text.ToString());
        }
    }

    // --crlf keeps "$" in front of the whole line break and "\r" out of matches, as the editor shows no "\r" either.
    static string[] Arguments(TextQuery query) => ["--crlf", query.MatchCase ? "--case-sensitive" : "--ignore-case", .. query.IsRegex ? Array.Empty<string>() : ["--fixed-strings"], "--regexp", query.Pattern];

    static async IAsyncEnumerable<FileMatches> FindAsync(string folder, TextQuery query, string[] options, string[] targets, string? input, int? maxLines, [EnumeratorCancellation] CancellationToken cancel)
    {
        string[] limit = maxLines is { } max ? ["--max-count", (max + 1).ToString()] : [];
        var (matches, lines, isCut) = (new List<LineMatch>(), 0, false);
        await foreach (var record in RunAsync(folder, ["--json", .. limit, .. options, .. Arguments(query), .. targets], input, cancel).ConfigureAwait(false))
        {
            if (record.Length == MaxRecord)
            {
                isCut = maxLines is null ? throw new IOException("一致の多い長い行があるため置換できません") : true;
                continue;
            }
            var message = JsonSerializer.Deserialize(record.Span, RipgrepJson.Default.RgMessage)!;
            if (message.Type == "begin") (matches, lines, isCut) = ([], 0, false);
            else if (message.Type == "match") isCut = isCut || lines++ >= maxLines || !TryAdd(matches, message.Data!, maxLines is null ? int.MaxValue : MaxMatches);
            // The editor cannot open binary files, so matches in front of the first binary part are of no use.
            else if (message.Type == "end" && message.Data!.BinaryOffset is null) yield return new(Encoding.UTF8.GetString(message.Data.Path!), matches, isCut);
        }
    }

    static bool TryAdd(List<LineMatch> matches, RgData data, int max)
    {
        var line = data.Lines.AsSpan().TrimEnd("\r\n"u8);
        var indent = Math.Max(0, line.IndexOfAnyExcept((byte)' ', (byte)'\t'));
        var (at, column) = (0, 0);
        foreach (var match in data.Submatches ?? [])
        {
            if (matches.Count >= max) return false;
            var (start, end) = (Math.Min(match.Start, line.Length), Math.Min(match.End, line.Length));
            column += Encoding.UTF8.GetCharCount(line[at..start]);
            at = start;
            var (preview, previewStart) = Preview(line, Math.Min(indent, start), start, end);
            matches.Add(new(data.LineNumber - 1, column, column + Encoding.UTF8.GetCharCount(line[start..end]), preview, previewStart));
        }
        return true;
    }

    static (string Text, int MatchStart) Preview(ReadOnlySpan<byte> line, int indent, int start, int end)
    {
        const int lead = 60, tail = 200;
        var from = Math.Max(indent, start - lead * 4);
        while (from < start && IsInsideCharacter(line[from])) from++;
        var to = Math.Min(line.Length, start + tail * 3);
        while (to < line.Length && IsInsideCharacter(line[to])) to--;
        var before = Encoding.UTF8.GetString(line[from..start]);
        if (from > indent || before.Length > lead)
        {
            var cut = Math.Max(0, before.Length - lead);
            while (cut < before.Length && (char.IsLowSurrogate(before[cut]) || char.GetUnicodeCategory(before[cut]) == System.Globalization.UnicodeCategory.NonSpacingMark)) cut++;
            before = "…" + before[cut..];
        }
        var after = Encoding.UTF8.GetString(line[start..to]);
        if (after.Length > tail) after = after[..(char.IsLowSurrogate(after[tail]) ? tail - 1 : tail)];
        return ((before + after).Replace('\t', ' '), before.Length);
    }

    static bool IsInsideCharacter(byte b) => (b & 0xC0) == 0x80;

    static async IAsyncEnumerable<ReadOnlyMemory<byte>> RunAsync(string folder, string[] args, string? input, [EnumeratorCancellation] CancellationToken cancel)
    {
        // The user's ripgrep config could change what is found or how it is printed.
        var start = new ProcessStartInfo("rg", ["--no-config", "--no-messages", .. args])
        {
            WorkingDirectory = folder, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8, UseShellExecute = false, CreateNoWindow = true,
        };
        using var process = Launch(start);
        try
        {
            var errors = process.StandardError.ReadToEndAsync(cancel);
            var writing = WriteAsync(process.StandardInput.BaseStream, input, cancel);
            var output = process.StandardOutput.BaseStream;
            var buffer = new byte[64 * 1024];
            var (length, skipping) = (0, false);
            while (await output.ReadAsync(buffer.AsMemory(length), cancel).ConfigureAwait(false) is > 0 and var read)
            {
                var (first, scanned) = (0, length);
                length += read;
                while (buffer.AsSpan(scanned, length - scanned).IndexOf((byte)'\n') is >= 0 and var at)
                {
                    if (!skipping) yield return buffer.AsMemory(first, scanned + at - first);
                    skipping = false;
                    first = scanned = scanned + at + 1;
                }
                length -= first;
                buffer.AsSpan(first, length).CopyTo(buffer);
                if (length < buffer.Length) continue;
                if (length < MaxRecord) Array.Resize(ref buffer, length * 2);
                else
                {
                    if (!skipping) yield return buffer;
                    (skipping, length) = (true, 0);
                }
            }
            await writing.ConfigureAwait(false);
            await process.WaitForExitAsync(cancel).ConfigureAwait(false);
            var error = await errors.ConfigureAwait(false);
            // 1 means that nothing was found.
            if (process.ExitCode > 1) throw new IOException(error.Length > 0 ? error.Trim() : Unreadable);
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        }
    }

    static Process Launch(ProcessStartInfo start)
    {
        try { return Process.Start(start)!; }
        catch (Win32Exception e) when (!Directory.Exists(start.WorkingDirectory)) { throw new IOException($"フォルダがありません: {start.WorkingDirectory}", e); }
        catch (Win32Exception e) when (e.NativeErrorCode == 2) { throw new IOException(NotInstalled, e); }
        catch (Win32Exception e) { throw new IOException(e.Message, e); }
    }

    static async Task WriteAsync(Stream stream, string? input, CancellationToken cancel)
    {
        try
        {
            await using (stream)
                if (input is not null) await stream.WriteAsync(Encoding.UTF8.GetBytes(input), cancel).ConfigureAwait(false);
        }
        catch (IOException) { /* ripgrep ended early. Its exit code tells why. */ }
    }
}

sealed record RgMessage(string Type, RgData? Data);
sealed record RgData([property: JsonConverter(typeof(RgText))] byte[]? Path, [property: JsonConverter(typeof(RgText))] byte[]? Lines, int LineNumber, RgMatch[]? Submatches, long? BinaryOffset);
/// <summary>Offsets in bytes of UTF-8.</summary>
sealed record RgMatch(int Start, int End);

/// <summary>Reads {"text": "..."}, or {"bytes": "base64"} for text that is not UTF-8. ripgrep counts in bytes, so the text stays UTF-8.</summary>
sealed class RgText : JsonConverter<byte[]>
{
    public override byte[] Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        byte[] value = [];
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var isText = reader.ValueTextEquals("text"u8);
            reader.Read();
            if (!isText) { value = reader.GetBytesFromBase64(); continue; }
            value = new byte[reader.ValueSpan.Length];
            Array.Resize(ref value, reader.CopyString(value));
        }
        return value;
    }

    public override void Write(Utf8JsonWriter writer, byte[] value, JsonSerializerOptions options) => throw new NotSupportedException();
}

[JsonSerializable(typeof(RgMessage))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
sealed partial class RipgrepJson : JsonSerializerContext;
