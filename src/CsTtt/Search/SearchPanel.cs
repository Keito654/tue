using CsTtt.App;
using CsTtt.Editing;
using CsTtt.Files;
using CsTtt.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace CsTtt.Search;

/// <summary>Searches the files of the open folder, shows the matches by file and replaces them.</summary>
sealed class SearchPanel : IPanel
{
    /// <summary>The search stops here. Nobody reads more, and the list has to fit in memory.</summary>
    const int MaxMatches = 10_000;
    /// <summary>Cells at the end of a row for the replace button.</summary>
    const int ButtonWidth = 3;

    readonly Workbench _workbench;
    readonly Replacer _replacer;
    readonly InputBox _find = new("検索");
    readonly InputBox _replace = new("置換");
    readonly InputBox _include = new("含める 例: *.cs, src/**");
    readonly InputBox _exclude = new("除外 例: *.min.js, dist/**");
    readonly DockRow _replaceRow;
    readonly RowList _list;
    readonly State<string> _summary = new("");
    bool _matchCase;
    bool _isRegex;

    readonly List<FileMatches> _files = [];
    /// <summary>The visible rows. Match is -1 on the row of the file itself.</summary>
    readonly List<(int File, int Match)> _rows = [];
    readonly HashSet<string> _collapsed = [];
    string _error = "";
    /// <summary>True when the search stopped at <see cref="MaxMatches"/>.</summary>
    bool _isCut;
    /// <summary>The query that found the list, or null while the list is not complete.</summary>
    FileQuery? _found;
    CancellationTokenSource _run = new();
    /// <summary>Files changed while the panel was not in view.</summary>
    bool _isOutdated;
    bool _isReplacing;
    /// <summary>What opening a match selected in the editor. It must not come back as the next search text.</summary>
    Selection? _opened;

    public SearchPanel(Workbench workbench)
    {
        _workbench = workbench;
        _replacer = new Replacer(workbench);
        _list = new RowList { Count = () => _rows.Count, Draw = Draw, Pressed = OnPressed, Key = OnListKey, Placeholder = () => _error };
        foreach (var field in (InputBox[])[_find, _replace, _include, _exclude])
        {
            field.Intercept = e => OnFieldKey(field, e);
            if (field != _replace) field.Edited += () => Search(_workbench.Settings.Search.Debounce);
        }
        _replaceRow = new DockRow(_replace, new Chip("すべて置換", ReplaceAll)) { IsVisible = false };
        var top = new VStack(
            new DockRow(_find, new Chip("Aa", ToggleCase, () => _matchCase), new Chip(".*", ToggleRegex, () => _isRegex)),
            _replaceRow, new DockRow(_include), new DockRow(_exclude),
            new Note(() => _summary.Value)) { HorizontalAlignment = Align.Stretch };
        View = new DockLayout(top, _list, null);
        workbench.RootChanged += SearchNow;
        workbench.FilesChanged += () => { if (IsShown) SearchAgain(); else _isOutdated = true; };
        // Showing the whole sidebar again does not call OnShown.
        workbench.Tick += () => { if (IsShown) OnShown(); };
        workbench.Closing += () => _run.Cancel();
    }

    public string Title => "検索";
    public Visual View { get; }
    public Visual FocusTarget => _find;
    public IEnumerable<MenuItem> Menu =>
    [
        new MenuItem(_replaceRow.IsVisible ? "置換欄を閉じる" : "置換欄を開く", () => _replaceRow.IsVisible = !_replaceRow.IsVisible),
        // Posted, because the menu closes after the action and would take the focus from the dialog's caller.
        new MenuItem("すべて置換…", () => _workbench.Post(ReplaceAll)) { Shortcut = "Alt+A" },
        MenuItem.Separator(),
        new MenuItem("もう一度検索", SearchNow),
    ];

    bool IsShown => _workbench.Sidebar.IsVisible && _workbench.Sidebar.Current == this;
    FileQuery Query => new(new(_find.Value, _matchCase, _isRegex), _include.Value, _exclude.Value);

    public void OnShown()
    {
        if (_isOutdated) SearchAgain();
    }

    public void Open(bool toggleReplace)
    {
        if (toggleReplace) _replaceRow.IsVisible = !(IsShown && _replaceRow.IsVisible);
        if (_workbench.ActiveEditor is { SelectedWord: { } word } editor && editor.Selection != _opened && word != _find.Value)
        {
            _find.SetText(word);
            Search(_workbench.Settings.Search.Debounce);
        }
        _workbench.ShowPanel(this);
        _find.SelectAll();
    }

    void ToggleCase() { _matchCase = !_matchCase; SearchNow(); }
    void ToggleRegex() { _isRegex = !_isRegex; SearchNow(); }

    // ---- Searching ----

    void SearchNow() => Search(0);

    /// <summary>Follows changed files. The list stays as it is until the new one is complete.</summary>
    void SearchAgain() => Search(_workbench.Settings.Search.Debounce, keep: true);

    async void Search(int delay, bool keep = false)
    {
        _run.Cancel();
        var run = _run = new CancellationTokenSource();
        (_found, _isOutdated) = (null, false);
        _summary.Value = _find.Value.Length > 0 ? "検索中…" : "";
        if (_find.Value.Length == 0) { Clear(); return; }
        try { await Task.Delay(Math.Max(0, delay), run.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        _workbench.Post(() =>
        {
            if (run != _run) return;
            if (!keep) { Clear(); _collapsed.Clear(); }
            var (root, query, unsaved) = (_workbench.Root, Query, new Dictionary<string, string>());
            foreach (var tab in _workbench.Editors.Tabs)
                if (tab.Document is { IsDirty: true, Path: { } path } document) unsaved[path] = document.Buffer.GetText();
            _ = Task.Run(() => Collect(root, query, unsaved, keep, run));
        });
    }

    /// <summary>Runs in the background and hands over what was found in short intervals, or at the end when the old list is kept.</summary>
    async Task Collect(string root, FileQuery query, Dictionary<string, string> unsaved, bool keep, CancellationTokenSource run)
    {
        var (batch, count, error) = (new List<FileMatches>(), 0, "");
        try
        {
            await foreach (var file in Ripgrep.SearchAsync(root, query, unsaved, run.Token).ConfigureAwait(false))
            {
                bool isFirst;
                lock (batch) { batch.Add(file); isFirst = batch.Count == 1; }
                if ((count += file.Matches.Count) >= MaxMatches) break;
                if (isFirst && !keep) _ = Task.Delay(50).ContinueWith(_ => _workbench.Post(Show), TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) { return; }
        catch (IOException e) { error = e.Message; }
        _workbench.Post(() =>
        {
            if (run != _run) return;
            var (row, place) = (_list.Selected, _list.Selected >= 0 ? (_files[_rows[_list.Selected].File].Path, _rows[_list.Selected].Match) : default);
            if (keep) Clear();
            Show();
            if (keep) _list.Select(RowOf(place.Path, place.Match) is >= 0 and var same ? same : row, reveal: false);
            (_found, _error, _isCut) = (query, error, count >= MaxMatches);
            _summary.Value = Summary(count);
        });

        void Show()
        {
            if (run != _run) return;
            lock (batch)
            {
                // ripgrep reports files in the order in which it finishes them, which changes from run to run.
                foreach (var file in batch.OrderBy(f => f.Path, StringComparer.Ordinal))
                {
                    _files.Add(file);
                    AddRows(_files.Count - 1);
                }
                batch.Clear();
            }
            _list.Select(Math.Max(0, _list.Selected), reveal: false);
        }
    }

    string Summary(int count)
    {
        if (count == 0) return _error is "" or Ripgrep.Unreadable ? "見つかりませんでした" : "";
        var text = $"{_files.Count:N0} 個のファイルに {count:N0} 件";
        if (_isCut) text += "\n多すぎるため打ち切りました";
        return _error.Length > 0 ? $"{text}\n{_error}" : text;
    }

    // ---- Rows ----

    void Clear()
    {
        _files.Clear();
        _rows.Clear();
        (_error, _isCut) = ("", false);
        _list.Select(-1);
    }

    void AddRows(int file)
    {
        _rows.Add((file, -1));
        if (_collapsed.Contains(_files[file].Path)) return;
        for (var i = 0; i < _files[file].Matches.Count; i++) _rows.Add((file, i));
    }

    /// <summary>The row of a match, or the last row of its file when there are fewer matches now. -1 when the file has none.</summary>
    int RowOf(string? path, int match) => _rows.FindLastIndex(r => r.Match <= match && _files[r.File].Path == path);

    void Toggle(int file)
    {
        var path = _files[file].Path;
        if (!_collapsed.Remove(path)) _collapsed.Add(path);
        _rows.Clear();
        for (var i = 0; i < _files.Count; i++) AddRows(i);
        _list.Select(RowOf(path, -1));
    }

    void Draw(CellBuffer buffer, int row, Rectangle area, Style style)
    {
        var (file, muted) = (_files[_rows[row].File], style.WithForeground(Palette.Muted));
        if (_replaceRow.IsVisible)
        {
            area = area with { Width = Math.Max(0, area.Width - ButtonWidth) };
            buffer.Write(area.Right + 1, area.Y, "⇄", muted);
        }
        if (_rows[row].Match >= 0) { DrawMatch(buffer, file.Matches[_rows[row].Match], area, style); return; }

        var count = $" {file.Matches.Count}{(file.IsCut ? "+" : "")}";
        var end = Math.Max(area.X, area.Right - count.Length - 1);
        buffer.Write(end, area.Y, count, style.WithForeground(Palette.Accent));
        buffer.Write(area.X + 1, area.Y, _collapsed.Contains(file.Path) ? "›" : "⌄", muted);
        var x = area.X + 3;
        var name = CellText.Fit(FileNames.Compose(Path.GetFileName(file.Path)), end - x);
        buffer.Write(x, area.Y, name, style);
        x += CellText.Width(name, 4) + 1;
        var folder = FileNames.Compose(Path.GetRelativePath(_workbench.Root, Path.GetDirectoryName(file.Path)!));
        if (folder != ".") buffer.Write(x, area.Y, CellText.Fit(folder, end - x), muted);
    }

    static void DrawMatch(CellBuffer buffer, LineMatch match, Rectangle area, Style style)
    {
        var number = $"{match.Line + 1}: ";
        var x = area.X + 3;
        buffer.Write(x, area.Y, CellText.Fit(number, area.Right - x), style.WithForeground(Palette.Muted));
        x += number.Length;
        var room = area.Right - x;
        if (room <= 0) return;
        var (text, start, end) = (match.Preview, match.PreviewStart, match.PreviewEnd);
        // In a narrow panel the text in front makes way for the match.
        if (CellText.CellAt(text, end, 4) > room && CellText.ColumnAt(text, Math.Max(0, CellText.CellAt(text, start, 4) - room / 3), 4) is > 0 and var cut)
            (text, start, end) = ("…" + text[cut..], start - cut + 1, end - cut + 1);
        text = CellText.Fit(text, room);
        buffer.Write(x, area.Y, text, style);
        if (start < text.Length) buffer.Write(x + CellText.CellAt(text, start, 4), area.Y, text[start..Math.Min(end, text.Length)], style.WithBackground(Palette.Match));
    }

    // ---- Keys and mouse ----

    /// <summary>Keys that work in the fields and in the list.</summary>
    bool OnKey(Visual from, KeyEventArgs e)
    {
        var alt = e.Modifiers.HasFlag(TerminalModifiers.Alt);
        switch (e.Key, e.Char)
        {
            case (_, 'c' or 'C') when alt: ToggleCase(); return true;
            case (_, 'r' or 'R') when alt: ToggleRegex(); return true;
            case (_, 'a' or 'A') when alt: ReplaceAll(); return true;
            case (TerminalKey.Tab, _):
                Visual[] stops = [_find, .. _replaceRow.IsVisible ? [_replace] : Array.Empty<Visual>(), _include, _exclude, .. _rows.Count > 0 ? [_list] : Array.Empty<Visual>()];
                _workbench.Focus(stops[(Array.IndexOf(stops, from) + (e.Modifiers.HasFlag(TerminalModifiers.Shift) ? stops.Length - 1 : 1)) % stops.Length]);
                return true;
            default: return false;
        }
    }

    bool OnFieldKey(InputBox field, KeyEventArgs e)
    {
        if (OnKey(field, e) || _list.Move(e.Key)) return true;
        if (e.Key != TerminalKey.Enter) return false;
        if (_found is null && field != _replace) SearchNow();
        else if (_list.Selected < 0) return true;
        else if (field == _replace) Replace(_list.Selected);
        else Activate(_list.Selected);
        return true;
    }

    bool OnListKey(KeyEventArgs e)
    {
        if (OnKey(_list, e)) return true;
        if (_list.Selected < 0) return false;
        var (file, match) = _rows[_list.Selected];
        var isCollapsed = _collapsed.Contains(_files[file].Path);
        switch (e.Key)
        {
            case TerminalKey.Enter: Activate(_list.Selected); return true;
            case TerminalKey.Left when match >= 0: _list.Select(RowOf(_files[file].Path, -1)); return true;
            case TerminalKey.Left: if (!isCollapsed) Toggle(file); return true;
            case TerminalKey.Right when isCollapsed: Toggle(file); return true;
            case TerminalKey.Right: if (match < 0) _list.Move(TerminalKey.Down); return true;
            default: return false;
        }
    }

    void OnPressed(int row, PointerEventArgs e)
    {
        if (row < 0 || e.Button != TerminalMouseButton.Left) return;
        if (_replaceRow.IsVisible && e.LocalX >= _list.RowWidth - ButtonWidth) { if (e.ClickCount == 1) Replace(row); }
        else if (_rows[row].Match >= 0) OpenMatch(row, focus: e.ClickCount > 1);
        else if (e.ClickCount == 1) Toggle(_rows[row].File);
    }

    void Activate(int row)
    {
        if (_rows[row].Match < 0) Toggle(_rows[row].File); else OpenMatch(row, focus: true);
    }

    void OpenMatch(int row, bool focus)
    {
        var file = _files[_rows[row].File];
        var match = file.Matches[_rows[row].Match];
        _opened = _workbench.OpenFile(file.Path, new(match.Line, match.Start), new(match.Line, match.End), preview: true, focus)?.Selection;
    }

    // ---- Replacing ----

    /// <summary>Replaces one match, or all matches of a file on the row of the file.</summary>
    void Replace(int row)
    {
        var (file, match) = _rows[row];
        Replace([_files[file]], match < 0 ? null : _files[file].Matches[match]);
    }

    void ReplaceAll()
    {
        if (!_replaceRow.IsVisible) { _replaceRow.IsVisible = true; _workbench.Focus(_replace); return; }
        if (!CanReplace() || _files.Count == 0) return;
        var files = _files.ToArray();
        var (count, isMore) = (files.Sum(f => f.Matches.Count), files.Any(f => f.IsCut));
        var message = $"{files.Length:N0} 個のファイルの {count:N0} 件{(isMore ? "以上" : "")}を{(_replace.Value.Length > 0 ? "置換" : "削除")}しますか？\n開いていないファイルは元に戻せません。";
        if (_isCut) message += "\n検索を打ち切った残りのファイルは変わりません。";
        _workbench.Choose(message, ("すべて置換", () => Replace(files, null)));
    }

    /// <summary>Only a complete list says what a replacement would change.</summary>
    bool CanReplace()
    {
        if (_found is not null && _found == Query && !_isReplacing) return true;
        _workbench.Info(_isReplacing ? "置換しています" : "検索が終わってから置換してください");
        return false;
    }

    void Replace(IReadOnlyList<FileMatches> files, LineMatch? only)
    {
        if (!CanReplace()) return;
        _isReplacing = true;
        _summary.Value = "置換中…";
        _replacer.Run(_found!.Text, _replace.Value, files, only, () =>
        {
            _isReplacing = false;
            Search(0, keep: true);
        });
    }
}
