using Tue.Settings;
using XenoAtom.Terminal.UI.Controls;

namespace Tue.App;

/// <summary>A command by its ID, a setting by its key, "-" for a line, or a submenu when it has parts. IDs that no feature registered leave no trace.</summary>
sealed record MenuPart(string Text, params MenuPart[] Parts)
{
    public string? Label { get; init; }
    public static implicit operator MenuPart(string id) => new(id);
}

sealed partial class Workbench
{
    static readonly (string Title, char Letter, MenuPart[] Parts)[] MenuParts =
    [
        ("ファイル(F)", 'f',
        [
            "file.new", "-",
            "file.save", "file.saveAs", "file.saveAll", "file.encoding", "-",
            "file.open", "workspace.openFolder", "-",
            "diff.compareWithSaved", "diff.open", "pr.openDiff", "-",
            "tab.close", "tab.reopenClosed", "-",
            "editor.quit",
        ]),
        ("編集(E)", 'e',
        [
            "editor.undo", "editor.redo", "-",
            "editor.cut", "editor.copy", "editor.paste", "-",
            "search.find", "search.replace", "-",
            new("行",
                "editor.moveLineUp", "editor.moveLineDown", "editor.copyLineUp", "editor.copyLineDown", "-",
                "editor.insertLineAbove", "editor.insertLineBelow", "editor.deleteLine", "editor.joinLines", "editor.sortLinesAsc", "-",
                "editor.indentLines", "editor.outdentLines", "editor.trimTrailingWhitespace"),
            new("コメント", "editor.toggleComment", "editor.toggleBlockComment", "editor.addLineComment", "editor.removeLineComment"),
            new("コード", "editor.autocomplete", "editor.hover", "editor.signatureHelp", "-", "editor.codeActions", "editor.rename", "editor.formatDocument", "editor.formatSelection", "-", "lsp.restart"),
            new("競合の解決", "merge.incoming", "merge.current", "merge.swap", "merge.neither", "merge.manual", "-", "merge.acceptAllIncoming", "merge.acceptAllCurrent", "-", "merge.reset", "merge.complete"),
            new("Markdown",
                new("markdown.toggleBold") { Label = "太字の切り替え" },
                new("markdown.toggleItalic") { Label = "斜体の切り替え" },
                new("markdown.toggleStrikethrough") { Label = "取り消し線の切り替え" },
                new("markdown.toggleCodeSpan") { Label = "インラインコードの切り替え" },
                "-",
                new("markdown.headingUp") { Label = "見出しレベルを上げる" },
                new("markdown.headingDown") { Label = "見出しレベルを下げる" },
                "-",
                new("markdown.toggleTaskList") { Label = "タスクリストの切り替え" },
                new("markdown.toggleList") { Label = "リスト形式の切り替え" },
                new("markdown.renumberLists") { Label = "番号付きリストの番号を振り直す" },
                "-",
                new("markdown.formatTable") { Label = "テーブルを整形" }),
        ]),
        ("選択(S)", 's',
        [
            "editor.selectAll", "editor.selectLine", "editor.expandSelection", "editor.shrinkSelection", "-",
            "multicursor.addCursorAbove", "multicursor.addCursorBelow", "multicursor.selectNext", "multicursor.selectAll", "editor.splitSelectionToLines", "multicursor.undoCursor", "-",
            "editor.setSelectionAnchor", "editor.selectToAnchor",
        ]),
        ("表示(V)", 'v',
        [
            "command.palette", "file.quickOpen", "-",
            "sidebar.explorer", "sidebar.search", "sidebar.searchReplace", "sidebar.changes", "panel.problems", "-",
            "sidebar.toggle", new("下のパネル", "panel.toggle", "-", "panel.references", "-", "panel.taller", "panel.shorter", "panel.dockRight", "panel.dockBottom"), "terminal.toggle", "terminal.new", "terminal.newInEditor", "terminal.splitInEditor", "terminal.fullscreen", "-",
            new("移動",
                "editor.navigateBack", "editor.navigateForward", "editor.goToLastEdit", "-",
                "editor.goToLine", "editor.goToSymbol", "editor.goToMatchingBracket", "-",
                "editor.goToDefinition", "editor.openDefinitionToSide", "editor.goToTypeDefinition", "editor.goToImplementation", "editor.findReferences", "-",
                "problems.next", "problems.prev", "-",
                "changes.nextHunk", "changes.prevHunk", "-",
                "explorer.revealActiveFile"),
            new("分割", "tab.splitRight", "tab.splitDown", "editor.closeSplit", "-", "editor.equalizeGroups", "editor.maximizeGroup", "-", "focus.nextGroup", "focus.prevGroup"),
            new("折りたたみ", "fold.toggle", "fold.toggleRecursively", "-", "fold.collapseAll", "fold.expandAll", "-", "fold.level1", "fold.level2", "fold.level3"),
            new("差分", "diff.nextHunk", "diff.prevHunk", "-", "diff.toggleUnified", "diff.toggleContext"),
            new("Markdown", "markdown.preview", "markdown.previewRight", "markdown.previewBrowser"),
            "options.toggleWordWrap", "view.toggleZenMode", "-",
            "view.keybindings", "settings.open",
        ]),
    ];

    static readonly MenuPart[] OptionParts =
    [
        new("外観",
            "appearance.icons", "editor.menuBar", "editor.transparentBackground", "appearance.animations", "-",
            "editor.gutterStyle", "editor.tabBarStyle", "editor.borderStyle", "panel.position"),
        new("エディタ",
            "editor.wordWrap", "editor.lineNumbers", "editor.indentGuides", "editor.highlightFirstIndentGuide", "editor.syntaxHighlight", "editor.bracketPairColorization", "-",
            "editor.autoIndent", "editor.autoDedent", "editor.insertSpaces", "editor.tabSize", "-",
            "editor.gitGutter", "editor.scrollbarGitMarks", "editor.inlineBlame", "-",
            "editor.cursorStyle", "editor.selectionStyle"),
        new("エクスプローラー",
            "explorer.showHidden", "explorer.showGitIgnored", "explorer.compactFolders", "explorer.autoReveal", "-",
            "explorer.gitStatusColors", "explorer.dimStagedGitColors"),
        new("コード支援",
            "lsp.enabled", "lsp.shared", "autocomplete.signatureHelp", "-",
            "editor.autoClosing.brackets", "editor.autoClosing.quotes", "editor.autoSurround.enabled"),
        new("差分表示",
            "editor.diffMode", "-",
            "editor.diffContext", "-",
            "editor.diffWordWrap", "editor.diffHighContrast", "editor.diffSigns", "editor.diffSignsColor", "editor.diffGutterHighlight", "editor.diffColorGutterNumbers", "editor.diffEmphasizeCollapsedRows", "editor.diffScrollbarGitMarks"),
        new("Git のファイル", "git.fileView", "-", "explorer.folderIcons"),
        new("Markdown", "markdown.editing", "-", "editor.languageOverrides.markdown.wordWrap", "editor.languageOverrides.markdown.wordWrapColumn", "-", new("markdown.wrapWidth") { Label = "プレビューの行の最大の幅" }),
        new("ターミナル", "terminal.ctrlVPastes", "-", "terminal.selectionStyle"),
        "-",
        "theme.switch",
        "settings.open",
    ];

    static readonly string[] Unfolded = ["editor.diffMode", "editor.diffContext", "git.fileView"];

    public MenuBar MenuBar => _menuBar;

    void RegisterMenus()
    {
        foreach (var (title, letter, parts) in MenuParts) AddMenu(title, letter, () => ItemsOf(parts));
        AddMenu("オプション(O)", 'o', () => ItemsOf(OptionParts));
        foreach (var setting in SettingTable.Items.Where(item => item.Command.StartsWith("options.", StringComparison.Ordinal)))
        {
            if (setting.Kind == SettingKind.Toggle) Commands.Add(setting.Command, $"{setting.Label}の切り替え", null, Scope.App, () => ChangeSettings((setting.Key, !SettingsFile.ToJson(Settings).At(setting.Key)!.GetValue<bool>())));
            else Commands.Add(setting.Command, $"{setting.Label}…", null, Scope.App, () => ChooseSetting(setting));
        }
        AddMenu("ヘルプ(H)", 'h', () => ItemsOf([new("view.keybindings") { Label = "キーの一覧" }, "help.reference", "-", "about"]));
        // Menus have no other key on macOS where Option+Right already means Alt+F.
        Commands.Add("menubar.focus", "メニューバーへ移動", "f10", Scope.App, _menuBar.Enter);
    }

    void AddMenu(string title, char letter, Func<IReadOnlyList<MenuItem>> items)
    {
        var menu = _menuBar.Add(title, letter, items);
        Commands.Add($"menu.{letter}", title, $"alt+{letter}", Scope.App, () => _menuBar.Open(menu));
    }

    MenuItem[] ItemsOf(MenuPart[] parts)
    {
        var items = new List<MenuItem>();
        foreach (var part in parts)
        {
            if (part.Text == "-") { if (items is [.., { IsSeparator: false }]) items.Add(MenuItem.Separator()); }
            else if (part.Parts.Length > 0) { if (ItemsOf(part.Parts) is { Length: > 0 } inner) items.Add(Submenu(part.Text, inner)); }
            else if (Commands.Has(part.Text)) items.Add(Commands.EntryAs(part.Text, part.Label ?? Commands[part.Text].Title));
            else if (SettingTable.Find(part.Text) is { } setting) items.AddRange(ItemsOf(setting with { Label = part.Label ?? setting.Label }));
        }
        if (items is [.., { IsSeparator: true }]) items.RemoveAt(items.Count - 1);
        return [.. items];
    }

    static MenuItem Submenu(string title, IEnumerable<MenuItem> items)
    {
        var menu = new MenuItem(title);
        foreach (var item in items) menu.Items.Add(item);
        return menu;
    }

    IEnumerable<MenuItem> ItemsOf(SettingItem setting)
    {
        var value = SettingsFile.ToJson(Settings).TextOf(setting);
        MenuItem Item(string label, Action run) => new(label, () => Post(run));
        switch (setting.Kind)
        {
            case SettingKind.Toggle:
                var isOn = value == "true";
                var item = Item(setting.Label, () => ChangeSettings((setting.Key, !isOn))).Checked(isOn);
                if (Commands.Has(setting.Command)) item.Shortcut = Commands.ShortcutOf(setting.Command) ?? "";
                return [item];
            case SettingKind.Choice:
                var choices = setting.Choices.Select(choice => Item(choice.Label, () => ChangeSettings((setting.Key, setting.Parse(choice.Value).Value))).Checked(choice.Value == value));
                return Unfolded.Contains(setting.Key) ? choices : [Submenu(setting.Label, choices)];
            default:
                return [Item(setting.Label + "…", () => Prompt(setting.Label, value, text =>
                {
                    if (setting.Parse(text) is (var parsed, null)) ChangeSettings((setting.Key, parsed));
                    else Error(setting.Parse(text).Error!);
                }))];
        }
    }

    void ChooseSetting(SettingItem setting)
    {
        var value = SettingsFile.ToJson(Settings).At(setting.Key)!.GetValue<string>();
        var rows = setting.Choices.Select(choice => new ListRow((choice.Label, Palette.Text)) { Open = () => ChangeSettings((setting.Key, choice.Value)) }).ToArray();
        new Picker(this, Picker.Among(rows)) { Title = setting.Label }.Show(Math.Max(0, setting.Choices.ToList().FindIndex(choice => choice.Value == value)));
    }
}
