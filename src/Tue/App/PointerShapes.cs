using System.Runtime.CompilerServices;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Input;

namespace Tue.App;

interface IHasPointerShape
{
    /// <summary>The name of a CSS cursor for this cell, or null to leave it to what lies around.</summary>
    string? ShapeAt(int x, int y);

    /// <summary>The cursor over the whole window while the user drags a part of this.</summary>
    string? DragShape => null;
}

/// <summary>Tells the terminal with OSC 22 which mouse pointer to show over its content. Terminals that do not know this ignore it.</summary>
sealed class PointerShapes
{
    const string Default = "default";
    /// <summary>The empty name brings back the pointer of the terminal. Ghostty ignores it up to 1.3.1, but does the same by itself when the mouse reports end.</summary>
    const string Own = "";

    readonly TerminalApp _app;
    readonly Func<bool> _isOn;
    (int X, int Y)? _at;
    Visual? _holder;
    string _shape = Own;
    bool _isDue;

    public PointerShapes(TerminalApp app, Func<bool> isOn)
    {
        (_app, _isOn) = (app, isOn);
        app.Root.PointerMoved((_, e) => Follow(e)).PointerPressed((_, e) => Follow(e)).PointerReleased((_, e) => Follow(e));
    }

    void Follow(PointerEventArgs e)
    {
        // The framework sends every move to the pressed visual until the release, and a terminal can lose that report.
        (_at, _holder) = ((e.UiX, e.UiY), e.RawEvent.Kind == TerminalMouseKind.Drag ? e.OriginalSource as Visual : null);
        LookSoon();
    }

    /// <summary>Every frame asks too, because some visuals learn only while they draw where their parts lie.</summary>
    public void LookSoon()
    {
        if (_isDue) return;
        _isDue = true;
        _app.Post(Look);
    }

    void Look()
    {
        _isDue = false;
        if (_isOn() && _at is var (x, y)) Show(!_app.Root.IsHovered ? Default : DragShapeOf(_holder) ?? ShapeAt(_holder ?? GetInputRoot(_app).HitTest(x, y), x, y));
        else if (_shape != Own) Show(Default);
    }

    public void Reset() => Show(Own);

    void Show(string shape)
    {
        if (shape == _shape) return;
        _shape = shape;
        _app.Terminal.WriteAtomic((TextWriter writer) => writer.Write($"\e]22;{shape}\e\\"));
    }

    static string? DragShapeOf(Visual? visual)
    {
        for (; visual is not null; visual = visual.Parent)
            if (visual is IHasPointerShape { DragShape: { } shape }) return shape;
        return null;
    }

    static string ShapeAt(Visual? visual, int x, int y)
    {
        for (; visual is not null; visual = visual.Parent)
            switch (visual)
            {
                case IHasPointerShape shaped when shaped.ShapeAt(x, y) is { } shape: return shape;
                case TextBlock { Parent: not Button }: return "text";
                case Chip or Button: return "pointer";
                case Dialog dialog when y == dialog.Bounds.Y && x > dialog.Bounds.X && x < dialog.Bounds.Right - 1: return "move";
            }
        return Default;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "GetInputRoot")]
    extern static Visual GetInputRoot(TerminalApp app);
}
