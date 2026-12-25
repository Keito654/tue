using System.Text.Json.Nodes;

namespace Tue.Settings;

enum SettingKind { Toggle, Number, Text, Choice, File, Command }

/// <summary>A line in the settings tab. The menu "オプション" takes its labels and choices from here too.</summary>
/// <param name="Key">The key in settings.json, or the ID of a command.</param>
sealed record SettingItem(SettingKind Kind, string Key, string Label)
{
    public IReadOnlyList<(string Value, string Label)> Choices { get; init; } = [];
    public (int Min, int Max) Range { get; init; } = (0, int.MaxValue);
    /// <summary>What the user has to know before the change shows, such as "再起動後".</summary>
    public string Note { get; init; } = "";
    /// <summary>Whether it can also have no value of its own, an empty text here. Then another setting counts.</summary>
    public bool CanBeUnset { get; init; }
    /// <summary>The command that changes only this setting. Its name is the one of ttt.</summary>
    public string Command { get; init; } = "";

    /// <summary>A text as a value for settings.json, or what is wrong with it.</summary>
    public (JsonNode? Value, string? Error) Parse(string text)
    {
        if (CanBeUnset && text.Trim() == "") return (null, null);
        // A switch that can be unset is a choice of three.
        if (Kind == SettingKind.Toggle || CanBeUnset && Kind == SettingKind.Choice) return (text == "true", null);
        if (Kind != SettingKind.Number) return (text, null);
        if (int.TryParse(text.Trim(), out var number) && number >= Range.Min && number <= Range.Max) return (number, null);
        return (null, Range.Max == int.MaxValue ? $"{Range.Min} 以上の数を入力してください" : $"{Range.Min} から {Range.Max} までの数を入力してください");
    }
}

sealed record SettingSection(string Title, params SettingItem[] Items);

sealed record SettingPage(string Title, params SettingSection[] Sections);

/// <summary>Every setting with its place in the settings tab. A test compares this with <see cref="AppSettings"/>.</summary>
static class SettingTable
{
    static SettingItem Toggle(string key, string label, string command = "") => new(SettingKind.Toggle, key, label) { Command = command };
    static SettingItem Number(string key, string label, int min = 0, int max = int.MaxValue) => new(SettingKind.Number, key, label) { Range = (min, max) };
    static SettingItem Text(string key, string label) => new(SettingKind.Text, key, label);
    static SettingItem File(string key, string label) => new(SettingKind.File, key, label);
    static SettingItem Command(string id, string label) => new(SettingKind.Command, id, label);
    static SettingItem Choice(string key, string label, params (string, string)[] choices) => new(SettingKind.Choice, key, label) { Choices = choices };

    public const string FollowsEditor = "エディタの設定に合わせる";
    static readonly (string, string)[] SelectionStyles = [("background", "背景色"), ("invert", "文字と背景を入れ替える")];

    public static IReadOnlyList<SettingPage> Pages { get; } =
    [
        new("一般",
            new("ファイル",
                Choice("editor.encoding", "新しいファイルの文字コード", ("utf-8", "UTF-8"), ("utf-8-bom", "UTF-8 (BOM 付き)"), ("shift_jis", "Shift_JIS")),
                Toggle("editor.autoReload", "ほかで変更されたファイルの読み直し")),
            new("キーボード", Command("view.keybindings", "キーの割り当て")),
            new("設定ファイル", Command("settings.openJson", "settings.json"), Command("view.keybindingsJson", "keybindings.json"))),
        new("エディタ",
            new("インデント",
                Number("editor.tabSize", "インデントの幅", 1, 16), Toggle("editor.insertSpaces", "タブの代わりに空白を入れる"),
                Toggle("editor.autoIndent", "自動インデント", "options.toggleAutoIndent"), Toggle("editor.autoDedent", "閉じ括弧でインデントを戻す", "options.toggleAutoDedent")),
            new("自動で閉じる括弧と引用符",
                Toggle("editor.autoClosing.brackets", "括弧"), Toggle("editor.autoClosing.quotes", "引用符"),
                Toggle("editor.autoClosing.skipClosing", "閉じる文字の上書き"), Toggle("editor.autoClosing.deletePairs", "空の組をまとめて削除"),
                Toggle("editor.autoClosing.inStrings", "文字列の中でも閉じる"), Toggle("editor.autoClosing.plainText", "言語が分からないファイルでも閉じる"),
                Toggle("editor.autoSurround.enabled", "選択範囲を括弧や引用符で囲む"), File("editor.autoSurround.extraPairs", "囲むのに使う文字の追加")),
            new("表示",
                Toggle("editor.wordWrap", "行の折り返し"), Number("editor.wordWrapColumn", "折り返す桁 (0 は右端)"),
                Choice("editor.wordWrapBreak", "折り返す位置", ("word", "単語の切れ目"), ("character", "文字単位")), File("editor.languageOverrides", "言語ごとの設定"),
                Toggle("editor.lineNumbers", "行番号", "options.toggleLineNumbers"), Toggle("editor.indentGuides", "インデントの縦線", "options.toggleIndentGuides"), Toggle("editor.highlightFirstIndentGuide", "外側のインデントの縦線も強調", "options.toggleHighlightFirstIndentGuide"),
                Toggle("editor.showTrailingNewline", "末尾の改行の後ろの空行", "options.toggleShowTrailingNewline"), Toggle("editor.inlineBlame", "行ごとの変更者", "options.toggleInlineBlame"),
                Number("editor.scrollLines", "コマンドで動く行数 (0 は半画面)"), Number("editor.mouseScrollLines", "ホイールで動く行数", 1, 20)),
            new("開き方", Toggle("editor.previewTabs", "仮のタブ"), Toggle("editor.focusOnOpen", "1回のクリックでエディタへ移る")),
            new("保存", Toggle("editor.insertFinalNewline", "末尾に改行を付ける"), Toggle("editor.trimTrailingWhitespace", "行末の空白を消す"))),
        new("Markdown",
            new("エディタ",
                Choice("editor.languageOverrides.markdown.wordWrap", "行の折り返し", ("", FollowsEditor), ("true", "折り返す"), ("false", "折り返さない")) with { CanBeUnset = true },
                Number("editor.languageOverrides.markdown.wordWrapColumn", "折り返す桁 (0 は右端)") with { CanBeUnset = true }),
            new("プレビュー", Number("markdown.wrapWidth", "行の最大の幅", 1))),
        new("外観",
            new("テーマ",
                Choice("theme", "テーマ"), Toggle("editor.transparentBackground", "背景を透過", "options.toggleTransparentBackground"),
                Choice("appearance.colorDepth", "色の数", ("auto", "自動"), ("truecolor", "約1677万色"), ("256", "256色")) with { Note = "再起動後" }),
            new("画面",
                Toggle("editor.menuBar", "メニューバー", "menubar.toggle"),
                Choice("editor.tabBarStyle", "タブの並び", ("extended", "3行"), ("hidden", "隠す"), ("auto-hide", "必要なときだけ")) with { Command = "options.tabBarStyle" },
                Choice("editor.borderStyle", "枠の線", ("rounded", "角丸"), ("sharp", "直角"), ("double", "二重線"), ("bold", "太線"), ("ascii", "ASCII"), ("none", "なし"), ("default", "テーマの線")) with { Command = "options.borderStyle" },
                Choice("panel.position", "下のパネルの場所", ("bottom", "下"), ("right", "右")),
                Toggle("appearance.highlightActiveGroupBorder", "作業中の分割の枠を強調"), Toggle("appearance.highlightDividers", "動かせる境目を強調"),
                Toggle("appearance.pointerShapes", "マウスポインターの形を変える"), Toggle("appearance.animations", "画面の動き", "options.toggleAnimations"), Number("appearance.animationDuration", "動きにかける時間 (ミリ秒)", 1, 2000)),
            new("コード",
                Toggle("editor.syntaxHighlight", "シンタックスハイライト", "options.toggleSyntaxHighlight"), Toggle("editor.bracketPairColorization", "括弧の色分け", "options.toggleBracketColors"),
                Choice("editor.cursorStyle", "カーソルの形", ("", "端末の設定"), ("block", "四角"), ("underline", "下線"), ("bar", "縦線")),
                Choice("editor.selectionStyle", "選択範囲の見せ方", SelectionStyles) with { Command = "options.editorSelectionStyle" }, Toggle("editor.fullLineSelection", "選択を行の右端まで塗る"),
                Choice("editor.gutterStyle", "行番号の余白", ("minimal", "狭い"), ("compact", "普通"), ("extended", "広い")) with { Command = "options.gutterStyle" },
                Toggle("editor.gitGutter", "変更した行の印", "options.toggleGitGutter"), Toggle("editor.scrollbarGitMarks", "スクロールバーの変更の印", "options.toggleScrollbarGitMarks"),
                Choice("appearance.scrollbarGlyphs", "スクロールバーの印の文字", ("blocks", "ブロック"), ("legacy", "細かい記号")))),
        new("エクスプローラー",
            new("ファイル",
                Toggle("explorer.showHidden", "隠しファイル", "options.toggleExplorerShowHiddenFiles"), Toggle("explorer.showGitIgnored", "Git が無視するファイル", "options.toggleExplorerShowGitIgnoredFiles"), Toggle("explorer.compactFolders", "1つだけのフォルダをまとめる", "options.toggleExplorerCompactFolders"),
                Toggle("explorer.autoReveal", "開いているファイルを選ぶ", "options.toggleExplorerAutoReveal"), Toggle("explorer.useTrash", "削除したファイルをゴミ箱に移す")),
            new("見た目", Toggle("explorer.gitStatusColors", "Git の状態の色", "options.toggleExplorerGitStatusColors"), Toggle("explorer.dimStagedGitColors", "ステージ済みの色を薄くする", "options.toggleExplorerDimStagedGitColors"), Toggle("explorer.folderIcons", "フォルダのアイコン"))),
        new("サイドバー",
            new("見た目",
                Number("sidebar.width", "幅", 1), Choice("sidebar.tabStyle", "見出し", ("label", "名前"), ("label-icon", "名前とアイコン"), ("icon", "アイコン")), File("sidebar.panelOrder", "見出しの順番"),
                Choice("appearance.icons", "アイコンの文字", ("none", "標準"), ("nerd-font", "Nerd Font")), File("appearance.overrides", "アイコンの差し替え")),
            new("変更", Choice("git.fileView", "ファイルの並べ方", ("list", "一覧"), ("tree", "フォルダごと")), Number("git.pollInterval", "更新する間隔 (秒、0 は手動)")),
            new("クイックオープン", Toggle("quickOpen.showHidden", "隠しファイルを含める"), Toggle("quickOpen.showGitIgnored", "Git が無視するファイルを含める")),
            new("検索", Number("search.debounce", "入力してから検索するまで (ミリ秒)"))),
        new("ターミナル",
            new("プログラム", Text("terminal.shell", "シェル (空なら OS の既定)"), File("terminal.args", "シェルに渡す引数"), Toggle("terminal.ctrlVPastes", "Ctrl+V で貼り付ける")),
            new("表示",
                Number("terminal.padding_x", "左右の余白"), Number("terminal.scrollback", "残しておく出力の行数"),
                Choice("terminal.selectionStyle", "選択範囲の見せ方", SelectionStyles) with { Command = "options.terminalSelectionStyle" })),
        new("差分",
            new("並べ方",
                Choice("editor.diffMode", "並べ方", ("split", "左右に並べる"), ("unified", "上下に重ねる")),
                Choice("editor.diffContext", "表示する範囲", ("changes", "変更の周辺だけ"), ("full", "ファイル全体")), Toggle("editor.diffWordWrap", "差分の行の折り返し", "options.toggleDiffWordWrap")),
            new("見た目",
                Toggle("editor.diffHighContrast", "文字にも赤と緑を使う", "options.toggleDiffHighContrast"), Toggle("editor.diffSigns", "行の + と -", "options.toggleDiffSigns"), Toggle("editor.diffSignsColor", "+ と - の色", "options.toggleDiffSignsColor"),
                Toggle("editor.diffGutterHighlight", "行番号の背景の色", "options.toggleDiffGutterHighlight"), Toggle("editor.diffColorGutterNumbers", "行番号の文字の色", "options.toggleDiffColorGutterNumbers"),
                Toggle("editor.diffEmphasizeCollapsedRows", "隠した行の見出しを強調", "options.toggleDiffCollapsedEmphasis"), Toggle("editor.diffScrollbarGitMarks", "差分のスクロールバーの印", "options.toggleDiffScrollbarGitMarks"))),
        new("言語サーバー",
            new SettingSection("言語サーバー", Toggle("lsp.enabled", "言語サーバー", "options.toggleLSP"), File("lsp.servers", "サーバーの追加と変更"))),
    ];

    public static IEnumerable<SettingItem> Items => Pages.SelectMany(page => page.Sections).SelectMany(section => section.Items);

    static readonly Dictionary<string, SettingItem> _byKey = Items.Where(item => item.Kind != SettingKind.Command).ToDictionary(item => item.Key);

    public static SettingItem? Find(string key) => _byKey.GetValueOrDefault(key);

    /// <summary>The value of a setting as a text that <see cref="SettingItem.Parse"/> takes.</summary>
    public static string TextOf(this JsonObject settings, SettingItem item) => settings.At(item.Key) switch
    {
        JsonValue value when value.TryGetValue<bool>(out var isOn) => isOn ? "true" : "false",
        var value => value?.ToString() ?? "",
    };

    /// <summary>The value at a key such as "editor.wordWrap".</summary>
    public static JsonNode? At(this JsonObject settings, string key) => key.Split('.').Aggregate((JsonNode?)settings, (node, name) => (node as JsonObject)?[name]);
}
