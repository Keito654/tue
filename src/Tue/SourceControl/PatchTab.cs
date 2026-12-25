using Tue.App;
using Tue.Editing;
using Tue.Git;
using Tue.Text;
using XenoAtom.Terminal.UI;

namespace Tue.SourceControl;

sealed class PatchTab : Tab
{
    readonly EditorView _view;

    PatchTab(string key, Document document, Func<Settings.EditorSettings> settings)
    {
        Key = key;
        _view = new EditorView(document, settings) { Decorations = new PatchColors(document.Buffer, settings) };
        document.Changed += RaiseChanged;
    }

    public static PatchTab Create(Workbench workbench, Commit commit, Change? file, string patch)
    {
        var title = file is null ? commit.ShortId : $"{Path.GetFileName(file.Path)} @ {commit.ShortId}";
        var document = Document.FromText(title, title + ".diff", TextBuffer.SplitLines(patch.TrimEnd('\n')), workbench.Settings, workbench.Post);
        return new($"patch:{commit.Id}:{file?.Path}", document, () => workbench.Settings.Editor) { IsPreview = true };
    }

    public override string Title => _view.Document.Title;
    public override Visual View => _view;
    public override string Key { get; }
    public override EditorView Editor => _view;
    public override Tab Duplicate() => new PatchTab(Key, _view.Document, _view.Settings);

    public override void OnClosed()
    {
        _view.Document.Changed -= RaiseChanged;
        _view.Detach();
    }

    sealed class PatchColors : EditorDecorations
    {
        readonly Tone?[] _backgrounds;
        readonly Func<Settings.EditorSettings> _settings;

        public PatchColors(TextBuffer patch, Func<Settings.EditorSettings> settings)
        {
            _settings = settings;
            _backgrounds = new Tone?[patch.LineCount];
            // "---" is a file name above the first "@@" of a file, and a removed line below it.
            var inHunk = false;
            for (var i = 0; i < patch.LineCount; i++)
            {
                if (patch[i].StartsWith("@@", StringComparison.Ordinal)) inHunk = true;
                else if (patch[i].StartsWith("diff ", StringComparison.Ordinal)) inHunk = false;
                else if (inHunk) _backgrounds[i] = patch[i] switch { ['+', ..] => Palette.AddedLine, ['-', ..] => Palette.RemovedLine, _ => null };
            }
        }

        public override Color? LineBackground(int line) => _backgrounds[line];

        public override ReadOnlySpan<StyledSpan> Styles(Document document, int line)
            => _backgrounds[line] is { } back && _settings().DiffHighContrast ? DiffView.HighContrast(back == Palette.AddedLine ? Palette.AddedMark : Palette.RemovedMark) : base.Styles(document, line);
    }
}
