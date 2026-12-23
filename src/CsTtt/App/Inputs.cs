using CsTtt.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Text;

namespace CsTtt.App;

/// <summary>A one-line text field. Use this instead of <see cref="TextBox"/>, which loses some IME input.</summary>
sealed class InputBox : TextBox
{
    readonly TextGate _gate = new();
    string _known;

    public InputBox(string placeholder = "", string text = "")
    {
        Placeholder = placeholder;
        Text = _known = text;
        HorizontalAlignment = Align.Stretch;
        ((TextEditorBase)this).CaretIndex = text.Length;
    }

    public string Value => Text ?? "";

    /// <summary>Sees each key before the field does. Return true to use it up.</summary>
    public Func<KeyEventArgs, bool>? Intercept { get; set; }
    /// <summary>Raised after the user changed the text.</summary>
    public event Action? Edited;

    public void SetText(string text)
    {
        if (text == Value) return;
        Text = _known = text;
        CaretIndex = text.Length;
    }

    // The framework only exposes "select all" as this command.
    public void SelectAll() => Commands.First(c => c.Id == "TextEditor.SelectAll").Execute(this);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_gate.OnKey(e) is { } text) base.OnTextInput(new TextInputEventArgs { Text = text });
        else if (!e.Handled)
        {
            if (Intercept?.Invoke(e) == true) e.Handled = true;
            else base.OnKeyDown(e);
        }
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        if (TextGate.Accepts(e)) base.OnTextInput(e);
        e.Handled = true;
    }

    // Covers every way to change the text: typing, pasting, cutting and undo.
    protected override void OnDocumentChanged(TextDocumentChangedEventArgs e)
    {
        base.OnDocumentChanged(e);
        BindingManager.Current.RunAfterTracking(() =>
        {
            if (Value == _known) return;
            _known = Value;
            Edited?.Invoke();
        });
    }
}

/// <summary>One row: the first child takes all the room the others leave.</summary>
sealed class DockRow : Visual
{
    readonly Visual[] _children;

    public DockRow(Visual fill, params Visual[] end)
    {
        _children = [fill, .. end];
        HorizontalAlignment = Align.Stretch;
        foreach (var child in _children) AttachChild(child);
    }

    protected override int ChildrenCount => _children.Length;
    protected override Visual GetChild(int index) => _children[index];

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        foreach (var child in _children) child.Measure(constraints);
        return SizeHints.Flex(new Size(0, 1), new Size(0, 1), new Size(int.MaxValue, 1), 1, 0, 1, 0);
    }

    protected override void ArrangeCore(in Rectangle r)
    {
        base.ArrangeCore(r);
        var right = r.Right;
        for (var i = _children.Length - 1; i > 0; i--)
        {
            var width = Math.Min(_children[i].DesiredSize.Width, Math.Max(0, right - r.X));
            _children[i].Arrange(new Rectangle(right - width, r.Y, width, 1));
            right -= width;
        }
        _children[0].Arrange(new Rectangle(r.X, r.Y, Math.Max(0, right - r.X), 1));
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        for (var x = 0; x < Bounds.Width; x++) buffer.SetCell(Bounds.X + x, Bounds.Y, new System.Text.Rune(' '), Palette.PanelBase);
    }
}

/// <summary>A clickable word or symbol, one row high. Lit while <c>isOn</c> returns true.</summary>
sealed class Chip : Visual
{
    readonly Func<string> _text;
    readonly Action _click;
    readonly Func<bool>? _isOn;

    public Chip(Func<string> text, Action click, Func<bool>? isOn = null) => (_text, _click, _isOn) = (text, click, isOn);
    public Chip(string text, Action click, Func<bool>? isOn = null) : this(() => text, click, isOn) { }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Fixed(new Size(CellText.Width(_text(), 4) + 2, 1));

    protected override void RenderOverride(CellBuffer buffer)
    {
        var on = _isOn?.Invoke() == true;
        var style = Palette.PanelBase.WithForeground(on || IsHovered ? Palette.Accent : Palette.Muted);
        if (on || IsHovered) style = style.WithBackground(Palette.Border);
        buffer.WriteText(Bounds.X, Bounds.Y, $" {_text()} ", style);
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button != TerminalMouseButton.Left) return;
        e.Handled = true;
        _click();
    }
}
