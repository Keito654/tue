using CsTtt.App;
using CsTtt.Editing;
using XenoAtom.Terminal.UI;

namespace CsTtt.Terminals;

/// <summary>A terminal in an editor group. Closing the tab ends the program, and the other way around.</summary>
sealed class TerminalTab : Tab
{
    static int _count;
    bool _released;

    public TerminalTab(Workbench workbench, TerminalPane pane)
    {
        Pane = pane;
        pane.Retitled = RaiseChanged;
        pane.Ended = () => workbench.CloseNow(this);
        pane.OwnerMenu = () => [workbench.Commands.Entry("terminal.moveToPanel")];
    }

    public TerminalPane Pane { get; }
    public override string Title => Pane.Title;
    public override Visual View => Pane;
    public override string Key { get; } = $"terminal:{++_count}";

    /// <summary>Lets the program live on when this tab closes.</summary>
    public void Release() => _released = true;

    public override void OnClosed()
    {
        if (!_released) Pane.Stop();
    }
}
