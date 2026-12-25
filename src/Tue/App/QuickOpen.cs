using System.Text.RegularExpressions;
using Tue.Editing;
using Tue.Files;
using Tue.Search;
using Tue.Settings;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI.Input;

namespace Tue.App;

/// <summary>The field of Ctrl+P. Its first character says what it looks for: ">" a command, "@" a symbol in the file, ":" a line, anything else a file.</summary>
sealed partial class QuickOpen
{
    const int MostRows = 100;

    readonly Workbench _workbench;
    // This run only, the latest first. They join the file when tue ends. That can be on another thread, so the arrays never change.
    string[] _files = [];
    string[] _commands = [];
    (string Root, QuickOpenSettings Settings)? _listed;
    string[] _names = [];
    bool _isCut;

    public QuickOpen(Workbench workbench)
    {
        _workbench = workbench;
        workbench.ActiveEditorChanged += () => { if (workbench.ActiveTab is FileTab { Document.Path: { } path }) _files = Latest(path, _files); };
        workbench.Closing += Save;
        workbench.Killed += Save;
    }

    string RecentPath => RecentFile.PathBeside(_workbench.SettingsPath);

    void Save() => RecentFile.Add(RecentPath, _commands, _files, _workbench.OpenedFolders);

    static string[] Latest(string item, string[] list) => [item, .. list.Where(other => other != item)];

    public void Show(string text)
    {
        var (root, settings, editor) = (_workbench.Root, _workbench.Settings.QuickOpen, _workbench.ActiveEditor);
        var recent = RecentFile.Load(RecentPath);
        var opened = RecentNames(_files.Concat(recent.RecentFiles.Where(path => FileNames.IsSameOrUnder(path, root))));
        // Which commands there are depends on what has the focus, and soon the field has it.
        var order = _commands.Concat(recent.RecentCommands).Distinct().Index().ToDictionary(entry => entry.Item, entry => entry.Index);
        var commands = _workbench.Commands.Available.Where(command => command.Id != "command.palette" && !command.Id.StartsWith("menu.", StringComparison.Ordinal))
            .OrderBy(command => order.GetValueOrDefault(command.Id, int.MaxValue)).Select(RowOf).ToArray();
        var (isListed, asksForFile) = (_listed == (root, settings), true);
        var (symbols, asksForSymbol) = (default(SymbolSearch), false);
        if (!isListed) (_names, _isCut) = ([], false);
        var candidates = Candidates();
        Picker picker = null!;
        picker = new Picker(_workbench, Find)
        {
            Text = text, Placeholder = "ファイル名で検索 (> コマンド、@ シンボル、: 行)", Key = OnKey,
            Moved = row => symbols?.Show(row), Cancelled = () => symbols?.Leave(),
            Nothing = () => asksForSymbol ? symbols!.Nothing : isListed || !asksForFile ? "見つかりませんでした" : "ファイルを調べています…",
            Footer = () => _isCut && asksForFile ? $"ファイルが多いため、{FileList.Most:N0} 件だけから探しています" : "",
        };
        picker.Show();
        _workbench.Start(async () =>
        {
            // The rows that are known already do not wait for a folder that went away.
            try { return await FileList.ReadAsync(root, settings.ShowHidden, settings.ShowGitIgnored, picker.Closed).ConfigureAwait(false); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ([], false); }
        }, found =>
        {
            (_listed, isListed) = ((root, settings), true);
            (_names, _isCut) = found;
            candidates = Candidates();
            picker.Refresh();
        });

        string[] Candidates()
        {
            var known = opened.ToHashSet();
            return [.. opened, .. _names.Where(name => !known.Contains(name))];
        }

        IReadOnlyList<ListRow> Find(string query)
        {
            asksForFile = query is not (['>' or ':' or '@', ..]);
            asksForSymbol = query is ['@', ..];
            return query switch
            {
                ['>', ..] => Picker.Among(commands, start: ">")(query),
                ['@', ..] => (symbols ??= new(_workbench, picker)).Find(query),
                [':', ..] => editor is null ? [Hint("行へ移動するファイルが開いていません")] : [LineRow(editor, query[1..])],
                _ => Files(query),
            };
        }

        IReadOnlyList<ListRow> Files(string query)
        {
            var (name, line, character) = WithPlace().Match(query) is { Success: true } match ? (match.Groups[1].Value, NumberOf(match.Groups[2]), NumberOf(match.Groups[3])) : (query, null, null);
            return [.. PathSearch.Find(candidates, OperatingSystem.IsWindows() ? name.Replace('\\', '/') : name, MostRows, opened.Length).Select(at => FileRow(root, candidates[at], line, character ?? 1))];
        }

        bool OnKey(KeyEventArgs e)
        {
            if (Stroke.From(e.RawEvent, Stroke.EncodingOf(_workbench.View.App)) is not { } stroke) return false;
            if (IsKeyOf("file.quickOpen", stroke)) picker.Step(1);
            else if (IsKeyOf("file.quickOpen", stroke with { Modifiers = stroke.Modifiers & ~TerminalModifiers.Shift })) picker.Step(-1);
            // Many terminals send Ctrl+Enter as Enter. The key that splits the editor arrives everywhere.
            else if (stroke is { Key: "enter", Modifiers: not (TerminalModifiers.None or TerminalModifiers.Shift) } || IsKeyOf("tab.splitRight", stroke)) picker.OpenAside();
            else return false;
            return true;
        }
    }

    bool IsKeyOf(string command, Stroke stroke) => _workbench.Commands[command].Keys.Any(keys => keys == new Shortcut(stroke));

    /// <summary>Paths from the folder with "/", or whole ones for files elsewhere. The file on the screen is left out, so that Enter goes back to the one before it.</summary>
    string[] RecentNames(IEnumerable<string> paths)
        => [.. from path in paths.Distinct()
               where path != _workbench.ActiveTab?.Document?.Path && File.Exists(path)
               let name = FileNames.IsSameOrUnder(path, _workbench.Root) ? Path.GetRelativePath(_workbench.Root, path) : path
               select OperatingSystem.IsWindows() ? name.Replace('\\', '/') : name];

    ListRow FileRow(string root, string name, int? line, int character)
    {
        var (path, shown) = (Path.GetFullPath(name, root), FileNames.Compose(name));
        var folder = shown.LastIndexOf('/');
        var icon = Icons.OfFile(shown[(folder + 1)..]);
        return new(icon is { } i ? (i.Glyph + " ", i.Color) : ("", Palette.Text), (shown[(folder + 1)..], Palette.Text))
        {
            Detail = folder < 0 ? "" : shown[..Math.Max(folder, 1)],
            Open = () => Go(_workbench.OpenFile(path)), OpenAside = () => { if (_workbench.TurnToSide()) Go(_workbench.OpenFile(path)); },
        };

        void Go(EditorView? opened)
        {
            if (line is { } to) opened?.GoToCharacter(to - 1, character - 1);
        }
    }

    static ListRow Hint(string text) => new((text, Palette.Muted)) { Open = () => { } };

    static ListRow LineRow(EditorView editor, string query)
    {
        var last = editor.Document.Buffer.LineCount;
        if (Place().Match(query.Trim()) is not { Success: true } match || NumberOf(match.Groups[1]) is not { } line) return Hint($"行番号を入力してください (1 から {last}、列は 10:5)");
        var character = NumberOf(match.Groups[2]);
        line = Math.Clamp(line, 1, last);
        return new(($"{line} 行{(character is { } column ? $" {column} 列" : "")}へ移動", Palette.Text)) { Open = () => editor.GoToCharacter(line - 1, (character ?? 1) - 1) };
    }

    ListRow RowOf(Command command) => new((command.Title, Palette.Text), ($"  {command.Id}", Palette.Muted))
    {
        Right = [(_workbench.Commands.ShortcutOf(command.Id) ?? "", Palette.Muted)],
        Open = () => { _commands = Latest(command.Id, _commands); command.Run(); },
    };

    static int? NumberOf(Group digits) => digits.Length > 0 ? int.Parse(digits.Value) : null;

    [GeneratedRegex(@"^(.+?):(\d{0,9})(?::(\d{0,9}))?$")]
    private static partial Regex WithPlace();

    [GeneratedRegex(@"^(\d{1,9})(?::(\d{0,9}))?$")]
    private static partial Regex Place();
}
