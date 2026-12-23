using CsTtt.App;

namespace CsTtt.SourceControl;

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
