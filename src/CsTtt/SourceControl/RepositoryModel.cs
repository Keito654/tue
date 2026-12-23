using System.Diagnostics;
using CsTtt.App;
using CsTtt.Git;

namespace CsTtt.SourceControl;

/// <summary>What is known about the open folder.</summary>
abstract record RepositoryState
{
    public sealed record Loading : RepositoryState;
    public sealed record NotARepository : RepositoryState;
    public sealed record Failed(string Reason) : RepositoryState;
    public sealed record Ready(GitRepository Repository, RepositoryStatus Status, string Stamp) : RepositoryState
    {
        public bool IsOutdated => Repository.LocalStamp() + Repository.UpstreamStamp(Status.Upstream) != Stamp;
    }
}

/// <summary>The repository of the open folder: its latest status, and a queue for the commands that change it.</summary>
sealed class RepositoryModel
{
    sealed record Operation(string Name, Func<Task> Work, Action? Then);

    static readonly TimeSpan ProgressDelay = TimeSpan.FromMilliseconds(200);

    readonly Workbench _workbench;
    readonly Queue<Operation> _operations = [];
    long _operationStarted;
    bool _reading;
    bool _readAgain;

    public RepositoryModel(Workbench workbench)
    {
        _workbench = workbench;
        workbench.RootChanged += () => { Show(new RepositoryState.Loading()); Refresh(); };
        workbench.FilesChanged += Refresh;
        workbench.Tick += () => { if (Ready is { IsOutdated: true }) workbench.NotifyFilesChanged(); };
        workbench.Post(Refresh);
    }

    public RepositoryState State { get; private set; } = new RepositoryState.Loading();
    public RepositoryState.Ready? Ready => State as RepositoryState.Ready;

    /// <summary>The state differs from before.</summary>
    public event Action? Changed;

    /// <summary>Reads the status in the background. A request during a read starts one more read after it, so the last result is never older than the last request.</summary>
    public void Refresh()
    {
        if (_reading) { _readAgain = true; return; }
        (_reading, _readAgain) = (true, false);
        var (folder, known) = (_workbench.Root, Ready?.Repository);
        _workbench.Start(() => ReadAsync(folder, known), state =>
        {
            _reading = false;
            if (folder == _workbench.Root) Show(state);
            if (_readAgain) Refresh();
        });
    }

    static async Task<RepositoryState> ReadAsync(string folder, GitRepository? known)
    {
        try
        {
            if ((known ?? await GitRepository.FindAsync(folder).ConfigureAwait(false)) is not { } repository) return new RepositoryState.NotARepository();
            // Taken before reading, so that a change during the read is noticed later.
            var stamp = repository.LocalStamp();
            var status = await repository.StatusAsync().ConfigureAwait(false);
            return new RepositoryState.Ready(repository, status, stamp + repository.UpstreamStamp(status.Upstream));
        }
        catch (Exception e) { return new RepositoryState.Failed(e.Message); }
    }

    void Show(RepositoryState state)
    {
        var same = state is RepositoryState.Ready { Status: var after } && Ready is { Status: var before } ? after.Output == before.Output : state == State;
        State = state;
        if (!same) Changed?.Invoke();
    }

    // ---- Operations ----

    /// <summary>The running operation, once it has taken long enough to be worth showing.</summary>
    public string Progress => _operations.TryPeek(out var running) && Stopwatch.GetElapsedTime(_operationStarted) >= ProgressDelay ? $"{running.Name}を実行中…" : "";

    /// <summary>Runs something that changes the repository. Operations run one after another, because git allows only one at a time.</summary>
    /// <param name="name">Also tells operations apart: the same one is not queued twice.</param>
    /// <param name="then">Runs on the UI thread after success.</param>
    public void Run(string name, Func<Task> work, Action? then = null)
    {
        if (_operations.Any(o => o.Name == name)) { _workbench.Info($"{name}は実行中です"); return; }
        _operations.Enqueue(new(name, work, then));
        if (_operations.Count == 1) RunNext();
    }

    void RunNext()
    {
        var (name, work, then) = _operations.Peek();
        _operationStarted = Stopwatch.GetTimestamp();
        _ = Task.Delay(ProgressDelay + TimeSpan.FromMilliseconds(20)).ContinueWith(_ => _workbench.Post(_workbench.RedrawStatus), TaskScheduler.Default);
        _workbench.Start(async () =>
        {
            try { await work().ConfigureAwait(false); return null; }
            catch (Exception e) { return e.Message; }
        }, error =>
        {
            _operations.Dequeue();
            if (_operations.Count > 0) RunNext();
            _workbench.RedrawStatus();
            _workbench.NotifyFilesChanged();
            if (error is null) then?.Invoke();
            else if (error.Contains('\n')) _workbench.Report($"{name}に失敗しました", error);
            else _workbench.Error($"{name}に失敗しました: {error}");
        });
    }
}
