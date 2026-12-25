using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Geometry;

namespace Tue.App;

sealed partial class Workbench
{
    const int DialogWidth = 50;
    const int WidestDialog = 74;

    static readonly (string Label, Action Run) Cancel = ("キャンセル(C)", () => { });

    /// <summary>Asks before something that may not be undone, so an Enter too many has to cancel it.</summary>
    /// <param name="choices">A label can end with the letter that chooses it, as in "保存(S)".</param>
    public void Choose(string message, params (string Label, Action Run)[] choices) => Ask(message, 0, [Cancel, .. choices]);

    /// <param name="closed">Runs when the question is gone, after what the choice does at once.</param>
    public void Choose(string message, (string Label, Action Run)[] choices, Action closed) => Ask(null, new VStack(Paragraphs(message), new Ending(() => Post(closed))), 0, [Cancel, .. choices]);

    public void Report(string title, string text) => Ask(title, Paragraphs(text, maxLines: 15), 0, ("閉じる(C)", () => { }));

    void Ask(string message, Index focused, params (string Label, Action Run)[] choices) => Ask(null, Paragraphs(message), focused, choices);

    void Ask(string? title, Visual body, Index focused, params (string Label, Action Run)[] choices)
    {
        Dialog dialog = null!;
        var buttons = ButtonsOf(choices, () => dialog);
        dialog = Show(title, body, new Gap(), RightOf(buttons));
        dialog.KeyDown((_, e) =>
        {
            if (e.Handled || e.Char is not { } typed || (e.Modifiers & (TerminalModifiers.Ctrl | TerminalModifiers.Meta)) != 0) return;
            if (Array.Find(choices, choice => choice.Label is [.., '(', var letter, ')'] && letter == char.ToUpperInvariant(typed)).Run is not { } run) return;
            e.Handled = true;
            TextGate.DropTextOf(typed);
            dialog.Close();
            run();
        });
        Focus(buttons[focused]);
    }

    public void Prompt(string title, string initial, Action<string> then)
    {
        Dialog dialog = null!;
        var input = new InputBox(text: initial) { HasPrompt = true };
        var buttons = ButtonsOf([("キャンセル", () => { }), ("OK", Accept)], () => dialog);
        input.Intercept = e =>
        {
            if (e.Key != TerminalKey.Enter) return false;
            dialog.Close();
            Accept();
            return true;
        };
        dialog = Show(title, input, new Gap(), RightOf(buttons));
        Focus(input);
        input.SelectAll();

        void Accept()
        {
            if (input.Value.Trim() is { Length: > 0 } answer) then(answer);
        }
    }

    Button[] ButtonsOf((string Label, Action Run)[] choices, Func<Dialog> dialog)
    {
        var buttons = choices.Select(choice => new Button(choice.Label).Click((_, _) =>
        {
            dialog().Close();
            choice.Run();
        })).ToArray();
        for (var i = 0; i < buttons.Length; i++)
        {
            var at = i;
            buttons[i].KeyDown((_, e) =>
            {
                if (e.Key is not (TerminalKey.Left or TerminalKey.Right)) return;
                Focus(buttons[(at + (e.Key == TerminalKey.Left ? buttons.Length - 1 : 1)) % buttons.Length]);
                e.Handled = true;
            });
        }
        return buttons;
    }

    static HStack RightOf(Button[] buttons) => new(buttons) { Spacing = 1, HorizontalAlignment = Align.End };

    /// <remarks>A TextBlock draws a line break as a space.</remarks>
    static VStack Paragraphs(string text, int maxLines = int.MaxValue)
        => new([.. text.ReplaceLineEndings("\n").Split('\n').TakeLast(maxLines).Select(line => new TextBlock(line.Length == 0 ? " " : CellText.Fit(line, 200)) { Wrap = true })]);

    /// <summary>A box near the top of the window with the title as its first row.</summary>
    Dialog Show(string? title, params Visual[] rows)
    {
        var widest = Math.Min(WidestDialog, View.Bounds.Width) - 4;
        var content = new VStack([.. title is null ? [] : (Visual[])[new Heading(title), new Gap()], .. rows]);
        content.Measure(new LayoutConstraints(0, widest, 0, View.Bounds.Height));
        return Show(content, new(1, 0, 1, 0), Math.Max(DialogWidth, content.DesiredSize.Width + 4));
    }

    /// <summary>Shows the content in the middle, two rows from the top.</summary>
    public Dialog Show(Visual content, Thickness padding, int width)
    {
        var dialog = new Dialog(content) { IsModal = true, IsResizable = false, Padding = padding, Top = 2, Width = Math.Min(width, View.Bounds.Width - 4) };
        dialog.KeyDown((_, e) =>
        {
            if (e.Key != TerminalKey.Escape) return;
            e.Handled = true;
            dialog.Close();
        });
        dialog.Show();
        return dialog;
    }
}

sealed class Gap : Visual
{
    protected override SizeHints MeasureCore(in LayoutConstraints constraints) => SizeHints.Fixed(new Size(0, 1));
}

/// <summary>Takes no room, and tells when what it is in was closed in any way.</summary>
sealed class Ending(Action closed) : Visual
{
    protected override SizeHints MeasureCore(in LayoutConstraints constraints) => SizeHints.Fixed(Size.Zero);
    protected override void OnDetachedFromApp(TerminalApp app) => closed();
}

sealed class Heading(string text) : Visual
{
    protected override SizeHints MeasureCore(in LayoutConstraints constraints) => SizeHints.Fixed(new Size(Math.Min(CellText.Width(text, 4), constraints.MaxWidth), 1));
    protected override void RenderOverride(CellBuffer buffer) => buffer.Write(Bounds.X, Bounds.Y, CellText.Fit(text, Bounds.Width), Palette.PopupBase | XenoAtom.Terminal.UI.Styling.TextStyle.Bold);
}

/// <summary>A line across a box or a panel.</summary>
sealed class Divider : Visual
{
    public Divider() => HorizontalAlignment = Align.Stretch;

    protected override SizeHints MeasureCore(in LayoutConstraints constraints) => SizeHints.Flex(new Size(0, 1), new Size(0, 1), new Size(int.MaxValue, 1), 1, 0, 1, 0);

    protected override void RenderOverride(CellBuffer buffer)
    {
        for (var x = Bounds.X; x < Bounds.Right; x++) buffer.SetCell(x, Bounds.Y, Palette.Lines.Horizontal, Palette.PanelBase.WithForeground(Palette.Border));
    }
}
