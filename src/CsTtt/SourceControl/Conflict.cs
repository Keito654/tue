using CsTtt.App;
using CsTtt.Editing;
using CsTtt.Git;
using CsTtt.Merge;
using CsTtt.Text;
using XenoAtom.Terminal.UI;

namespace CsTtt.SourceControl;

/// <summary>A file that git could not merge: the three versions in the index, and what is in the working tree.</summary>
sealed record Conflict(GitRepository Repository, string Path, string Stages, byte[]? Base, byte[]? Current, byte[]? Incoming, byte[]? File, FileStamp? Stamp)
{
    public string FullPath => Repository.Absolute(Path);
    string Name => System.IO.Path.GetFileName(Path);

    /// <summary>Git's list of the versions. It changes whenever one of them does, and is empty once the conflict is resolved.</summary>
    public static async Task<string> StagesAsync(GitRepository repository, string path)
        => (await repository.CheckAsync(["--literal-pathspecs", "ls-files", "-u", "-z", "--", path]).ConfigureAwait(false)).Text;

    /// <exception cref="IOException">The file has no conflict.</exception>
    public static async Task<Conflict> ReadAsync(GitRepository repository, string path)
    {
        var stages = await StagesAsync(repository, path).ConfigureAwait(false);
        if (stages.Length == 0) throw new IOException($"{path} に競合はありません");
        var versions = await Task.WhenAll(repository.ReadAsync(":1", path), repository.ReadAsync(":2", path), repository.ReadAsync(":3", path)).ConfigureAwait(false);
        var file = new FileInfo(repository.Absolute(path));
        var stamp = FileStamp.Of(file.FullName);
        var bytes = file.Exists && file.LinkTarget is null ? await System.IO.File.ReadAllBytesAsync(file.FullName).ConfigureAwait(false) : null;
        return new(repository, path, stages, versions[0], versions[1], versions[2], bytes, stamp);
    }

    // Entries are "100644 <hash> <stage>\t<path>". Links have the mode 120000 and submodules 160000.
    bool HasMode(string mode) => Stages.Split('\0').Any(entry => entry.StartsWith(mode, StringComparison.Ordinal));

    /// <summary>The screen that fits the conflict: line by line for texts, one choice for everything else.</summary>
    public Tab Open(Workbench workbench)
    {
        if (Current is null || Incoming is null || HasMode("120000") || HasMode("160000")
            || TextFile.Decode(Base) is not var (@base, baseFormat) || TextFile.Decode(Current) is not var (current, currentFormat) || TextFile.Decode(Incoming) is not var (incoming, incomingFormat)) return OpenWhole(workbench);
        (List<string> Lines, TextFormat Format)? file = File is null ? null : TextFile.Decode(File);
        if (File is not null && file is null) return OpenWhole(workbench);
        // Git may convert line breaks on checkout, so the file knows best unless the versions disagree.
        var newLine = currentFormat.NewLine == incomingFormat.NewLine && file is var (_, stored) ? stored.NewLine : ThreeWayMerge.Pick(baseFormat.NewLine, currentFormat.NewLine, incomingFormat.NewLine);
        var hasBom = file?.Format.HasBom == true || ThreeWayMerge.Pick(baseFormat.HasBom, currentFormat.HasBom, incomingFormat.HasBom);
        return new MergeTab(workbench, this, new MergeSession(@base, current, incoming, file?.Lines), new(newLine, hasBom));
    }

    // ---- Files that are taken as a whole ----

    Tab OpenWhole(Workbench workbench)
    {
        var (oldName, newName, versions) = (Current, Incoming) switch
        {
            (null, null) => ("共通の祖先", "削除", new Versions(Base, null) { Note = "両方で削除または改名" }),
            (null, _) => ("共通の祖先", "Incoming", new Versions(Base, Incoming) { Note = "Current で削除、Incoming で変更" }),
            (_, null) => ("共通の祖先", "Current", new Versions(Base, Current) { Note = "Current で変更、Incoming で削除" }),
            _ => ("Current", "Incoming", new Versions(Current, Incoming) { Note = "どちらかを選んでください" }),
        };
        if (HasMode("160000")) versions = new(null, null) { Problem = "サブモジュールの競合です。サブモジュールを目的のコミットに合わせてから、ターミナルで git add を実行してください。" };
        return new DiffTab(workbench, new($"conflict:{FullPath}", $"{Name} (競合)", FullPath, oldName, newName, () => Task.FromResult(versions)) { Actions = [.. Actions(workbench)] });
    }

    IEnumerable<(string, Action)> Actions(Workbench workbench)
    {
        if (HasMode("160000")) yield break;
        if (Current is not null) yield return ("Current を使う", () => Take(workbench, "--ours"));
        if (Incoming is not null) yield return ("Incoming を使う", () => Take(workbench, "--theirs"));
        if (IsFileOwn) yield return ("今のファイルを使う", () => Resolve(workbench, ["add", "--", Path]));
        if (Current is null || Incoming is null) yield return ("削除する", () => Confirm(workbench, () => Resolve(workbench, ["rm", "-q", "-f", "--", Path])));
    }

    /// <summary>The file in the working tree is none of the versions, so somebody worked on it.</summary>
    bool IsFileOwn => File is not null && !Versions.Same(File, Current) && !Versions.Same(File, Incoming);

    void Confirm(Workbench workbench, Action then)
    {
        if (IsFileOwn) workbench.Choose($"作業ツリーの {Name} には、どちらの版とも違う内容があります。捨てますか？", ("捨てて続ける", then));
        else then();
    }

    void Take(Workbench workbench, string side) => Confirm(workbench, () => Resolve(workbench, ["checkout", side, "--", Path], ["add", "--", Path]));

    void Resolve(Workbench workbench, params string[][] steps) => workbench.Start(async () =>
    {
        if (await StagesAsync(Repository, Path).ConfigureAwait(false) != Stages) throw new IOException($"{Name} の競合の状態が変わっています。開き直してください");
        foreach (var step in steps) await Repository.CheckAsync(["--literal-pathspecs", .. step]).ConfigureAwait(false);
        return true;
    }, _ =>
    {
        if (workbench.Editors.Tabs.FirstOrDefault(tab => tab.Key == $"conflict:{FullPath}") is { } tab) workbench.CloseNow(tab);
        workbench.NotifyFilesChanged();
        workbench.Info($"{Name} の競合を解決し、ステージしました");
    });
}
