using System.Buffers;
using System.Text;

namespace CsTtt.Text;

static class ShiftJis
{
    static readonly Encoding Loose = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

    static readonly Encoding Strict = CodePagesEncodingProvider.Instance.GetEncoding(932, EncoderFallback.ExceptionFallback, new Alternatives())!;

    /// <summary>The same Japanese character has two Unicode values: the first is what macOS and Linux type, the second is what code page 932 knows.</summary>
    static readonly Dictionary<char, char> SameCharacter = new()
    {
        ['\u301C'] = '\uFF5E', // 〜
        ['\u2212'] = '\uFF0D', // −
        ['\u2016'] = '\u2225', // ‖
        ['\u2014'] = '\u2015', // —
        ['\u00A2'] = '\uFFE0', // ¢
        ['\u00A3'] = '\uFFE1', // £
        ['\u00AC'] = '\uFFE2', // ¬
    };
    static readonly SearchValues<char> Variants = SearchValues.Create([.. SameCharacter.Keys]);

    /// <summary>What the code page gives for 0x80, 0xA0, 0xFD, 0xFE and 0xFF. No Japanese text has them, but binary files and other encodings do.</summary>
    static readonly SearchValues<char> Unused = SearchValues.Create("\u0080\uF8F0\uF8F1\uF8F2\uF8F3");

    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        var text = Strict.GetString(bytes);
        return text.AsSpan().ContainsAny(Unused) ? throw new DecoderFallbackException() : text;
    }

    public static string DecodeLoosely(ReadOnlySpan<byte> bytes) => Loose.GetString(bytes);

    /// <summary>The text as it reads after it was stored in Shift_JIS. No character moves.</summary>
    public static string AsStored(string text) => text.AsSpan().ContainsAny(Variants)
        ? string.Create(text.Length, text, static (dst, src) =>
        {
            for (var i = 0; i < src.Length; i++) dst[i] = SameCharacter.GetValueOrDefault(src[i], src[i]);
        })
        : text;

    public static byte[] Encode(string text) => Strict.GetBytes(AsStored(text));

    public static bool MatchesEncoded(string text, ReadOnlySpan<byte> expected)
    {
        var stored = AsStored(text);
        var maxBytes = Strict.GetMaxByteCount(stored.Length);
        byte[]? rented = null;
        Span<byte> buffer = maxBytes <= 512 ? stackalloc byte[512] : (rented = ArrayPool<byte>.Shared.Rent(maxBytes));
        try
        {
            var written = Strict.GetBytes(stored.AsSpan(), buffer);
            return buffer[..written].SequenceEqual(expected);
        }
        finally
        {
            if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>Encodes an edited line but takes over the codes of characters that were there before.</summary>
    public static byte[] EncodeLike(string text, string before, byte[] bytesBefore)
    {
        var head = text.AsSpan().CommonPrefixLength(before);
        var tail = 0;
        while (tail < Math.Min(text.Length, before.Length) - head && text[^(tail + 1)] == before[^(tail + 1)]) tail++;
        var (middle, old) = (AsStored(text[head..^tail]), CodesOf(before, bytesBefore));
        var bytes = Encode(middle);
        // Several edits can lie in between. A character that occurs there as often as before is taken for the same one.
        var places = old[head..(before.Length - tail)].ToLookup(code => code.Character, code => code.At);
        foreach (var same in CodesOf(middle, bytes).SkipLast(1).GroupBy(code => code.Character, code => code.At).Where(g => g.Count() == places[g.Key].Count()))
            foreach (var (to, from) in same.Zip(places[same.Key])) bytesBefore.AsSpan(from, SizeOf(bytesBefore[from])).CopyTo(bytes.AsSpan(to));
        return [.. bytesBefore[..old[head].At], .. bytes, .. bytesBefore[old[before.Length - tail].At..]];
    }

    /// <summary>Where the code of each character starts, and at last the end.</summary>
    static (char Character, int At)[] CodesOf(string text, byte[] bytes)
    {
        var (codes, at) = (new (char, int)[text.Length + 1], 0);
        for (var i = 0; i < text.Length; at += SizeOf(bytes[at]), i++) codes[i] = (text[i], at);
        codes[^1] = ('\0', bytes.Length);
        return codes;
    }

    static int SizeOf(byte first) => first is >= 0x81 and <= 0x9F or >= 0xE0 and <= 0xFC ? 2 : 1;

    /// <summary>Some characters have a second code, such as ≒ in 0x8790. The strict decoder refuses it because writing gives the first code.</summary>
    sealed class Alternatives : DecoderFallback
    {
        public override int MaxCharCount => 1;
        public override DecoderFallbackBuffer CreateFallbackBuffer() => new Buffer();

        sealed class Buffer : DecoderFallbackBuffer
        {
            string _text = "";
            int _at;

            public override bool Fallback(byte[] bytesUnknown, int index)
            {
                (_text, _at) = (Loose.GetString(bytesUnknown), 0);
                return bytesUnknown.Length == 2 && _text != "・" ? true : throw new DecoderFallbackException("Not Shift_JIS", bytesUnknown, index);
            }

            public override char GetNextChar() => _at < _text.Length ? _text[_at++] : '\0';
            public override bool MovePrevious() => _at > 0 && --_at >= 0;
            public override int Remaining => _text.Length - _at;
        }
    }
}
