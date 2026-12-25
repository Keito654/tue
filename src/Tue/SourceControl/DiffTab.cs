using System.Text;
using Tue.App;
using Tue.Editing;
using Tue.Git;
using Tue.Settings;
using Tue.Text;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;

namespace Tue.SourceControl;

sealed record Versions(byte[]? Old, byte[]? New)
{
    public bool IsWorkingFile { get; init; }
    public string Note { get; init; } = "";
    public string? Problem { get; init; }

    public bool LooksLike(Versions other)
        => (IsWorkingFile, Note, Problem) == (other.IsWorkingFile, other.Note, other.Problem) && Same(Old, other.Old) && (New is null) == (other.New is null) && (IsWorkingFile || Same(New, other.New));

    /// <summary>Reads a stored version the way git writes it to the working tree, so that it can be compared with a file there. Git may convert line breaks and the encoding.</summary>
    public static async Task<byte[]?> ReadForDiskAsync(GitRepository repository, string revision, string path)
    {
        var converted = await repository.RunAsync(["cat-file", "--filters", $"{revision}:{path}"]).ConfigureAwait(false);
        // The command of a filter may be missing on this computer.
        return converted.Ok ? converted.Output : await repository.ReadAsync(revision, path).ConfigureAwait(false);
    }

    public static bool Same(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);
}

sealed record Comparison(string Key, string Title, string Path, string OldName, string NewName, Func<Task<Versions>> Load)
{
    public (string Label, Action Run)[] Actions { get; init; } = [];
}

interface IHasChanges
{
    bool Step(int direction);
}

sealed class DiffTab : Tab, IHasChanges
{
    readonly Workbench _workbench;
    readonly Comparison _comparison;
    readonly SplitPane _panes = new(sideBySide: true, SplitPane.Sizing.Ratio, 0.5);
    readonly Notice _notice = new("読み込んでいます…");
    readonly State<int> _version = new(0);
    Versions? _versions;
    DiffView? _diff;
    bool? _unified;
    bool? _full;
    int _loads;

    public DiffTab(Workbench workbench, Comparison comparison)
    {
        (_workbench, _comparison) = (workbench, comparison);
        _panes.Second = _notice;
        var header = new DockRow(new Label(Describe),
            new Chip("▲", () => Comparisons.Step(workbench, this, -1)), new Chip("▼", () => Comparisons.Step(workbench, this, 1)),
            new Chip("上下", ToggleUnified, () => { _ = _version.Value; return IsUnified; }), new Chip("全体", ToggleContext, () => { _ = _version.Value; return IsFull; }));
        var actions = comparison.Actions.Length == 0 ? null : new DockRow(new Label(() => ""), [.. comparison.Actions.Select(a => new Chip(a.Label, a.Run, () => true))]);
        View = new DockLayout(header, _panes, actions);
        workbench.FilesChanged += Load;
        workbench.SettingsChanged += Arrange;
        Load();
    }

    public override string Title => _comparison.Title;
    public override Visual View { get; }
    public override string Key => _comparison.Key;
    public override bool IsDirty => Document?.IsDirty == true;
    public override EditorView? Editor => _diff?.Active;
    public override Document? Document => _diff?.New.Document;
    public override Visual FocusTarget => (Visual?)Editor ?? _notice;
    public override IReadOnlyList<Visual> Panes => _diff is null ? [_notice] : IsUnified ? [_diff.New] : [_diff.Old, _diff.New];
    public override Tab Duplicate() => new DiffTab(_workbench, _comparison);

    public override void OnClosed()
    {
        _loads++;
        _workbench.FilesChanged -= Load;
        _workbench.SettingsChanged -= Arrange;
        Release();
    }

    void Release()
    {
        if (_diff is null) return;
        _diff.New.Document.Changed -= RaiseChanged;
        _diff.Detach();
        _diff = null;
    }

    void Load()
    {
        var load = ++_loads;
        _workbench.Start(async () =>
        {
            try { return await _comparison.Load().ConfigureAwait(false); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new Versions(null, null) { Problem = e.Message }; }
        }, versions => { if (load == _loads) Show(versions); });
    }

    void Show(Versions versions)
    {
        var known = _versions?.LooksLike(versions) == true;
        _versions = versions;
        _version.Value++;
        if (known) return;

        var old = Decode(versions.Old);
        var @new = Decode(versions.New, old?.Lines);
        var problem = versions.Problem
            ?? (versions is (null, null) ? "比べられる内容がありません。もう無いファイルか、サブモジュールです。" : null)
            ?? (old is null || @new is null ? $"中身を表示できません。UTF-8 か Shift_JIS のテキストではありません。\n{Size(versions.Old)} → {Size(versions.New)}" : null);
        var edited = _diff?.New.Document is { IsDirty: true } dirty ? dirty : null;
        if (problem is not null && edited is null)
        {
            Swap(null);
            _notice.Text = problem;
            return;
        }
        var file = edited ?? (versions.IsWorkingFile ? _workbench.GetDocument(_comparison.Path) : null);
        if (_diff is not null && (file is null ? _diff.New.Document.IsReadOnly : _diff.New.Document == file)) _diff.Update(old ?? Empty, file is null ? @new : null);
        else
        {
            Swap(new DiffView(_workbench, Text(old!.Value), file ?? Text(@new!.Value), () => _version.Value++));
            if (_diff!.Hunks.Count > 0) _diff.GoTo(_diff.Hunks[0]);
        }

        Document Text((List<string> Lines, TextFormat Format) text) => Document.FromText(System.IO.Path.GetFileName(_comparison.Path), _comparison.Path, text.Lines, _workbench.Settings, _workbench.Post, text.Format);
    }

    static (List<string> Lines, TextFormat Format) Empty => ([""], TextFormat.Default);
    static (List<string> Lines, TextFormat Format)? Decode(byte[]? bytes, IReadOnlyList<string>? like = null) => bytes is null ? Empty : TextFile.Decode(bytes, like);
    static string Size(byte[]? bytes) => bytes is null ? "なし" : $"{bytes.Length:N0} バイト";

    void Swap(DiffView? diff)
    {
        var hadFocus = _panes.HasFocusWithin;
        Release();
        _diff = diff;
        if (diff is not null)
        {
            diff.New.Document.Changed += RaiseChanged;
            _workbench.Watch(diff.Old);
            _workbench.Watch(diff.New);
        }
        Arrange();
        if (hadFocus) _workbench.Focus(FocusTarget);
        RaiseChanged();
    }

    bool IsUnified => _unified ?? _workbench.Settings.Editor.DiffMode == DiffMode.Unified;
    bool IsFull => _full ?? _workbench.Settings.Editor.DiffContext == DiffContext.Full;

    public void ToggleUnified() { _unified = !IsUnified; Arrange(); }
    public void ToggleContext() { _full = !IsFull; Arrange(); }

    void Arrange()
    {
        _version.Value++;
        _diff?.Show(IsUnified, IsFull);
        var focusLost = _diff?.Old.HasFocus == true && IsUnified;
        _panes.Second = (Visual?)_diff?.New ?? _notice;
        _panes.First = IsUnified ? null : _diff?.Old;
        if (focusLost) _workbench.Focus(_diff!.New);
    }

    string Describe()
    {
        _ = _version.Value;
        var names = $"{_comparison.OldName} → {_comparison.NewName}";
        return _diff is null || _versions is null ? names : string.Join(" · ", Facts(_diff, _versions).Append(names));
    }

    static IEnumerable<string> Facts(DiffView diff, Versions versions)
    {
        var (count, facts) = (diff.Hunks.Count, new List<string>());
        if (count > 0) facts.Add($"変更 {diff.Reached}/{count}");
        if (versions.Note.Length > 0) facts.Add(versions.Note);
        if (versions.Old is null) facts.Add("新しいファイル");
        else if (versions.New is null) facts.Add("削除されたファイル");
        else
        {
            var (old, @new) = (diff.Old.Document, diff.New.Document);
            if (old.Format.NewLineName != @new.Format.NewLineName) facts.Add($"改行コード {old.Format.NewLineName} → {@new.Format.NewLineName}");
            if (old.Format.Encoding != @new.Format.Encoding && (HasMark(old) || HasMark(@new) || !IsAscii(old) && !IsAscii(@new))) facts.Add($"文字コード {old.Format.EncodingName} → {@new.Format.EncodingName}");
            if (facts.Count == 0) facts.Add(diff.New.Document.IsDirty || Versions.Same(versions.Old, versions.New) ? "違いはありません" : "見た目に表れない違いがあります (改行コードなど)");
        }
        return facts;

        static bool HasMark(Document document) => document.Format.Encoding == TextEncoding.Utf8Bom;
        static bool IsAscii(Document document) => document.Buffer.Lines.All(line => Ascii.IsValid(line));
    }

    public bool Step(int direction) => _diff?.Step(direction) == true;
}
