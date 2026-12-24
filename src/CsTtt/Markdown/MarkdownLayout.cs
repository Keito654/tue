using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsTtt.App;
using CsTtt.Editing;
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
    static readonly SearchValues<char> LineOrTab = SearchValues.Create("\n\r\t");

    readonly List<MarkdownRow> _rows = [];
    readonly StringBuilder _text = new(256);
    readonly List<StyledSpan> _spans = [];
    string _indent = "";
    /// <summary>What the next row starts with instead of the indent, such as the bullet of a list item.</summary>
    string? _lead;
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
        var rows = new List<(TableRow Row, List<(List<Run> Runs, int Width)> Cells)>();
        var colCount = 0;
        foreach (var block in table)
        {
            if (block is not TableRow row) continue;
            var cells = new List<(List<Run>, int)>();
            foreach (var cellBlock in row)
            {
                if (cellBlock is not TableCell cell) continue;
                var cellRuns = RunsOfCell(row, cell);
                cells.Add((cellRuns, WidthOf(cellRuns)));
            }
            if (cells.Count > colCount) colCount = cells.Count;
            rows.Add((row, cells));
        }
        if (colCount == 0) return;
        var widths = new int[colCount];
        foreach (var (_, cells) in rows)
            for (var c = 0; c < cells.Count; c++)
                if (cells[c].Width > widths[c]) widths[c] = cells[c].Width;
        var ruleWidth = 3 * (colCount - 1);
        for (var c = 0; c < colCount; c++) ruleWidth += widths[c];
        foreach (var (row, cells) in rows)
        {
            var runs = new List<Run>(cells.Count * 3);
            for (var column = 0; column < cells.Count; column++)
            {
                var (cell, cellWidth) = cells[column];
                var free = widths[column] - cellWidth;
                var alignment = column < table.ColumnDefinitions.Count ? table.ColumnDefinitions[column]?.Alignment : null;
                var left = alignment switch { TableColumnAlign.Right => free, TableColumnAlign.Center => free / 2, _ => 0 };
                if (column > 0) runs.Add(new(" │ ", Palette.Dim, row.Line));
                if (left > 0) runs.Add(new(new(' ', left), Style.None, row.Line));
                runs.AddRange(cell);
                if (free - left > 0) runs.Add(new(new(' ', free - left), Style.None, row.Line));
            }
            AddProse(runs, int.MaxValue);
            if (row.IsHeader) AddRule(ruleWidth, row.Line);
        }

        static List<Run> RunsOfCell(TableRow row, TableCell cell)
        {
            var style = row.IsHeader ? Heading : Style.None;
            var result = new List<Run>();
            foreach (var b in cell)
                if (b is LeafBlock leaf && leaf.Inline is not null) result.AddRange(RunsOf(leaf.Inline, style, row.Line));
            return result;
        }
        static int WidthOf(List<Run> cell)
        {
            var total = 0;
            for (var i = 0; i < cell.Count; i++) total += CellText.Width(cell[i].Text, 4);
            return total;
        }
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
        string text;
        if (runs.Count == 1) text = runs[0].Text;
        else
        {
            _text.Clear();
            for (var i = 0; i < runs.Count; i++) _text.Append(runs[i].Text);
            text = _text.ToString();
        }
        var (first, from) = (0, 0);
        foreach (var (start, end) in TextWrap.Rows(text, cells))
        {
            while (first < runs.Count - 1 && from + runs[first].Text.Length <= start) from += runs[first++].Text.Length;
            _spans.Clear();
            for (var (i, at) = (first, from); i < runs.Count && at < end; at += runs[i++].Text.Length)
                if (runs[i].Style != Style.None) _spans.Add(new(Math.Max(at, start) - start, Math.Min(at + runs[i].Text.Length, end) - start, runs[i].Style));
            AddRow(start == 0 && end == text.Length ? text : text[start..end], _spans, runs[first].Line);
        }
    }

    void AddRow(string text, IReadOnlyList<StyledSpan> spans, int line, bool isCode = false)
    {
        if (_gap is { } gap) Append(gap, "", [], _rows[^1].Source, false);
        Append(_lead ?? _indent, text, spans, line, isCode);
        (_gap, _lead) = (null, null);
    }

    void Append(string prefix, string text, IReadOnlyList<StyledSpan> spans, int line, bool isCode)
    {
        if (text.Length == 0) prefix = prefix.TrimEnd();
        StyledSpan[] resultSpans;
        if (prefix.Length > 0)
        {
            resultSpans = new StyledSpan[spans.Count + 1];
            resultSpans[0] = new(0, prefix.Length, Palette.Dim);
            for (var i = 0; i < spans.Count; i++)
            {
                var s = spans[i];
                resultSpans[i + 1] = new(s.Start + prefix.Length, s.End + prefix.Length, s.Style);
            }
        }
        else if (spans.Count == 0) resultSpans = [];
        else
        {
            resultSpans = new StyledSpan[spans.Count];
            for (var i = 0; i < spans.Count; i++) resultSpans[i] = spans[i];
        }
        _rows.Add(new(prefix.Length == 0 ? text : prefix + text, resultSpans, line, isCode));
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
            if (text.AsSpan().ContainsAny(LineOrTab)) text = text.Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ');
            runs.Add(new(text, style, line));
        }
    }
}
