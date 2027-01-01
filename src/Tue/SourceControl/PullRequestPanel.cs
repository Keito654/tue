using System.Text.Json;
using System.Text.RegularExpressions;
using Tue.App;
using Tue.Editing;
using Tue.PullRequests;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Input;

namespace Tue.SourceControl;

sealed partial class PullRequestPanel : IPanel
{
    const int ShortBody = 6;

    readonly Workbench _workbench;
    readonly App.RowList _list;
    List<ListRow>? _rows;
    int _width;
    PullRequestAddress _address;
    PullRequest? _request;
    string _message = "";
    bool _failed;
    bool _expanded;
    int _loads;
    int _choices;

    PullRequestPanel(Workbench workbench, PullRequestAddress address)
    {
        (_workbench, _address) = (workbench, address);
        _list = new App.RowList { Count = () => Rows.Count, Draw = (buffer, row, area, style) => Rows[row].Draw(buffer, area, style), Pressed = OnPressed, DoubleClicked = OnDoubleClicked, Key = OnKey, IsClickable = row => ClickOf(row) is not null };
        workbench.SettingsChanged += Refresh;
    }

    public string Id => "pullRequest";
    public string Title => "PR";
    public Icon? Icon => Icons.PanelPullRequest;
    public Visual View => _list;
    public Visual FocusTarget => _list;
    public IEnumerable<MenuItem> Menu => [_workbench.Commands.Entry("pr.refresh"), _workbench.Commands.Entry("pr.close")];

    public static void Register(Workbench workbench)
    {
        workbench.Commands.Add("pr.openDiff", "プルリクエストを開く…", null, Scope.App, () => PullRequestDialog.Show(workbench));
        workbench.Commands.Add("pr.refresh", "プルリクエストを更新", null, Scope.App, () => { if (In(workbench) is { } panel) panel.Load(panel._address); });
        workbench.Commands.Add("pr.close", "プルリクエストを閉じる", null, Scope.App, () => In(workbench)?.Close());
    }

    static PullRequestPanel? In(Workbench workbench) => workbench.Sidebar.Panels.OfType<PullRequestPanel>().FirstOrDefault();

    public static void Open(Workbench workbench, PullRequestAddress address)
    {
        if (In(workbench) is not { } panel) workbench.Sidebar.Add(panel = new(workbench, address));
        workbench.ShowPanel(panel);
        panel.Load(address);
    }

    void Close()
    {
        _loads++;
        _workbench.SettingsChanged -= Refresh;
        var hadFocus = _list.HasFocus;
        _workbench.Sidebar.Remove(this);
        if (hadFocus) _workbench.Editors.FocusActive();
    }

    void Load(PullRequestAddress address)
    {
        if (address != _address) (_address, _request, _expanded) = (address, null, false);
        (_message, _failed) = ("読み込んでいます…", false);
        Refresh();
        var load = ++_loads;
        _workbench.Start<(PullRequest? Request, string Error)>(async () =>
        {
            try { return (await GitHub.ReadAsync(address).ConfigureAwait(false), ""); }
            catch (Exception e) when (e is IOException or JsonException) { return (null, e.Message); }
        }, result =>
        {
            if (load != _loads) return;
            var isFirst = _request is null;
            (_request, _message, _failed) = (result.Request ?? _request, result.Error, result.Request is null);
            Refresh();
            if (!isFirst) return;
            var row = Rows.Count - (_request?.Files.Count ?? 1);
            _choices++;
            _list.Select(row);
        });
    }

    List<ListRow> Rows
    {
        get
        {
            var width = Math.Max(10, _list.Bounds.Width - 3);
            if (_rows is not null && width == _width) return _rows;
            var before = _rows?.Count;
            (_width, _rows) = (width, Build(width));
            var choices = _choices;
            // This runs while the list is drawn, so the selection follows a moment later. By then a new request may have chosen its own row.
            if (_rows.Count - before is { } added and not 0) _workbench.Post(() => { if (choices == _choices) _list.Select(_list.Selected + added); });
            return _rows;
        }
    }

    void Refresh()
    {
        var fromEnd = Rows.Count - _list.Selected;
        _rows = null;
        _list.Select(Rows.Count - fromEnd);
    }

    void Open(int row)
    {
        if (row >= 0) Rows[row].Open?.Invoke();
    }

    Action? ClickOf(int row) => Rows[row].Preview ?? Rows[row].Open;

    void OnPressed(int row, PointerEventArgs e)
    {
        if (row >= 0 && e.Button == TerminalMouseButton.Left) ClickOf(row)?.Invoke();
    }

    void OnDoubleClicked(int row, PointerEventArgs e)
    {
        if (Rows[row].Preview is not null) Open(row);
    }

    bool OnKey(KeyEventArgs e)
    {
        if (e.Key is not (TerminalKey.Enter or TerminalKey.Space)) return false;
        Open(_list.Selected);
        return true;
    }

    List<ListRow> Build(int width)
    {
        var rows = new List<ListRow>();
        void Text(string text, Tone color) => rows.AddRange(TextWrap.Lines(text, width).Select(line => new ListRow((line, color))));

        if (_message.Length > 0) Text(_message, _failed ? Palette.Danger : Palette.Muted);
        if (_failed) rows.Add(new(("再試行", Palette.Accent)) { Open = () => Load(_address) });
        if (_request is not { } request)
        {
            rows.Insert(0, new(($"{_address.Repository} #{_address.Number}", Palette.Text)));
            return rows;
        }

        Text($"#{_address.Number} {request.Title}", Palette.Accent);
        var (state, color) = request switch
        {
            { State: "MERGED" } => ("マージ済み", Palette.Conflict),
            { State: "CLOSED" } => ("クローズ", Palette.Danger),
            { IsDraft: true } => ("下書き", Palette.Muted),
            _ => ("オープン", Palette.Success),
        };
        rows.Add(new((state, color), ($"  {request.Author?.Login ?? "ghost"}", Palette.Text)));
        Text($"{request.BaseRefName} ← {request.HeadRefName}", Palette.Muted);
        rows.Add(new());

        // GitHub hides comments too. Templates and bots leave many.
        if (Comment().Replace(request.Body, "").Trim() is { Length: > 0 } body)
        {
            var lines = TextWrap.Lines(body, width).ToList();
            var shown = _expanded || lines.Count <= ShortBody + 1 ? lines.Count : ShortBody;
            rows.AddRange(lines.Take(shown).Select(line => new ListRow((line, Palette.Text))));
            if (shown < lines.Count) rows.Add(new(($"続きを表示 ({lines.Count - shown} 行)", Palette.Accent)) { Open = Expand });
            rows.Add(new());
        }

        rows.Add(new(($"{request.ChangedFiles} ファイル", Palette.Muted)) { Right = Counts(request.Files.Sum(f => f.Additions), request.Files.Sum(f => f.Deletions)) });
        if (request.Files.Count < request.ChangedFiles) Text($"GitHub の制限により、一覧は先頭の {request.Files.Count} 件だけです。", Palette.Warning);
        rows.AddRange(request.Files.Select(file =>
        {
            var slash = file.Path.LastIndexOf('/');
            var (name, folder) = slash < 0 ? (file.Path, "") : (file.Path[(slash + 1)..], file.Path[..slash]);
            return new ListRow(MarkOf(file), Icons.OfFile(name) is { } icon ? ($"{icon.Glyph} ", icon.Color) : ("", Palette.Text), (name, Palette.Text), (folder.Length > 0 ? $" {folder}" : "", Palette.Muted))
            {
                Right = Counts(file.Additions, file.Deletions),
                Open = () => Compare(request, file, focus: true), Preview = () => Compare(request, file, _workbench.Settings.Editor.FocusOnOpen),
            };
        }));
        return rows;

        void Expand()
        {
            (_expanded, _rows) = (true, null);
            _list.Redraw();
        }
    }

    static (string, Tone)[] Counts(int additions, int deletions) => [($"+{additions}", Palette.Success), ($" -{deletions}", Palette.Danger)];

    static (string, Tone) MarkOf(ChangedFile file) => file.Status switch
    {
        "added" or "copied" => ("A ", Palette.Success),
        "removed" => ("D ", Palette.Danger),
        "renamed" => ("R ", Palette.Success),
        _ => ("M ", Palette.Warning),
    };

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comment();

    void Compare(PullRequest request, ChangedFile file, bool focus)
    {
        var address = _address;
        Task<Versions>? loaded = null;
        var name = file.Path.LastIndexOf('/') is >= 0 and var slash ? file.Path[(slash + 1)..] : file.Path;
        _workbench.OpenTab(new DiffTab(_workbench, new($"pr:{address.Url}:{request.HeadRefOid}:{file.Path}", $"{name} (#{address.Number})", file.Path,
            request.BaseRefName, request.HeadRefName, () => loaded is null or { IsFaulted: true } ? loaded = Read() : loaded)) { IsPreview = true }, focus);

        async Task<Versions> Read()
        {
            var old = file.Status == "added" ? null : GitHub.ReadFileAsync(address.Repository, request.StartOid, file.OldPath ?? file.Path);
            var @new = file.Status == "removed" ? null : GitHub.ReadFileAsync(address.Repository, request.HeadRefOid, file.Path);
            return new(old is null ? null : await old.ConfigureAwait(false), @new is null ? null : await @new.ConfigureAwait(false)) { Note = file.OldPath is null ? "" : $"{file.OldPath} から名前を変更" };
        }
    }
}
