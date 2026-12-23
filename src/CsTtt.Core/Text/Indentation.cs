namespace CsTtt.Text;

public readonly record struct Indentation(bool UseTabs, int Size)
{
    public string Unit => UseTabs ? "\t" : new string(' ', Size);

    /// <summary>Guesses the indentation a file already uses, or returns <paramref name="fallback"/>.</summary>
    public static Indentation Detect(IReadOnlyList<string> lines, Indentation fallback)
    {
        var tabs = 0;
        Span<int> steps = stackalloc int[9];
        steps.Clear();
        var previous = 0;
        foreach (var line in lines.Take(2000))
        {
            if (line.Length == 0) continue;
            if (line[0] == '\t') { tabs++; continue; }
            var spaces = line.AsSpan().IndexOfAnyExcept(' ');
            if (spaces < 0) continue;
            // Lines inside block comments are indented by one extra space.
            if (line[spaces] == '*') continue;
            if (spaces - previous is >= 2 and <= 8 and var step) steps[step]++;
            previous = spaces;
        }
        var best = 0;
        for (var i = 2; i <= 8; i++) if (steps[i] > steps[best]) best = i;
        if (tabs > 0 && tabs >= steps[best]) return fallback with { UseTabs = true };
        return steps[best] > 0 ? new Indentation(false, best) : fallback;
    }

    /// <summary>Width of the leading blanks, with a tab counting as four, or -1 for a blank line.</summary>
    public static int Level(string line)
    {
        var level = 0;
        foreach (var c in line)
        {
            if (c == ' ') level++;
            else if (c == '\t') level += 4;
            else return level;
        }
        return -1;
    }

    public static string Leading(string line)
    {
        var at = line.AsSpan().IndexOfAnyExcept(' ', '\t');
        return at < 0 ? line : line[..at];
    }
}
