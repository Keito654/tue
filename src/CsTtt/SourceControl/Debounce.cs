using CsTtt.App;

namespace CsTtt.SourceControl;

/// <summary>Runs an action on the UI thread once the calls have stopped for a moment. Only the last one runs.</summary>
sealed class Debounce(Workbench workbench, int milliseconds)
{
    int _latest;

    public void Run(Action action)
    {
        var id = Interlocked.Increment(ref _latest);
        _ = Task.Delay(milliseconds).ContinueWith(_ =>
        {
            if (id == Volatile.Read(ref _latest)) workbench.Post(() => { if (id == _latest) action(); });
        }, TaskScheduler.Default);
    }

    public void Cancel() => Interlocked.Increment(ref _latest);
}
