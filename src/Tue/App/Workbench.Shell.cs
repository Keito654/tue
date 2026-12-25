using System.Text.Json.Nodes;
using Tue.Settings;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;

namespace Tue.App;

/// <summary>The places of the window: the menu bar, the sidebar, the editors and what lies below them.</summary>
sealed partial class Workbench
{
    const int PanelHeight = 15;
    const int PanelWidth = 60;

    readonly Frame _frame;
    readonly SplitPane _body;
    readonly SplitPane _main;
    readonly PointerShapes _pointer;
    AppSettings _laidOutFor;
    double _otherPanelSize = PanelWidth;
    /// <summary>What was open before everything but the text was hidden. Null while it is not.</summary>
    (bool Sidebar, bool Panel)? _hidden;

    TimeSpan SlideTime => Settings.Appearance.Animations ? TimeSpan.FromMilliseconds(Settings.Appearance.AnimationDuration) : default;

    /// <summary>Follows the settings. What the user dragged stays as it is until the setting itself changes.</summary>
    void LayOut()
    {
        // A menu bar without a row still knows where its menus are, so the keys open them at the top of the window.
        _menuBar.MaxHeight = Settings.Editor.MenuBar && !IsZen ? int.MaxValue : 0;
        if (Settings.Sidebar.Width != _laidOutFor.Sidebar.Width) _body.PaneSize = Settings.Sidebar.Width;
        if (Settings.Panel.Position == PanelPosition.Right != _main.IsSideBySide)
        {
            _main.IsSideBySide = !_main.IsSideBySide;
            (_main.PaneSize, _otherPanelSize) = (_otherPanelSize, _main.PaneSize);
        }
        _laidOutFor = Settings;
        Sidebar.Redraw();
        foreach (var group in Editors.Groups) group.Redraw();
        if (!Settings.Appearance.PointerShapes) _pointer.Reset();
    }

    public bool IsBottomPanelVisible => _main.IsOpen;

    const string ZenTitle = "Zen モード";
    bool IsZen => _hidden is not null;

    void ToggleZen()
    {
        if (_hidden is var (hadSidebar, hadPanel))
        {
            _hidden = null;
            if (_status.Message.StartsWith(ZenTitle, StringComparison.Ordinal)) Info("");
            // Both come back without the focus, which stays in the text.
            if (hadSidebar) ShowSidebar(true);
            if (hadPanel) _main.Open(true, SlideTime);
        }
        else
        {
            _hidden = (Sidebar.IsVisible, IsBottomPanelVisible);
            ShowSidebar(false);
            ShowBottomPanel(false);
            Editors.FocusActive();
            Info($"{ZenTitle}: {(Commands.ShortcutOf("view.toggleZenMode") is { } keys ? $"{keys} か " : "")}Esc を 2 回押すと戻ります");
        }
        LayOut();
        _status.Redraw();
    }

    public void ShowBottomPanel(bool visible)
    {
        if (BottomPanels.Current is not { } panel) return;
        var hadFocus = BottomPanels.HasFocusWithin;
        if (!visible) Editors.IsVisible = true;
        _main.Open(visible, SlideTime);
        if (visible) { panel.OnShown(); Focus(panel.FocusTarget); }
        else if (hadFocus) Editors.FocusActive();
    }

    /// <summary>Gives a panel the place of the editors as well, or gives it back.</summary>
    public void MaximizeBottomPanel(IPanel panel)
    {
        ShowPanel(panel);
        Editors.IsVisible = !Editors.IsVisible;
    }

    public void ShowSidebar(bool visible)
    {
        var hadFocus = Sidebar.HasFocusWithin;
        _body.Open(visible, SlideTime);
        if (!visible && hadFocus) FocusMain();
    }

    /// <summary>Brings a panel out, wherever it lives, and gives it the focus.</summary>
    public void ShowPanel(IPanel panel)
    {
        var (dock, pane) = BottomPanels.Panels.Contains(panel) ? (BottomPanels, _main) : (Sidebar, _body);
        pane.Open(true, SlideTime);
        dock.Show(panel);
        Focus(panel.FocusTarget);
    }

    IEnumerable<MenuItem> MenuOf(params string[] ids) => ids.Select(Commands.Entry);

    void RegisterShellCommands()
    {
        void App(string id, string title, string? keys, Action run) => Commands.Add(id, title, keys, Scope.App, run);

        App("menubar.toggle", "メニューバーの切り替え", "shift+alt+m", () =>
        {
            if (!ChangeSettings(("editor.menuBar", !Settings.Editor.MenuBar)) || Settings.Editor.MenuBar) return;
            Info($"メニューバーを隠しました。{(Commands.ShortcutOf("menubar.toggle") is { } keys ? $"{keys} で" : "コマンドパレットの「メニューバーの切り替え」で")}戻せます");
        });
        App("view.toggleZenMode", "Zen モードの切り替え", "ctrl+k z", ToggleZen);
        App("panel.dockRight", "パネルを右に置く", null, () => ChangeSettings(("panel.position", "right")));
        App("panel.dockBottom", "パネルを下に置く", null, () => ChangeSettings(("panel.position", "bottom")));
        App("panel.taller", "パネルを広げる", null, () => ResizePanel(1));
        App("panel.shorter", "パネルを狭める", null, () => ResizePanel(-1));
        App("sidebar.wider", "サイドバーを広げる", null, () => _body.Resize(1));
        App("sidebar.narrower", "サイドバーを狭める", null, () => _body.Resize(-1));
        App("sidebar.movePanelLeft", "見出しを左へ移す", null, () => MoveSidebarPanel(-1));
        App("sidebar.movePanelRight", "見出しを右へ移す", null, () => MoveSidebarPanel(1));

        void ResizePanel(int step)
        {
            if (!IsBottomPanelVisible) ShowBottomPanel(true);
            else _main.Resize(step);
        }

        void MoveSidebarPanel(int step)
        {
            var ids = Sidebar.Panels.Select(panel => panel.Id).ToList();
            if (Sidebar.Current is not { Id: var id } || ids.IndexOf(id) is var from && from + step is var to && (to < 0 || to >= ids.Count)) return;
            ids.RemoveAt(from);
            ids.Insert(to, id);
            ChangeSettings(("sidebar.panelOrder", new JsonArray([.. ids.Select(name => (JsonNode)name)])));
        }
    }
}
