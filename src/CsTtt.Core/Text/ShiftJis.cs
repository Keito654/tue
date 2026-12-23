using System.Buffers;
using System.Text;

namespace CsTtt.Text;

/// <summary>Shift_JIS as Windows uses it (code page 932).</summary>
static class ShiftJis
{
    /// <summary>Knows every code, and gives "・" for the ones that do not exist.</summary>
    static readonly Encoding Loose = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

    /// <summary>Fails on bytes and characters that the encoding does not have.</summary>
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

    /// <exception cref="DecoderFallbackException">The bytes are not Shift_JIS.</exception>
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        var text = Strict.GetString(bytes);
        return text.AsSpan().ContainsAny(Unused) ? throw new DecoderFallbackException() : text;
    }

    /// <summary>For text that may be cut off. Bytes that make no sense become "・".</summary>
    public static string DecodeLoosely(ReadOnlySpan<byte> bytes) => Loose.GetString(bytes);

    /// <exception cref="EncoderFallbackException">Shift_JIS lacks a character of the text.</exception>
    public static byte[] Encode(string text)
    {
        if (text.AsSpan().ContainsAny(Variants)) text = string.Concat(text.Select(c => SameCharacter.GetValueOrDefault(c, c)));
        return Strict.GetBytes(text);
    }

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
