using Tue.App;

namespace Tue.Tests;

/// <summary>What terminals send for a key.</summary>
static class KeyBytes
{
    const string Shifted = "~!@#$%^&*()_+{}|:\"<>?";
    const string Unshifted = "`1234567890-=[]\\;',./";

    static readonly Dictionary<string, (string Number, char Final)> Codes = new()
    {
        ["up"] = ("", 'A'), ["down"] = ("", 'B'), ["right"] = ("", 'C'), ["left"] = ("", 'D'), ["home"] = ("", 'H'), ["end"] = ("", 'F'),
        ["insert"] = ("2", '~'), ["delete"] = ("3", '~'), ["pageup"] = ("5", '~'), ["pagedown"] = ("6", '~'),
        ["f1"] = ("", 'P'), ["f2"] = ("", 'Q'), ["f3"] = ("", 'R'), ["f4"] = ("", 'S'), ["f5"] = ("15", '~'), ["f6"] = ("17", '~'),
        ["f7"] = ("18", '~'), ["f8"] = ("19", '~'), ["f9"] = ("20", '~'), ["f10"] = ("21", '~'), ["f11"] = ("23", '~'), ["f12"] = ("24", '~'),
    };

    public static string Of(string key, KeyEncoding encoding)
    {
        var stroke = Stroke.Parse(key);
        return encoding == KeyEncoding.Kitty ? Kitty(stroke) : Vt(stroke);
    }

    static int Modifier(Stroke key) => 1 + (key.Shift ? 1 : 0) + (key.Alt ? 2 : 0) + (key.Ctrl ? 4 : 0) + (key.Cmd ? 8 : 0);

    static string? Named(Stroke key)
    {
        if (!Codes.TryGetValue(key.Key, out var code)) return null;
        var modifier = Modifier(key);
        return modifier > 1 ? $"\e[{(code.Number == "" ? "1" : code.Number)};{modifier}{code.Final}"
            : code.Final == '~' ? $"\e[{code.Number}~" : key.Key[0] == 'f' ? $"\eO{code.Final}" : $"\e[{code.Final}";
    }

    static char Typed(Stroke key) => key.Key switch
    {
        "space" => ' ',
        [var c] when !key.Shift => c,
        [var c] => Unshifted.IndexOf(c) is >= 0 and var at ? Shifted[at] : char.ToUpperInvariant(c),
        _ => throw new ArgumentException($"Unknown key: {key}"),
    };

    static string Vt(Stroke key)
    {
        if (Named(key) is { } named) return named;
        if (key.Cmd) throw new ArgumentException($"No terminal sends {key} like this.");
        var alt = key.Alt ? "\e" : "";
        return key.Key switch
        {
            "enter" => alt + "\r",
            "escape" => alt + "\e",
            "tab" => key.Shift ? "\e[Z" : alt + "\t",
            "backspace" => alt + (key.Ctrl ? "\b" : "\x7f"),
            _ when !key.Ctrl => alt + Typed(key),
            _ => alt + Typed(key) switch
            {
                ' ' or '@' or '2' or '`' => '\0',
                '/' or '7' or '_' => '\x1f',
                '~' or '^' or '6' => '\x1e',
                '3' => '\e', '4' or '|' => '\x1c', '5' or '}' => '\x1d', '8' or '?' => '\x7f', '{' => '\e',
                >= 'A' and <= 'z' and var c => (char)(c & 0x1f),
                var c => c,
            },
        };
    }

    static string Kitty(Stroke key)
    {
        var modifier = Modifier(key);
        if (key.Key is "f1" or "f2" or "f4" && modifier == 1) return $"\e[{Codes[key.Key].Final}";
        if (key.Key == "f3") return modifier == 1 ? "\e[13~" : $"\e[13;{modifier}~";
        if (Named(key) is { } named) return named;
        if (modifier == 1 && key.Key is "enter" or "tab" or "backspace") return Vt(key);
        if (modifier <= 2 && key.Key is not ("enter" or "tab" or "backspace" or "escape")) return Typed(key).ToString();
        var code = key.Key switch { "enter" => 13, "tab" => 9, "backspace" => 127, "escape" => 27, "space" => 32, var name => name[0] };
        return modifier == 1 ? $"\e[{code}u" : $"\e[{code};{modifier}u";
    }
}
