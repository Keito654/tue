using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;

namespace Tue.App;

interface IHasPointerShape
{
    /// <summary>The name of a CSS cursor for this cell, or null to leave it to what lies around.</summary>
    string? ShapeAt(int x, int y);
}

/// <summary>Tells the terminal with OSC 22 which mouse pointer to show over its content. Terminals that do not know this ignore it.</summary>
sealed class PointerShapes : ContentVisual
{
    const string Default = "default";

    readonly Func<bool> _isOn;
    string _shape = Default;

    public PointerShapes(Visual content, Func<bool> isOn)
    {
        (Content, _isOn) = (content, isOn);
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        AddHandler(PointerMovedEvent, (_, e) => Show(_isOn() ? ShapeAt(e.RawEvent.Kind == TerminalMouseKind.Move ? content.HitTest(e.UiX, e.UiY) : e.OriginalSource as Visual, e.UiX, e.UiY) : Default), handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, e) => { if (_isOn()) Show(ShapeAt(content.HitTest(e.UiX, e.UiY), e.UiX, e.UiY)); }, handledEventsToo: true);
    }

    public void Reset() => Show(Default);

    protected override void OnHoveredChanged(bool value)
    {
        if (!value) Reset();
    }

    void Show(string shape)
    {
        if (shape == _shape || App is not { } app) return;
        _shape = shape;
        app.Terminal.WriteAtomic((TextWriter writer) => writer.Write($"\e]22;{shape}\e\\"));
    }

    static string ShapeAt(Visual? visual, int x, int y)
    {
        for (; visual is not null; visual = visual.Parent)
            switch (visual)
            {
                case IHasPointerShape shaped when shaped.ShapeAt(x, y) is { } shape: return shape;
                case EditorView or InputBox: return "text";
                case Chip or Button: return "pointer";
            }
        return Default;
    }
}
