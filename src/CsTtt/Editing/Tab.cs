using CsTtt.App;
using XenoAtom.Terminal.UI;

namespace CsTtt.Editing;

abstract class Tab
{
    public abstract string Title { get; }
    public abstract Visual View { get; }
    public abstract string Key { get; }
    public virtual bool IsDirty => false;
    public bool IsPreview { get; set; }
    public virtual EditorView? Editor => null;
    public virtual Document? Document => Editor?.Document;
    public virtual Visual FocusTarget => Editor ?? View;
    public virtual IReadOnlyList<Visual> Panes => [FocusTarget];
    public virtual void OnClosed() { }
    public virtual Tab? Duplicate() => null;

    public event Action? Changed;
    protected void RaiseChanged() => Changed?.Invoke();
}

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
