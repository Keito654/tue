using CsTtt.App;
using XenoAtom.Terminal.UI;

namespace CsTtt.Editing;

/// <summary>Anything that can sit in an editor group: a file, a diff, a merge, a terminal.</summary>
abstract class Tab
{
    public abstract string Title { get; }
    public abstract Visual View { get; }
    /// <summary>Two tabs with the same key show the same thing, so opening it again selects the existing tab.</summary>
    public abstract string Key { get; }
    public virtual bool IsDirty => false;
    /// <summary>A preview tab is replaced by the next file that is opened.</summary>
    public bool IsPreview { get; set; }
    /// <summary>The editor that commands such as undo, find and go to line act on.</summary>
    public virtual EditorView? Editor => null;
    /// <summary>The file that Ctrl+S saves.</summary>
    public virtual Document? Document => Editor?.Document;
    public virtual Visual FocusTarget => Editor ?? View;
    /// <summary>The views that F6 visits one after the other.</summary>
    public virtual IReadOnlyList<Visual> Panes => [FocusTarget];
    /// <summary>Releases what the tab holds, such as a process or event handlers.</summary>
    public virtual void OnClosed() { }
    /// <summary>A second view of the same thing for a split, or null when it cannot be shown twice.</summary>
    public virtual Tab? Duplicate() => null;

    /// <summary>Raised when title, dirty state or active editor changed.</summary>
    public event Action? Changed;
    protected void RaiseChanged() => Changed?.Invoke();
}

/// <summary>One view of a text file.</summary>
sealed class FileTab : Tab
{
    readonly EditorView _view;

    public FileTab(Document document, Func<Settings.EditorSettings> settings)
    {
        _view = new EditorView(document, settings);
        document.Changed += RaiseChanged;
    }

    public override string Title => _view.Document.Title;
    public override Visual View => _view;
    public override string Key => KeyOf(_view.Document.Path ?? _view.Document.Title);
    public override bool IsDirty => _view.Document.IsDirty;
    public override EditorView Editor => _view;
    public static string KeyOf(string path) => "file:" + path;

    public override Tab Duplicate()
    {
        var copy = new FileTab(_view.Document, _view.Settings);
        copy._view.GoTo(_view.Caret);
        return copy;
    }

    public override void OnClosed()
    {
        _view.Document.Changed -= RaiseChanged;
        _view.Detach();
    }
}
