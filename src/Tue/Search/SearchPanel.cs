using Tue.App;
using Tue.Editing;
using Tue.Files;
using Tue.Text;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;

namespace Tue.Search;

sealed class SearchPanel : IPanel
{
    const int MaxMatches = 10_000;
    const int ButtonWidth = 3;
    static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    readonly Workbench _workbench;
    readonly Replacer _replacer;
    readonly InputBox _find;
    readonly InputBox _replace;
    readonly InputBox _include = new("含めるファイル 例: src/**") { Scope = Scope.Search, HasPrompt = true };
    readonly InputBox _exclude = new("除外するファイル 例: dist/**") { Scope = Scope.Search, HasPrompt = true };
    readonly VStack _replaceRow;
    readonly VStack _filters;
    readonly Divider _aboveResults = new() { IsVisible = false };
    readonly RowList _list;
    readonly State<string> _summary = new("");
    readonly State<bool> _matchCase = new(false);
    readonly State<bool> _isWholeWord = new(false);
    readonly State<bool> _isRegex = new(false);
    readonly State<bool> _isFiltered = new(false);

    readonly List<FileMatches> _files = [];
    readonly List<(int File, int Match)> _rows = [];
    readonly HashSet<string> _collapsed = new(PathComparer);
    string _error = "";
    bool _isCut;
    FileQuery? _found;
    CancellationTokenSource _run = new();
    bool _isOutdated;
    bool _isReplacing;
    Selection? _opened;

    public SearchPanel(Workbench workbench)
    {
        _workbench = workbench;
        _replacer = new Replacer(workbench);
        _find = new("検索") { Scope = Scope.Search, HasPrompt = true, Actions = [new(() => "Aa", ToggleCase, () => _matchCase.Value), new(() => "ab", ToggleWholeWord, () => _isWholeWord.Value), new(() => ".*", ToggleRegex, () => _isRegex.Value)] };
        _replace = new("置換") { Scope = Scope.Search, HasPrompt = true, Actions = [new(() => $"{Icons.ReplaceAll}すべて", ReplaceAll)] };
        _list = new RowList
        {
            Scope = Scope.Search, Count = () => _rows.Count, Draw = Draw, Pressed = OnPressed, DoubleClicked = OnDoubleClicked, Key = OnListKey, Placeholder = () => _error,
            // The keys of the fields work on the selected row.
            ShowsSelection = () => true,
        };
        foreach (var field in (InputBox[])[_find, _replace, _include, _exclude])
        {
            field.Intercept = e => OnFieldKey(field, e);
            field.Edited += () => _isFiltered.Value = _include.Value.Length + _exclude.Value.Length > 0;
            if (field != _replace) field.Edited += () => Search(_workbench.Settings.Search.Debounce);
        }
        _replaceRow = new VStack(new Divider(), _replace) { IsVisible = false };
        _filters = new VStack(_include, new Divider(), _exclude, new Divider()) { IsVisible = false };
        var top = new VStack(_find, _replaceRow, new FilterButton(() => _filters.IsVisible, () => _isFiltered.Value, ToggleFilters), _filters,
            new Note(() => _summary.Value), _aboveResults) { HorizontalAlignment = Align.Stretch };
        View = new DockLayout(top, _list, null);
        workbench.RootChanged += SearchNow;
        workbench.FilesChanged += () => { if (IsShown) SearchAgain(); else _isOutdated = true; };
        workbench.Tick += () => { if (IsShown) OnShown(); };
        workbench.Closing += () => _run.Cancel();
    }

    public string Id => "search";
    public string Title => "検索";
    public Icon? Icon => Icons.PanelSearch;
    public Visual View { get; }
    public Visual FocusTarget => _find;
    public IEnumerable<MenuItem> Menu =>
    [
        new MenuItem(_replaceRow.IsVisible ? "置換欄を閉じる" : "置換欄を開く", () => _replaceRow.IsVisible = !_replaceRow.IsVisible),
        _workbench.Commands.Entry("sidebar.searchToggleFilters"),
        _workbench.Commands.Entry("sidebar.searchReplaceAll"),
        MenuItem.Separator(),
        new MenuItem("もう一度検索", SearchNow),
    ];

    bool IsShown => _workbench.Sidebar.IsVisible && _workbench.Sidebar.Current == this;
    FileQuery Query => new(new(_find.Value, _matchCase.Value, _isRegex.Value, _isWholeWord.Value), _include.Value, _exclude.Value);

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

    public void ToggleCase() { _matchCase.Value = !_matchCase.Value; SearchNow(); }
    public void ToggleWholeWord() { _isWholeWord.Value = !_isWholeWord.Value; SearchNow(); }
    public void ToggleRegex() { _isRegex.Value = !_isRegex.Value; SearchNow(); }

    public void ToggleFilters()
    {
        _filters.IsVisible = !_filters.IsVisible;
        _workbench.Focus(_filters.IsVisible ? _include : _find);
    }

    void SearchNow() => Search(0);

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
            var (root, query, unsaved) = (_workbench.Root, Query, new Dictionary<string, (string, TextEncoding)>(PathComparer));
            foreach (var tab in _workbench.Editors.Tabs)
                if (tab.Document is { IsDirty: true, Path: { } path } document) unsaved[path] = (document.Buffer.GetText(), document.Format.Encoding);
            _ = Task.Run(() => Collect(root, query, unsaved, keep, run));
        });
    }

    async Task Collect(string root, FileQuery query, Dictionary<string, (string, TextEncoding)> unsaved, bool keep, CancellationTokenSource run)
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
            _aboveResults.IsVisible = _files.Count > 0;
            _list.Select(Math.Max(0, _list.Selected), reveal: false);
        }
    }

    string Summary(int count)
    {
        if (count == 0) return _error is "" or Ripgrep.Unreadable ? "見つかりませんでした" : "";
        var text = $"{count:N0} 件 / {_files.Count:N0} ファイル";
        if (_isCut) text += "\n多すぎるため打ち切りました";
        return _error.Length > 0 ? $"{text}\n{_error}" : text;
    }

    void Clear()
    {
        _files.Clear();
        _rows.Clear();
        (_error, _isCut, _aboveResults.IsVisible) = ("", false, false);
        _list.Select(-1);
    }

    void AddRows(int file)
    {
        _rows.Add((file, -1));
        if (_collapsed.Contains(_files[file].Path)) return;
        for (var i = 0; i < _files[file].Matches.Count; i++) _rows.Add((file, i));
    }

    int RowOf(string? path, int match) => path is { } target ? _rows.FindLastIndex(r => r.Match <= match && FileNames.IsSame(_files[r.File].Path, target)) : -1;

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
        var file = _files[_rows[row].File];
        if (_replaceRow.IsVisible)
        {
            area = area with { Width = Math.Max(0, area.Width - ButtonWidth) };
            buffer.Write(area.Right + 1, area.Y, Icons.Replace, Palette.Tint(style, Palette.Muted));
        }
        if (_rows[row].Match >= 0) { DrawMatch(buffer, file.Matches[_rows[row].Match], area, style); return; }

        var count = $" ({file.Matches.Count}{(file.IsCut ? "+" : "")})";
        buffer.Write(area.X, area.Y, _collapsed.Contains(file.Path) ? Icons.ChevronRight : Icons.ChevronDown, style);
        var x = area.X + 2;
        if (Icons.OfFile(Path.GetFileName(file.Path)) is { } icon)
        {
            buffer.Write(x, area.Y, icon.Glyph, Palette.Tint(style, icon.Color));
            x += 2;
        }
        var path = CellText.FitEnd(FileNames.Compose(Path.GetRelativePath(_workbench.Root, file.Path)), area.Right - x - count.Length);
        buffer.Write(x, area.Y, path, style);
        buffer.Write(x + CellText.Width(path, 4), area.Y, count, Palette.Tint(style, Palette.Muted));
    }

    static void DrawMatch(CellBuffer buffer, LineMatch match, Rectangle area, Style style)
    {
        var number = $"{match.Line + 1}: ";
        var x = area.X + 2;
        buffer.Write(x, area.Y, CellText.Fit(number, area.Right - x), Palette.Tint(style, Palette.Muted));
        x += number.Length;
        var room = area.Right - x;
        if (room <= 0) return;
        var (text, start, end) = (match.Preview, match.PreviewStart, match.PreviewEnd);
        if (CellText.CellAt(text, end, 4) > room && CellText.ColumnAt(text, Math.Max(0, CellText.CellAt(text, start, 4) - room / 3), 4) is > 0 and var cut)
            (text, start, end) = ("…" + text[cut..], start - cut + 1, end - cut + 1);
        text = CellText.Fit(text, room);
        buffer.Write(x, area.Y, text, style);
        if (start < text.Length) buffer.Write(x + CellText.CellAt(text, start, 4), area.Y, text[start..Math.Min(end, text.Length)], style.WithBackground(Palette.Match));
    }

    bool OnKey(Visual from, KeyEventArgs e)
    {
        if (e.Key != TerminalKey.Tab) return false;
        Visual[] stops = [_find, .. _replaceRow.IsVisible ? [_replace] : Array.Empty<Visual>(), .. _filters.IsVisible ? [_include, _exclude] : Array.Empty<Visual>(), .. _rows.Count > 0 ? [_list] : Array.Empty<Visual>()];
        _workbench.Focus(stops[(Array.IndexOf(stops, from) + (e.Modifiers.HasFlag(TerminalModifiers.Shift) ? stops.Length - 1 : 1)) % stops.Length]);
        return true;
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

    bool IsOnButton(PointerEventArgs e) => _replaceRow.IsVisible && e.LocalX >= _list.RowWidth - ButtonWidth;

    void OnPressed(int row, PointerEventArgs e)
    {
        if (e.Button == TerminalMouseButton.Right) ContextMenu.Show(_list, Menu, e.UiX, e.UiY);
        if (row < 0 || e.Button != TerminalMouseButton.Left) return;
        if (IsOnButton(e)) Replace(row);
        else if (_rows[row].Match >= 0) OpenMatch(row, focus: _workbench.Settings.Editor.FocusOnOpen);
        else Toggle(_rows[row].File);
    }

    void OnDoubleClicked(int row, PointerEventArgs e)
    {
        if (_rows[row].Match >= 0 && !IsOnButton(e)) OpenMatch(row, focus: true);
    }

    void Activate(int row)
    {
        if (_rows[row].Match < 0) Toggle(_rows[row].File); else OpenMatch(row, focus: true);
    }

    /// <summary>Opens the next result, wherever the focus is.</summary>
    public void Step(int step)
    {
        for (var row = _list.Selected + step; row >= 0 && row < _rows.Count; row += step)
        {
            if (_rows[row].Match < 0) continue;
            _list.Select(row);
            OpenMatch(row, focus: true);
            return;
        }
        _workbench.Info(_rows.Count == 0 ? "検索結果がありません" : step > 0 ? "最後の検索結果です" : "最初の検索結果です");
    }

    void OpenMatch(int row, bool focus)
    {
        var file = _files[_rows[row].File];
        var match = file.Matches[_rows[row].Match];
        _opened = _workbench.OpenFile(file.Path, new(match.Line, match.Start), new(match.Line, match.End), preview: true, focus)?.Selection;
    }

    void Replace(int row)
    {
        var (file, match) = _rows[row];
        Replace([_files[file]], match < 0 ? null : _files[file].Matches[match]);
    }

    public void ReplaceAll()
    {
        if (!_replaceRow.IsVisible) { _replaceRow.IsVisible = true; _workbench.Focus(_replace); return; }
        if (!CanReplace() || _files.Count == 0) return;
        var files = _files.ToArray();
        var (count, isMore) = (files.Sum(f => f.Matches.Count), files.Any(f => f.IsCut));
        var message = $"{files.Length:N0} 個のファイルの {count:N0} 件{(isMore ? "以上" : "")}を{(_replace.Value.Length > 0 ? "置換" : "削除")}しますか？\n開いていないファイルは元に戻せません。";
        if (_isCut) message += "\n検索を打ち切った残りのファイルは変わりません。";
        _workbench.Choose(message, ("すべて置換(R)", () => Replace(files, null)));
    }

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

/// <summary>A line with a button at its end, which shows the fields that narrow the search down to some files.</summary>
sealed class FilterButton : Visual
{
    const int Width = 3;

    readonly Func<bool> _isOpen;
    readonly Func<bool> _isInUse;
    readonly Action _click;

    public FilterButton(Func<bool> isOpen, Func<bool> isInUse, Action click)
    {
        (_isOpen, _isInUse, _click) = (isOpen, isInUse, click);
        HorizontalAlignment = Align.Stretch;
    }

    protected override SizeHints MeasureCore(in LayoutConstraints constraints) => SizeHints.Flex(new Size(0, 1), new Size(0, 1), new Size(int.MaxValue, 1), 1, 0, 1, 0);

    protected override void RenderOverride(CellBuffer buffer)
    {
        var button = Bounds.Right - Width;
        for (var x = Bounds.X; x < button; x++) buffer.SetCell(x, Bounds.Y, Palette.Lines.Horizontal, Palette.PanelBase.WithForeground(Palette.Border));
        // Fields that are hidden still count, so the button tells when they hold something.
        buffer.Write(button, Bounds.Y, $" {(_isOpen() ? Icons.ChevronDown : Icons.ChevronLeft)} ", Palette.PanelBase.WithForeground(_isInUse() ? Palette.Accent : Palette.Muted));
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button != TerminalMouseButton.Left || e.LocalX < Bounds.Width - Width) return;
        e.Handled = true;
        if (!e.IsSecondReport()) _click();
    }
}
