using System.Runtime.CompilerServices;
using Tue.App;
using Tue.Diff;
using Tue.Editing;
using Tue.Git;
using Tue.Text;

namespace Tue.SourceControl;

sealed class ChangeMarks
{
    sealed record StagedCache(string TargetPath, string Stamp, byte[]? Bytes);

    sealed class Entry(Workbench workbench)
    {
        public bool? IsTracked;
        public int Latest;
        public volatile StagedCache? Cached;
        public readonly Debounce Typing = new(workbench, 200);
    }

    readonly Workbench _workbench;
    readonly ConditionalWeakTable<Document, Entry> _entries = [];
    int _epoch;

    public ChangeMarks(Workbench workbench, RepositoryModel model)
    {
        _workbench = workbench;
        model.Changed += () => { Interlocked.Increment(ref _epoch); UpdateVisible(); };
        workbench.FilesChanged += () => Interlocked.Increment(ref _epoch);
        workbench.ActiveEditorChanged += UpdateVisible;
    }

    public event Action? TrackingChanged;

    public bool IsTracked(Document document) => _entries.TryGetValue(document, out var entry) && entry.IsTracked == true;

    void UpdateVisible()
    {
        foreach (var document in _workbench.Editors.Groups.Select(g => g.Current?.Document).OfType<Document>().Distinct()) Update(document);
    }

    void Update(Document document)
    {
        if (document is not { IsReadOnly: false, Path: { } path }) return;
        var entry = _entries.GetValue(document, Watch);
        var (request, version, lines) = (++entry.Latest, document.Buffer.Version, document.Buffer.Lines.ToArray());
        _workbench.Start(() => ComputeAsync(entry, path, lines), marks =>
        {
            if (request != entry.Latest) return;
            var wasTracked = entry.IsTracked;
            entry.IsTracked = marks is not null;
            if (version != document.Buffer.Version) entry.Typing.Run(() => Update(document));
            else if (!document.Marks.SequenceEqual(marks ?? [])) document.SetMarks(marks ?? []);
            if (wasTracked != entry.IsTracked) TrackingChanged?.Invoke();
        });
    }

    Entry Watch(Document document)
    {
        var entry = new Entry(_workbench);
        document.Buffer.Changed += _ => { if (entry.IsTracked != false) entry.Typing.Run(() => Update(document)); };
        return entry;
    }

    async Task<LineMark[]?> ComputeAsync(Entry entry, string path, string[] lines)
    {
        try
        {
            // Git stores a link as the path that it leads to. The text here is that of the file behind it.
            var targetPath = TextFile.TargetOf(path);
            var repoRoot = GitRepository.FindRootDirectory(targetPath);
            GitRepository repo;
            string name;
            string? gitDir = null;
            if (repoRoot is not null)
            {
                repo = new GitRepository(repoRoot);
                name = repo.Relative(targetPath);
                gitDir = GitRepository.ResolveGitDirectory(repoRoot);
            }
            else if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GIT_DIR")) && Path.GetDirectoryName(targetPath) is { Length: > 0 } folder)
            {
                repo = new GitRepository(folder);
                name = "./" + Path.GetFileName(targetPath);
            }
            else return null;

            var epoch = Volatile.Read(ref _epoch);
            var stamp = repoRoot is not null && gitDir is not null ? StampOf(epoch, repoRoot, gitDir) : null;
            byte[]? staged;
            if (stamp is not null && entry.Cached is { } cached && cached.TargetPath == targetPath && cached.Stamp == stamp)
            {
                staged = cached.Bytes;
            }
            else
            {
                // A file in conflict has no staged version. Then our side stands in.
                staged = await ReadStagedAsync(repo, name).ConfigureAwait(false);
                if (staged is null && repoRoot is not null && OperatingSystem.IsWindows() && await repo.ResolveTrackedPathAsync(name).ConfigureAwait(false) is { } tracked && tracked != name)
                    staged = await ReadStagedAsync(repo, tracked).ConfigureAwait(false);
                if (stamp is not null && Volatile.Read(ref _epoch) == epoch && StampOf(epoch, repoRoot!, gitDir!) == stamp)
                    entry.Cached = new(targetPath, stamp, staged);
            }
            return staged is not null && TextFile.Decode(staged, lines) is var (old, _) ? ToMarks(LineDiff.Compute(old, lines), lines.Length) : null;
        }
        catch (IOException) { return null; }
    }

    static string StampOf(int epoch, string repoRoot, string gitDir)
        => $"{epoch}|{FileStamp.Of(Path.Combine(gitDir, "index"))}|{FileStamp.Of(Path.Combine(gitDir, "HEAD"))}|{FileStamp.Of(Path.Combine(gitDir, "MERGE_HEAD"))}|{FileStamp.Of(Path.Combine(repoRoot, ".gitattributes"))}";

    static async Task<byte[]?> ReadStagedAsync(GitRepository repo, string name)
        => await Versions.ReadForDiskAsync(repo, GitRepository.Index, name).ConfigureAwait(false)
        ?? await Versions.ReadForDiskAsync(repo, ":2", name).ConfigureAwait(false);

    static LineMark[] ToMarks(List<Hunk> hunks, int lineCount)
    {
        var marks = new LineMark[lineCount];
        foreach (var hunk in hunks)
        {
            if (hunk.NewCount == 0) marks[Math.Min(hunk.NewStart, lineCount - 1)] = LineMark.RemovedAbove;
            else Array.Fill(marks, hunk.OldCount == 0 ? LineMark.Added : LineMark.Modified, hunk.NewStart, hunk.NewCount);
        }
        return marks;
    }

    public void Step(int direction)
    {
        if (_workbench.ActiveEditor is not { } editor) return;
        var marks = editor.Document.Marks;
        for (var line = editor.Caret.Line + direction; line >= 0 && line < marks.Count; line += direction)
        {
            if (!StartsChange(marks, line)) continue;
            editor.GoTo(new(line, 0));
            return;
        }
        _workbench.Info(marks.All(m => m == LineMark.None) ? "このファイルに変更はありません" : direction > 0 ? "これより下に変更はありません" : "これより上に変更はありません");
    }

    static bool StartsChange(IReadOnlyList<LineMark> marks, int line)
        => marks[line] != LineMark.None && (line == 0 || marks[line - 1] is LineMark.None or LineMark.RemovedAbove || marks[line] == LineMark.RemovedAbove);
}
