namespace Tue.Text;

public readonly record struct BlockComment(string Open, string Close);

/// <summary>The comment tokens of a file type, or null for a kind of comment it does not have.</summary>
public sealed record CommentSyntax(string? Line, BlockComment? Block)
{
    static readonly BlockComment Slashes = new("/*", "*/"), Tags = new("<!--", "-->"), Parentheses = new("(*", "*)");

    public static CommentSyntax Of(string? path) => Path.GetFileName(path) switch
    {
        null => new(null, null),
        "Dockerfile" or "Makefile" or ".gitignore" or ".editorconfig" or ".env" => new("#", null),
        var name => Path.GetExtension(name).ToLowerInvariant() switch
        {
            "" or ".txt" => new(null, null),
            ".html" or ".htm" or ".xhtml" or ".xml" or ".xsd" or ".xsl" or ".xslt" or ".svg" or ".xaml" or ".axaml" or ".csproj" or ".fsproj" or ".vbproj" or ".vcxproj"
                or ".proj" or ".props" or ".targets" or ".slnx" or ".nuspec" or ".resx" or ".plist" or ".config" or ".runsettings"
                or ".md" or ".markdown" or ".razor" or ".cshtml" or ".vue" => new(null, Tags),
            ".css" => new(null, Slashes),
            ".sh" or ".bash" or ".zsh" or ".fish" or ".yml" or ".yaml" or ".toml" or ".pl" or ".r" or ".mk" or ".conf" or ".tf" or ".nix" or ".ex" or ".exs" or ".sln" => new("#", null),
            ".py" => new("#", new("\"\"\"", "\"\"\"")),
            ".rb" => new("#", new("=begin", "=end")),
            ".ps1" or ".psm1" => new("#", new("<#", "#>")),
            ".sql" => new("--", Slashes),
            ".lua" => new("--", new("--[[", "]]")),
            ".hs" or ".elm" or ".ada" => new("--", null),
            ".vb" or ".vbs" => new("'", null),
            ".ini" or ".asm" or ".clj" or ".lisp" or ".el" => new(";", null),
            ".tex" or ".erl" or ".m" => new("%", null),
            ".bat" or ".cmd" => new("REM", null),
            ".fs" or ".fsx" or ".fsi" or ".fsscript" or ".pas" or ".pp" => new("//", Parentheses),
            ".adoc" => new("//", new("////", "////")),
            _ => new("//", Slashes),
        },
    };
}

/// <summary>Edits with block comments that follow the rules of VS Code. Each is one undo step and returns the new selections.</summary>
public static class BlockCommentEdits
{
    /// <summary>Puts each selection in a comment, or removes the comment it is in.</summary>
    public static Selections Toggle(TextBuffer buffer, Selections selections, BlockComment tokens)
    {
        var comments = selections.Select(selection => CommentOf(buffer, selection.Span, tokens)).ToArray();
        return buffer.EditEach(selections, (selection, i) =>
        {
            var isDone = i > 0 && comments[i] is not null && comments[i] == comments[i - 1];
            if (isDone) return selection;
            return CommentOf(buffer, selection.Span, tokens) is { } found ? Remove(buffer, selection, tokens, found) : Add(buffer, selection, tokens, selection.Span);
        });
    }

    static TextSpan? CommentOf(TextBuffer buffer, TextSpan span, BlockComment tokens)
    {
        var (start, end) = span;
        var (open, close) = tokens;
        return open == close
            ? Around(buffer, span, tokens)
            : Pair(buffer, tokens, start with { Column = LastIndexOf(buffer[start.Line], open, start.Column + open.Length) }, end with { Column = IndexOf(buffer[end.Line], close, end.Column - close.Length) });
    }

    /// <summary>The comment around a span when both tokens are the same. VS Code cannot remove such a comment, because it takes the closing token for the opening one.</summary>
    static TextSpan? Around(TextBuffer buffer, TextSpan span, BlockComment tokens)
    {
        var (start, end) = span;
        var (first, last) = (buffer[start.Line], buffer[end.Line]);
        var token = tokens.Open;
        var (before, after) = (LastIndexOf(first, token, start.Column - token.Length), IndexOf(last, token, end.Column));
        TextSpan? outside = before >= 0 && after >= 0 ? new(start with { Column = before }, end with { Column = after + token.Length }) : null;
        var selected = Pair(buffer, tokens, start with { Column = LastIndexOf(first, token, start.Column) }, end with { Column = IndexOf(last, token, end.Column - token.Length) });
        return OneComment(outside) ?? OneComment(selected);

        // With an odd number of tokens on both sides, the two tokens belong to the comments before and after the span.
        TextSpan? OneComment(TextSpan? found) => found is var (from, to) && HasOddCount(first.AsSpan(0, from.Column)) && HasOddCount(last.AsSpan(to.Column)) ? null : found;
        bool HasOddCount(ReadOnlySpan<char> text) => text.Count(token) % 2 == 1;
    }

    /// <summary>Puts the lines that each selection touches in one comment, or removes a comment there. For file types without line comments.</summary>
    public static Selections CommentLines(TextBuffer buffer, Selections selections, BlockComment tokens, CommentChange change)
        => buffer.EditEach(selections, (selection, i) => i > 0 && selections[i].Lines.First <= selections[i - 1].Lines.Last ? selection : CommentLines(buffer, selection, tokens, change));

    static Selection CommentLines(TextBuffer buffer, Selection selection, BlockComment tokens, CommentChange change)
    {
        var (first, last) = selection.Lines;
        var (start, end) = selection.Span;
        if (end.Line > last) end = new(last, buffer[last].Length);
        var indent = Indentation.Leading(buffer[first]).Length;

        var open = new Position(first, LastIndexOf(buffer[first], tokens.Open, Math.Max(indent, start.Column) + tokens.Close.Length));
        var close = new Position(last, IndexOf(buffer[last], tokens.Close, end.Column - tokens.Open.Length));
        if (open.Column >= 0 && close.Column < 0) close = CloseAfter(open);
        else if (open.Column < 0 && close.Column >= 0) open = new(last, LastIndexOf(buffer[last], tokens.Open, close.Column));
        var comment = Pair(buffer, tokens, open, close);
        if (comment is null && start == end)
        {
            open = new(first, IndexOf(buffer[first], tokens.Open, 0));
            comment = Pair(buffer, tokens, open, CloseAfter(open));
        }

        if (comment is null ? change == CommentChange.Remove : change == CommentChange.Add) return selection;
        if (comment is { } found) return Remove(buffer, selection, tokens, found);
        var isBlank = indent == buffer[first].Length;
        return Add(buffer, selection, tokens, new(new(first, isBlank && start != end ? 0 : indent), new(last, buffer[last].Length)));

        Position CloseAfter(Position at) => at with { Column = IndexOf(buffer[at.Line], tokens.Close, at.Column + tokens.Open.Length) };
    }

    /// <summary>The comment from one token to the other, or null when they are not the two ends of one comment.</summary>
    static TextSpan? Pair(TextBuffer buffer, BlockComment tokens, Position open, Position close)
    {
        if (open.Column < 0 || close.Column < 0) return null;
        var inside = open with { Column = open.Column + tokens.Open.Length };
        var isOverlap = close >= open && close < inside;
        if (isOverlap) close = close with { Column = IndexOf(buffer[close.Line], tokens.Close, inside.Column) };
        if (close < inside) return null;
        var between = open.Line == close.Line
            ? buffer[open.Line][inside.Column..close.Column]
            : buffer[open.Line][inside.Column..] + "\n" + buffer[close.Line][..close.Column];
        return between.Contains(tokens.Close, StringComparison.Ordinal) ? null : new(open, close with { Column = close.Column + tokens.Close.Length });
    }

    static Selection Add(TextBuffer buffer, Selection selection, BlockComment tokens, TextSpan span)
    {
        var (start, end) = span;
        buffer.Replace(TextSpan.At(end), " " + tokens.Close);
        buffer.Replace(TextSpan.At(start), tokens.Open + " ");
        Position Moved(Position p) => p.Line == start.Line && p >= start ? p with { Column = p.Column + tokens.Open.Length + 1 } : p;
        return new(Moved(selection.Anchor), Moved(selection.Caret));
    }

    static Selection Remove(TextBuffer buffer, Selection selection, BlockComment tokens, TextSpan comment)
    {
        var (start, end) = comment;
        var textStart = start with { Column = start.Column + tokens.Open.Length };
        var textEnd = end with { Column = end.Column - tokens.Close.Length };
        if (textStart < textEnd && buffer[start.Line].AsSpan(textStart.Column) is [' ', ..]) textStart = textStart with { Column = textStart.Column + 1 };
        if (textStart < textEnd && buffer[end.Line].AsSpan(0, textEnd.Column) is [.., ' ']) textEnd = textEnd with { Column = textEnd.Column - 1 };
        buffer.Replace(new(textEnd, end), "");
        buffer.Replace(new(start, textStart), "");
        Position Moved(Position p) => new TextChange(new(start, textStart), start).Map(new TextChange(new(textEnd, end), textEnd).Map(p));
        return new(Moved(selection.Anchor), Moved(selection.Caret));
    }

    static int IndexOf(string text, string token, int from) => text.IndexOf(token, Math.Clamp(from, 0, text.Length), StringComparison.Ordinal);

    /// <summary>The last place at or before <paramref name="from"/> where the token starts.</summary>
    static int LastIndexOf(string text, string token, int from) => text.AsSpan(0, Math.Min(text.Length, from + token.Length)).LastIndexOf(token);
}
