using System.Runtime.CompilerServices;
using CsTtt.App;
using CsTtt.Editing;
using CsTtt.SourceControl;
using CsTtt.Text;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;

namespace CsTtt.Markdown;

/// <param name="Source">The zero-based line of the Markdown text that the row comes from.</param>
sealed record MarkdownRow(string Text, StyledSpan[] Spans, int Source, bool IsCode);

static class MarkdownLayout
{
    static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables().UseTaskLists().UseEmphasisExtras(EmphasisExtraOptions.Strikethrough).UseCjkFriendlyEmphasis().UseAutoLinks().UseYamlFrontMatter().Build();

    /// <summary>Lays out Markdown as rows of text. Prose wraps at <paramref name="width"/> cells. Tables, code and HTML do not wrap.</summary>
    public static IReadOnlyList<MarkdownRow> Render(string text, int width)
    {
        try { return new MarkdownRenderer(width).Render(Markdig.Markdown.Parse(text, Pipeline)); }
        // The parser and the renderer both refuse text that is nested too deeply. Its source is still readable.
        catch (Exception e) when (e is ArgumentException or InsufficientExecutionStackException)
        {
            return [.. TextBuffer.SplitLines(text).Select((line, at) => new MarkdownRow(line, [], at, IsCode: true))];
        }
    }
}

sealed class MarkdownRenderer(int width)
{
    readonly record struct Run(string Text, Style Style, int Line);

    const int MinProseWidth = 6;

    static readonly Style Heading = Style.None.WithForeground(Palette.Accent) | TextStyle.Bold;
    static readonly Style Link = Style.None.WithForeground(Palette.Accent) | TextStyle.Underline;
    static readonly Style Code = Style.None.WithForeground(Palette.Warning);

    readonly List<MarkdownRow> _rows = [];
    string _indent = "";
    /// <summary>What the next row starts with instead of the indent, such as the bullet of a list item.</summary>
    string? _lead;
    /// <summary>The indent of a blank row that is due before the next row.</summary>
    string? _gap;

    int ProseWidth => Math.Max(width - _indent.Length, Math.Clamp(width, 1, MinProseWidth));

    public IReadOnlyList<MarkdownRow> Render(MarkdownDocument document)
    {
        AddBlocks(document, isSpaced: true);
        return _rows;
    }

    void AddBlocks(ContainerBlock container, bool isSpaced)
    {
        var start = _rows.Count;
        foreach (var block in container)
        {
            if (isSpaced && _rows.Count > start) _gap = _indent;
            Add(block);
        }
        _gap = null;
    }

    void Add(Block block)
    {
        switch (block)
        {
            case QuoteBlock quote: AddNested(quote, "▎ ", "▎ ", isSpaced: true); break;
            case ListBlock list: AddList(list); break;
            case Table table: AddTable(table); break;
            case ThematicBreakBlock: AddRule(ProseWidth, block.Line); break;
            case HtmlBlock html: AddLines(html, Palette.Dim, isCode: false); break;
            case CodeBlock code: AddLines(code, Style.None, isCode: true); break;
            case HeadingBlock heading: AddHeading(heading); break;
            case LeafBlock { Inline: { } text }: AddProse(RunsOf(text, Style.None, block.Line), ProseWidth); break;
            case ContainerBlock container: AddBlocks(container, isSpaced: true); break;
        }
    }

    void AddHeading(HeadingBlock heading)
    {
        var runs = RunsOf(heading.Inline, Heading, heading.Line);
        // The parser counts the lines of an underlined heading from the underline.
        var late = heading.IsSetext && runs.Count > 0 ? runs[^1].Line - heading.Line + 1 : 0;
        AddProse([.. runs.Select(run => run with { Line = run.Line - late })], ProseWidth);
    }

    void AddNested(ContainerBlock container, string lead, string indent, bool isSpaced)
    {
        var outer = _indent;
        _lead = (_lead ?? outer) + lead;
        _indent += indent;
        AddBlocks(container, isSpaced);
        if (_lead is not null) AddRow("", [], container.Line);
        _indent = outer;
    }

    void AddList(ListBlock list)
    {
        var first = ((ListItemBlock)list[0]).Order;
        var width = list.IsOrdered ? $"{first + list.Count - 1}.".Length : 1;
        for (var i = 0; i < list.Count; i++)
        {
            if (i > 0 && list.IsLoose) _gap = _indent;
            var marker = list.IsOrdered ? $"{first + i}{list.OrderedDelimiter}" : "◦";
            AddNested((ListItemBlock)list[i], marker.PadLeft(width) + " ", new(' ', width + 1), list.IsLoose);
        }
    }

    void AddTable(Table table)
    {
        var rows = table.OfType<TableRow>().Select(row => (Row: row, Cells: row.OfType<TableCell>().Select(cell => RunsOfCell(row, cell)).ToList())).ToList();
        var widths = Enumerable.Range(0, rows.Max(row => row.Cells.Count)).Select(column => rows.Max(row => column < row.Cells.Count ? WidthOf(row.Cells[column]) : 0)).ToList();
        foreach (var (row, cells) in rows)
        {
            var runs = new List<Run>();
            foreach (var (column, cell) in cells.Index())
            {
                var free = widths[column] - WidthOf(cell);
                var left = table.ColumnDefinitions.ElementAtOrDefault(column)?.Alignment switch { TableColumnAlign.Right => free, TableColumnAlign.Center => free / 2, _ => 0 };
                if (column > 0) runs.Add(new(" │ ", Palette.Dim, row.Line));
                runs.AddRange([new(new(' ', left), Style.None, row.Line), .. cell, new(new(' ', free - left), Style.None, row.Line)]);
            }
            AddProse(runs, int.MaxValue);
            if (row.IsHeader) AddRule(widths.Sum() + 3 * (widths.Count - 1), row.Line);
        }

        static List<Run> RunsOfCell(TableRow row, TableCell cell) => [.. cell.OfType<LeafBlock>().SelectMany(text => RunsOf(text.Inline, row.IsHeader ? Heading : Style.None, row.Line))];
        static int WidthOf(List<Run> cell) => CellText.Width(string.Concat(cell.Select(run => run.Text)), 4);
    }

    void AddRule(int cells, int line) => AddRow(new('─', cells), [new(0, cells, Palette.Dim)], line);

    void AddLines(LeafBlock block, Style style, bool isCode)
    {
        foreach (var line in block.Lines.Lines.AsSpan(0, block.Lines.Count))
        {
            var text = line.Slice.ToString();
            AddRow(text, style == Style.None || text.Length == 0 ? [] : [new(0, text.Length, style)], line.Line, isCode);
        }
    }

    void AddProse(List<Run> runs, int cells)
    {
        if (runs.Count == 0) return;
        var text = string.Concat(runs.Select(run => run.Text));
        var (first, from) = (0, 0);
        foreach (var (start, end) in TextWrap.Rows(text, cells))
        {
            while (first < runs.Count - 1 && from + runs[first].Text.Length <= start) from += runs[first++].Text.Length;
            var spans = new List<StyledSpan>();
            for (var (i, at) = (first, from); i < runs.Count && at < end; at += runs[i++].Text.Length)
                if (runs[i].Style != Style.None) spans.Add(new(Math.Max(at, start) - start, Math.Min(at + runs[i].Text.Length, end) - start, runs[i].Style));
            AddRow(text[start..end], spans, runs[first].Line);
        }
    }

    void AddRow(string text, IEnumerable<StyledSpan> spans, int line, bool isCode = false)
    {
        if (_gap is { } gap) Append(gap, "", [], _rows[^1].Source, false);
        Append(_lead ?? _indent, text, spans, line, isCode);
        (_gap, _lead) = (null, null);
    }

    void Append(string prefix, string text, IEnumerable<StyledSpan> spans, int line, bool isCode)
    {
        if (text.Length == 0) prefix = prefix.TrimEnd();
        if (prefix.Length > 0) spans = [new(0, prefix.Length, Palette.Dim), .. spans.Select(s => s with { Start = s.Start + prefix.Length, End = s.End + prefix.Length })];
        _rows.Add(new(prefix + text, [.. spans], line, isCode));
    }

    /// <param name="line">Where the text starts. The parser leaves the line of some parts at 0.</param>
    static List<Run> RunsOf(ContainerInline? content, Style style, int line)
    {
        var runs = new List<Run>();
        Run? softBreak = null;
        if (content is not null) AddAll(content, style);
        if (runs is [.., { Text: "\n" }]) runs.RemoveAt(runs.Count - 1);
        return runs;

        void AddAll(ContainerInline container, Style style)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            foreach (var inline in container) Add(inline, style);
        }

        void Add(Inline inline, Style style)
        {
            line = Math.Max(line, inline.Line);
            switch (inline)
            {
                case LiteralInline literal: Say(literal.Content.ToString(), style); break;
                case HtmlEntityInline entity: Say(entity.Transcoded.ToString(), style); break;
                case CodeInline code: Say(code.Content, style | Code); break;
                case HtmlInline html: Say(html.Tag, style | Palette.Dim); break;
                case AutolinkInline link: Say(link.Url, style | Link); break;
                case TaskList task: Say(task.Checked ? "☑" : "☐", style); break;
                case LineBreakInline { IsHard: true }: runs.Add(new("\n", style, line)); break;
                case LineBreakInline: softBreak = new(" ", style, line); break;
                case LinkInline link: AddLink(link, style); break;
                case EmphasisInline { DelimiterChar: '~' } struck: AddAll(struck, style | TextStyle.Strikethrough); break;
                case EmphasisInline emphasis: AddAll(emphasis, style | (emphasis.DelimiterCount == 2 ? TextStyle.Bold : TextStyle.Italic)); break;
                // A bracket or a pipe that belongs to nothing holds the text that follows it.
                case DelimiterInline delimiter: Say(delimiter.ToLiteral(), style); AddAll(delimiter, style); break;
                case ContainerInline container: AddAll(container, style); break;
            }
        }

        void AddLink(LinkInline link, Style style)
        {
            var start = runs.Count;
            AddAll(link, link.IsImage ? style : style | Link);
            var url = link.Url ?? "";
            var text = string.Concat(runs.Skip(start).Select(run => run.Text)).Trim();
            if (text.Length == 0) Say(url, style | Link);
            else if (text != url && !link.IsAutoLink) Say($" ({url})", style | Palette.Dim);
        }

        // A row must stay one line, but entities and tags can hold line breaks.
        void Say(string text, Style style)
        {
            if (text.Length == 0) return;
            if (softBreak is { } space && !(runs.Count > 0 && TextWrap.IsJapanese(runs[^1].Text[^1]) && TextWrap.IsJapanese(text[0]))) runs.Add(space);
            softBreak = null;
            runs.Add(new(text.Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' '), style, line));
        }
    }
}
