using System.Globalization;
using Tue.App;
using Tue.Editing;
using Tue.Files;

namespace Tue.Markdown;

sealed class BrowserPreview
{
    readonly Workbench _workbench;
    readonly Dictionary<Document, (string Id, Action OnChanged)> _entries = [];
    readonly HashSet<Document> _pending = [];
    BrowserPreviewServer? _server;
    int _nextId;
    bool _subscribedWorkbench;
    bool _closed;

    public BrowserPreview(Workbench workbench) => _workbench = workbench;

    public void Open(Document document)
    {
        if (_closed) return;
        var server = _server ??= new BrowserPreviewServer(_workbench.Root);
        if (!_subscribedWorkbench)
        {
            _subscribedWorkbench = true;
            _workbench.ThemeChanged += RefreshAll;
            _workbench.Closing += Close;
            _workbench.Killed += StopServer;
        }

        var id = Track(document);
        Publish(server, document, id);
        var url = server.UrlOf(id);
        _workbench.Start(async () =>
        {
            await (_workbench.OpenUrl ?? BrowserLauncher.OpenAsync)(url).ConfigureAwait(false);
            return url;
        }, _ => _workbench.Info("ブラウザでプレビューを開きました"));
    }

    string Track(Document document)
    {
        if (_entries.TryGetValue(document, out var existing)) return existing.Id;

        string? reusedId = null;
        if (document.Path is { } path)
        {
            foreach (var (oldDoc, (oldId, oldHandler)) in _entries)
            {
                if (oldDoc.Path is { } oldPath && FileNames.IsSame(oldPath, path) && !_workbench.Editors.Tabs.Any(t => t.Document == oldDoc))
                {
                    oldDoc.Changed -= oldHandler;
                    _entries.Remove(oldDoc);
                    reusedId = oldId;
                    break;
                }
            }
        }

        var id = reusedId ?? (++_nextId).ToString(CultureInfo.InvariantCulture);
        Action onChanged = () => SchedulePublish(document);
        document.Changed += onChanged;
        _entries[document] = (id, onChanged);
        return id;
    }

    void SchedulePublish(Document document)
    {
        if (_closed || !_pending.Add(document)) return;
        _workbench.Post(() =>
        {
            _pending.Remove(document);
            if (!_closed && _server is { } server && _entries.TryGetValue(document, out var entry))
                Publish(server, document, entry.Id);
        });
    }

    void RefreshAll()
    {
        if (_server is not { } server) return;
        foreach (var (document, (id, _)) in _entries) Publish(server, document, id);
    }

    static void Publish(BrowserPreviewServer server, Document document, string id)
    {
        var baseDir = document.Path is { } path && Path.IsPathRooted(path) ? Path.GetDirectoryName(path) : null;
        server.Set(id, new PreviewSnapshot(document.Title, baseDir, [.. document.Buffer.Lines], document.IsDirty, IsDarkTheme()));
    }

    static bool IsDarkTheme()
    {
        var bg = Palette.Source["default.bg"];
        if (bg.Length != 7 || bg[0] != '#') return true;
        var r = Convert.ToByte(bg[1..3], 16);
        var g = Convert.ToByte(bg[3..5], 16);
        var b = Convert.ToByte(bg[5..7], 16);
        return 0.299 * r + 0.587 * g + 0.114 * b < 128;
    }

    void Close()
    {
        if (_closed) return;
        _closed = true;
        foreach (var (document, (_, onChanged)) in _entries) document.Changed -= onChanged;
        _entries.Clear();
        _pending.Clear();
        if (_subscribedWorkbench)
        {
            _workbench.ThemeChanged -= RefreshAll;
            _workbench.Closing -= Close;
            _workbench.Killed -= StopServer;
        }
        StopServer();
    }

    void StopServer() => Interlocked.Exchange(ref _server, null)?.Dispose();
}
