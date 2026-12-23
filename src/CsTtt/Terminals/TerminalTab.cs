using CsTtt.App;
using CsTtt.Editing;
using XenoAtom.Terminal.UI;

namespace CsTtt.Terminals;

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

    public void Release() => _released = true;

    public override void OnClosed()
    {
        if (!_released) Pane.Stop();
    }
}
