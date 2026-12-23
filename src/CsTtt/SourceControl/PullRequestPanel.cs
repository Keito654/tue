using System.Text.Json;
using System.Text.RegularExpressions;
using CsTtt.App;
using CsTtt.PullRequests;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Input;

namespace CsTtt.SourceControl;

/// <summary>Shows what one pull request says and which files it changes. It is in the sidebar only while one is open.</summary>
sealed partial class PullRequestPanel : IPanel
{
    /// <summary>Rows of a longer description that are visible at first.</summary>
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

    PullRequestPanel(Workbench workbench, PullRequestAddress address)
    {
        (_workbench, _address) = (workbench, address);
        _list = new App.RowList { Count = () => Rows.Count, Draw = (buffer, row, area, style) => Rows[row].Draw(buffer, area, style), Pressed = (row, e) => { if (e.Button == TerminalMouseButton.Left) Open(row); }, Key = OnKey };
    }

    public string Title => "PR";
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
            // The files are the last rows. Without a request, the last row tries again.
            if (isFirst) _list.Select(Rows.Count - (_request?.Files.Count ?? 1));
        });
    }

    // ---- Rows ----

    List<ListRow> Rows
    {
        get
        {
            var width = Math.Max(10, _list.Bounds.Width - 3);
            if (_rows is not null && width == _width) return _rows;
            // Text above the files wraps differently in another width. The selection stays on its file.
            var before = _rows?.Count;
            (_width, _rows) = (width, Build(width));
            if (_rows.Count - before is { } added and not 0) _workbench.Post(() => _list.Select(_list.Selected + added));
            return _rows;
        }
    }

    /// <summary>Builds the rows again. The selection stays on its file, because the files are the last rows.</summary>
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

    bool OnKey(KeyEventArgs e)
    {
        if (e.Key is not (TerminalKey.Enter or TerminalKey.Space)) return false;
        Open(_list.Selected);
        return true;
    }

    List<ListRow> Build(int width)
    {
        var rows = new List<ListRow>();
        void Text(string text, Color color) => rows.AddRange(TextWrap.Lines(text, width).Select(line => new ListRow((line, color))));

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
        rows.AddRange(request.Files.Select(file => new ListRow(MarkOf(file), (Path.GetFileName(file.Path), Palette.Text), ($" {Path.GetDirectoryName(file.Path)}", Palette.Muted))
        {
            Right = Counts(file.Additions, file.Deletions),
            Open = () => Compare(request, file),
        }));
        return rows;

        void Expand()
        {
            (_expanded, _rows) = (true, null);
            _list.Redraw();
        }
    }

    static (string, Color)[] Counts(int additions, int deletions) => [($"+{additions}", Palette.Success), ($" -{deletions}", Palette.Danger)];

    static (string, Color) MarkOf(ChangedFile file) => file.Status switch
    {
        "added" or "copied" => ("A ", Palette.Success),
        "removed" => ("D ", Palette.Danger),
        "renamed" => ("R ", Palette.Accent),
        _ => ("M ", Palette.Warning),
    };

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comment();

    // ---- Files ----

    void Compare(PullRequest request, ChangedFile file)
    {
        var address = _address;
        // Commits never change, so one answer is enough. A failed one is asked for again.
        Task<Versions>? loaded = null;
        _workbench.OpenTab(new DiffTab(_workbench, new($"pr:{address.Url}:{request.HeadRefOid}:{file.Path}", $"{Path.GetFileName(file.Path)} (#{address.Number})", file.Path,
            request.BaseRefName, request.HeadRefName, () => loaded is null or { IsFaulted: true } ? loaded = Read() : loaded)) { IsPreview = true });

        async Task<Versions> Read()
        {
            var old = file.Status == "added" ? null : GitHub.ReadFileAsync(address.Repository, request.StartOid, file.OldPath ?? file.Path);
            var @new = file.Status == "removed" ? null : GitHub.ReadFileAsync(address.Repository, request.HeadRefOid, file.Path);
            return new(old is null ? null : await old.ConfigureAwait(false), @new is null ? null : await @new.ConfigureAwait(false)) { Note = file.OldPath is null ? "" : $"{file.OldPath} から名前を変更" };
        }
    }
}
