using System.Text;
using CsTtt.Text;

namespace CsTtt.Git;

/// <summary>Reads the text of a patch. Git's own lines are UTF-8, and the lines of every file are in the encoding of that file.</summary>
public static class PatchText
{
    public static string Decode(byte[] patch)
    {
        var text = new StringBuilder();
        var file = new List<Range>();
        var (at, inHunk) = (0, false);
        while (at < patch.Length)
        {
            var end = Array.IndexOf(patch, (byte)'\n', at) is >= 0 and var found ? found : patch.Length;
            var line = patch.AsSpan(at..end);
            if (line.StartsWith("@@"u8)) inHunk = true;
            else if (line.StartsWith("diff --git "u8)) { Flush(); inHunk = false; }
            if (inHunk) file.Add(at..end); else text.Append(Encoding.UTF8.GetString(line)).Append('\n');
            at = end + 1;
        }
        Flush();
        return text.ToString();

        void Flush()
        {
            // A commit can convert a file, so the old and the new lines may differ in their encoding.
            var (old, @new) = (IsShiftJis((byte)'-'), IsShiftJis((byte)'+'));
            foreach (var range in file)
                text.Append((patch[range.Start.Value] == '-' ? old : @new) ? ShiftJis.DecodeLoosely(patch.AsSpan(range)) : Encoding.UTF8.GetString(patch.AsSpan(range))).Append('\n');
            file.Clear();
        }

        bool IsShiftJis(byte sign)
        {
            using var lines = new MemoryStream();
            // Git may cut the text after "@@" in the middle of a character.
            foreach (var range in file.Where(r => patch[r.Start.Value] == sign || patch[r.Start.Value] == ' ')) lines.Write([.. patch.AsSpan(range), (byte)'\n']);
            return TextFile.Decode(lines.ToArray()) is { Format.Encoding: TextEncoding.ShiftJis };
        }
    }
}
