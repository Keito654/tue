using Tue.App;
using Tue.Editing;
using Tue.Git;
using Tue.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.SourceControl;

sealed class PatchTab : Tab
{
    readonly EditorView _view;

    PatchTab(string key, Document document, EditorDecorations look, Func<Settings.EditorSettings> settings)
    {
        Key = key;
        _view = new EditorView(document, settings) { Decorations = look };
        document.Changed += RaiseChanged;
    }

    /// <summary>A whole commit has its message above the patch, as in ttt.</summary>
    public static PatchTab Create(Workbench workbench, Commit commit, Change? file, string message, string patch)
    {
        var (title, lines) = (file is null ? $"コミット {commit.ShortId}" : $"{Path.GetFileName(file.Path)} @ {commit.ShortId}", TextBuffer.SplitLines(patch));
        var counts = new PatchCounts(lines);
        string[] heading = file is not null ? [] :
        [
            "コミットメッセージ", $"{commit.Author} が {commit.Time.ToLocalTime():yyyy-MM-dd HH:mm} に作成", "", counts.Text, "",
            .. TextBuffer.SplitLines(message.Length > 0 ? message : "(メッセージなし)"), "",
        ];
        var document = Document.FromText(title, title + ".diff", [.. heading, .. lines], workbench.Settings, workbench.Post);
        Func<Settings.EditorSettings> settings = () => workbench.Settings.Editor;
        return new($"patch:{commit.Id}:{file?.Path}", document, new PatchColors(heading.Length, counts, settings), settings) { IsPreview = true };
    }

    public override string Title => _view.Document.Title;
    public override Visual View => _view;
    public override string Key { get; }
    public override EditorView Editor => _view;
    public override Tab Duplicate() => new PatchTab(Key, _view.Document, _view.Decorations!, _view.Settings);

    public override void OnClosed()
    {
        _view.Document.Changed -= RaiseChanged;
        _view.Detach();
    }

    /// <summary>Which lines of a patch were added and removed, and how many files it has.</summary>
    sealed class PatchCounts
    {
        public PatchCounts(IReadOnlyList<string> patch)
        {
            Signs = new char[patch.Count];
            // "---" is a file name above the first "@@" of a file, and a removed line below it.
            var inHunk = false;
            for (var i = 0; i < patch.Count; i++)
            {
                if (patch[i].StartsWith("@@", StringComparison.Ordinal)) inHunk = true;
                else if (patch[i].StartsWith("diff ", StringComparison.Ordinal)) (inHunk, Files) = (false, Files + 1);
                else if (inHunk && patch[i] is [('+' or '-') and var sign, ..]) Signs[i] = sign;
            }
        }

        public char[] Signs { get; }
        public int Files { get; }
        public string Added => $"+{Signs.Count(sign => sign == '+')}";
        public string Removed => $"−{Signs.Count(sign => sign == '-')}";
        public string Text => Files == 0 ? "変わったファイルはありません" : $"{Files} 個のファイル · {Added} {Removed}";
    }

    sealed class PatchColors(int headingLines, PatchCounts counts, Func<Settings.EditorSettings> settings) : EditorDecorations
    {
        const int CountsLine = 3;

        Tone? BackgroundOf(int line) => line < headingLines ? null : counts.Signs[line - headingLines] switch { '+' => Palette.AddedLine, '-' => Palette.RemovedLine, _ => null };

        public override Color? LineBackground(int line) => BackgroundOf(line);

        public override ReadOnlySpan<StyledSpan> Styles(Document document, int line)
        {
            if (line < headingLines) return HeadingStyles(line, document.Buffer[line]);
            return BackgroundOf(line) is { } back && settings().DiffHighContrast ? DiffView.HighContrast(back == Palette.AddedLine ? Palette.AddedMark : Palette.RemovedMark) : base.Styles(document, line);
        }

        ReadOnlySpan<StyledSpan> HeadingStyles(int line, string text)
        {
            var added = text.Length - counts.Removed.Length - 1 - counts.Added.Length;
            return line switch
            {
                0 => (StyledSpan[])[new(0, text.Length, Style.None | TextStyle.Bold)],
                1 => (StyledSpan[])[new(0, text.Length, Palette.Dim)],
                CountsLine when counts.Files == 0 => (StyledSpan[])[new(0, text.Length, Palette.Dim)],
                CountsLine => (StyledSpan[])
                [
                    new(0, added, Palette.Dim),
                    new(added, text.Length - counts.Removed.Length, Style.None.WithForeground(Palette.AddedMark)),
                    new(text.Length - counts.Removed.Length, text.Length, Style.None.WithForeground(Palette.RemovedMark)),
                ],
                _ => [],
            };
        }
    }
}
