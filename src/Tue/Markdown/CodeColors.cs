using Tue.App;
using Tue.Editing;
using Tue.Text;

namespace Tue.Markdown;

/// <summary>The colors of the code blocks in rendered Markdown. The grammars are shared with the editors, so all of this belongs to the thread of the screen.</summary>
sealed class CodeColors(Action<Action> post, Action loaded)
{
    readonly List<(string Language, Highlighter Highlighter, TextBuffer Code)> _blocks = [];

    public void Read(IEnumerable<MarkdownRow> rows)
    {
        var count = 0;
        foreach (var block in rows.Where(row => row.Code is not null).GroupBy(row => (row.Code!.Value.Block, row.Code.Value.Language)))
        {
            string[] code = [.. block.Select(row => row.Text[row.Code!.Value.Start..])];
            // The same block with other text stays, so that its colors do not go for a moment with every letter.
            if (count == _blocks.Count || _blocks[count].Language != block.Key.Language)
            {
                var buffer = new TextBuffer([.. code]);
                var highlighter = new Highlighter(buffer);
                _blocks.Insert(count, (block.Key.Language, highlighter, buffer));
                _ = LoadAsync(highlighter, block.Key.Language);
            }
            else if (!_blocks[count].Code.Lines.SequenceEqual(code))
            {
                _blocks[count].Code.SetLines(code);
                _blocks[count].Code.ForgetEdits();
            }
            count++;
        }
        _blocks.RemoveRange(count, _blocks.Count - count);
    }

    async Task LoadAsync(Highlighter highlighter, string language)
        => await highlighter.LoadAsync(await Task.Run(() => Languages.FileNameOf(language)).ConfigureAwait(false), post, loaded).ConfigureAwait(false);

    public ReadOnlySpan<StyledSpan> SpansOf(MarkdownRow row)
    {
        if (row.Code is not var (_, block, line, start) || block >= _blocks.Count || _blocks[block].Highlighter.SpansOf(line) is not { Length: > 0 } tokens) return row.Spans;
        // What the grammar leaves out looks like code without a language.
        var code = row.Spans[^1];
        List<StyledSpan> spans = [.. row.Spans.AsSpan(..^1)];
        var at = start;
        foreach (var token in tokens)
        {
            if (start + token.Start > at) spans.Add(code with { Start = at, End = start + token.Start });
            spans.Add(token with { Start = start + token.Start, End = at = start + token.End });
        }
        if (at < code.End) spans.Add(code with { Start = at });
        return spans.ToArray();
    }
}
