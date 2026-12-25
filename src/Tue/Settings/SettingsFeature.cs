using Tue.App;

namespace Tue.Settings;

static class SettingsFeature
{
    public static void Register(Workbench workbench)
    {
        void Add(string id, string title, string? keys, Action run) => workbench.Commands.Add(id, title, keys, Scope.App, run);

        Add("settings.open", "設定", "ctrl+,|cmd+,|ctrl+k ,", () => workbench.OpenTab(new SettingsTab(workbench)));
        Add("settings.openJson", "settings.json を開く", null, workbench.OpenSettings);
        Add("view.keybindings", "キーの設定", "ctrl+k ctrl+s|ctrl+k y", () => KeybindingsDialog.Show(workbench));
        Add("view.keybindingsJson", "keybindings.json を開く", null, workbench.OpenKeybindings);
        Add("theme.switch", "テーマの選択…", "ctrl+k ctrl+t", () => ChooseTheme(workbench));
    }

    static void ChooseTheme(Workbench workbench)
    {
        var names = workbench.ThemeNames;
        var isOpen = false;
        var rows = names.Select(name => new ListRow((name, Palette.Text))
        {
            Open = () => { if (!workbench.ChangeSettings(("theme", name))) workbench.PreviewTheme(null); },
        }).ToArray();
        new Picker(workbench, Picker.Among(rows))
        {
            Title = "テーマの選択", Placeholder = "名前で絞り込み", Cancelled = () => workbench.PreviewTheme(null),
            // The settings may name a theme that is not in the list. It stays until the user moves.
            Moved = row => { if (isOpen) workbench.PreviewTheme(row is null ? null : names[Array.IndexOf(rows, row)]); },
        }.Show(Math.Max(0, names.ToList().IndexOf(workbench.Settings.Theme)));
        isOpen = true;
    }
}
