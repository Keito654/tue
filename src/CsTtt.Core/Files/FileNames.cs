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
}
