using CsTtt.App;
using CsTtt.Editing;
using CsTtt.Git;
using CsTtt.Text;
using XenoAtom.Terminal.UI;

namespace CsTtt.SourceControl;

/// <summary>What a commit changed, as read-only text.</summary>
sealed class PatchTab : Tab
{
    readonly EditorView _view;

    PatchTab(string key, Document document, Func<Settings.EditorSettings> settings)
    {
        Key = key;
        _view = new EditorView(document, settings) { Decorations = new PatchColors(document.Buffer) };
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

    /// <summary>Tints added and removed lines like the diff views do.</summary>
    sealed class PatchColors : EditorDecorations
    {
        readonly Color?[] _backgrounds;

        public PatchColors(TextBuffer patch)
        {
            _backgrounds = new Color?[patch.LineCount];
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
    }
}
