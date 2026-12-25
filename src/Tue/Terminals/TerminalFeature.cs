using Tue.App;

namespace Tue.Terminals;

static class TerminalFeature
{
    public static void Register(Workbench workbench)
    {
        var panel = new TerminalPanel(workbench);
        workbench.BottomPanels.Add(panel);
        void App(string id, string title, string? keys, Action run) => workbench.Commands.Add(id, title, keys, Scope.App, run);
        void Global(string id, string title, string keys, Action run) => workbench.Commands.Add(id, title, keys, Scope.Global, run);

        Global("terminal.toggle", "ターミナルの切り替え", "ctrl+`|ctrl+t", () =>
        {
            if (workbench.IsBottomPanelVisible && workbench.BottomPanels.Current == panel) workbench.ShowBottomPanel(false);
            else workbench.ShowPanel(panel);
        });
        Global("terminal.fullscreen", "ターミナルの最大化", "alt+t", () => workbench.MaximizeBottomPanel(panel));
        InTerminal("terminal.next", "次のターミナル", "ctrl+pagedown|shift+cmd+]|alt+pagedown", _ => Step(1));
        InTerminal("terminal.prev", "前のターミナル", "ctrl+pageup|shift+cmd+[|alt+pageup", _ => Step(-1));
        InTerminal("terminal.copy", "選択した範囲をコピー", "ctrl+shift+c|cmd+c", pane => pane.CopySelection());
        InTerminal("terminal.paste", "貼り付け", "ctrl+shift+v|cmd+v", pane => pane.Paste());
        App("terminal.new", "新しいターミナル", "ctrl+shift+`|ctrl+k t", () => ShowInPanel(new TerminalPane(workbench)));
        App("terminal.close", "ターミナルを閉じる", null, () => { if (panel.Current is { } pane) panel.Close(pane); });
        App("terminal.newInEditor", "ターミナルをタブで開く", null, () => ShowInEditor(new TerminalPane(workbench)));
        App("terminal.splitInEditor", "ターミナルを右に分割して開く", null, () =>
        {
            if (workbench.Editors.Split(sideBySide: true) is null) workbench.Error("これ以上は分割できません");
            else ShowInEditor(new TerminalPane(workbench));
        });
        App("terminal.moveToEditor", "エディタの横へ移す", null, () =>
        {
            if (panel.Current is not { } pane) return;
            panel.Remove(pane);
            ShowInEditor(pane);
        });
        App("terminal.moveToPanel", "下のパネルへ移す", null, () =>
        {
            if (workbench.ActiveTab is not TerminalTab tab) return;
            tab.Release();
            workbench.CloseNow(tab);
            ShowInPanel(tab.Pane);
        });
        workbench.AddMenu("表示(V)", "v", "terminal.toggle", "terminal.fullscreen", "terminal.new", "terminal.newInEditor", "terminal.splitInEditor");

        void InTerminal(string id, string title, string keys, Action<TerminalPane> run) => workbench.Commands.Add(id, title, keys, Scope.Terminal, () => { if (workbench.Focused is TerminalPane pane) run(pane); });

        // In a tab, the neighbors of a terminal are the other tabs.
        void Step(int step)
        {
            if (panel.HasFocusWithin) panel.Step(step); else workbench.StepTab(step);
        }

        void ShowInPanel(TerminalPane pane)
        {
            panel.Open(pane);
            workbench.ShowPanel(panel);
        }

        void ShowInEditor(TerminalPane pane)
        {
            workbench.Editors.IsVisible = true;
            workbench.OpenTab(new TerminalTab(workbench, pane));
        }
    }
}
