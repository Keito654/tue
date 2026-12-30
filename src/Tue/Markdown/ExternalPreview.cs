using System.Text;
using Tue.App;
using Tue.Editing;
using Tue.Git;
using Tue.Lsp;

namespace Tue.Markdown;

/// <summary>Hands a document to the program of the setting markdown.previewCommand. A program that stays in the foreground ends with tue.</summary>
sealed class ExternalPreview
{
    const string PathMark = "${file}";
    static readonly TimeSpan LongestStop = TimeSpan.FromSeconds(1);

    readonly Workbench _workbench;
    readonly CancellationTokenSource _stop = new();
    Task _running = Task.CompletedTask;

    public ExternalPreview(Workbench workbench)
    {
        _workbench = workbench;
        workbench.Closing += Stop;
        workbench.Killed += Stop;
    }

    public void Open(Document document)
    {
        string[] command = _workbench.Settings.Markdown.PreviewCommand, lines = [.. document.Buffer.Lines];
        string[] args = [.. command.Skip(1).Where(arg => document.Path is not null || !arg.Contains(PathMark)).Select(arg => arg.Replace(PathMark, document.Path))];
        var folder = Path.GetDirectoryName(document.Path) is { } parent && Directory.Exists(parent) ? parent : _workbench.Root;
        _workbench.Info($"{NameOf(command)} でプレビューを開いています");
        var run = Task.Run(() => RunAsync(command, args, folder, lines, _stop.Token));
        _running = Task.WhenAll(_running, run);
        _workbench.Start(() => run, _ => { });
    }

    static async Task<CliResult> RunAsync(string[] command, string[] args, string folder, string[] lines, CancellationToken stop)
    {
        var program = Programs.Find(command[0]) ?? throw new IOException($"{command[0]} を実行できません。インストールするか、設定 markdown.previewCommand を変えてください");
        var result = await Cli.RunAsync(program, folder, args, Encoding.UTF8.GetBytes(string.Join('\n', lines)), stop).ConfigureAwait(false);
        if (result.Ok) return result;
        throw new IOException(result.Error.Trim() is { Length: > 0 } reason ? $"{NameOf(command)} が失敗しました: {reason}" : $"{NameOf(command)} が失敗しました (終了コード {result.ExitCode})");
    }

    static string NameOf(string[] command) => Path.GetFileName(command[0]);

    void Stop()
    {
        _stop.Cancel();
        // tue ends right after this, and what is not stopped by then would stay behind.
        Task.WaitAny([_running], LongestStop);
    }
}
