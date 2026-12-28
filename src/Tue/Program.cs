using System.Text;
using Tue.App;
using Tue.Files;
using Tue.Lsp;
using Tue.Settings;
using Tue.Text;

if (args is [LspDaemon.DaemonArgument]) return LspDaemon.Run();

const string help = """
    使い方: tue [オプション] [フォルダ | ファイル[:行[:列]]]...

      フォルダ            サイドバーに表示するフォルダ (省略時は現在のフォルダ)
      ファイル[:行[:列]]  開くファイル
      https://github.com/<所有者>/<リポジトリ>/pull/<番号>
                          開くプルリクエスト (gh コマンドが必要)
      --reuse, -r         既に開いている画面があればそこに開く
      --new-window, -n    新しい画面で開く
      --config <ファイル> 使用する settings.json
      --version           バージョンを表示
      --help              この説明を表示
    """;

static void UseUtf8Output()
{
    try { Console.OutputEncoding = new UTF8Encoding(false); }
    catch (IOException) { }
}

string? config = null;
var (reuseFlag, newWindowFlag) = (false, false);
var targets = new List<string>();
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--help" or "-h": UseUtf8Output(); Console.WriteLine(help); return 0;
        case "--version": UseUtf8Output(); Console.WriteLine($"tue {HelpFeature.Version}"); return 0;
        case "--reuse" or "-r": reuseFlag = true; break;
        case "--new-window" or "-n": newWindowFlag = true; break;
        case "--config" when i + 1 < args.Length && args[i + 1].Length > 0: config = FileNames.ExpandHome(args[++i]); break;
        case "": UseUtf8Output(); Console.Error.WriteLine($"ファイル名が空です\n\n{help}"); return 2;
        case ['-', ..]: UseUtf8Output(); Console.Error.WriteLine($"不明なオプション、または値がありません: {args[i]}\n\n{help}"); return 2;
        default: targets.Add(FileNames.ExpandHome(args[i])); break;
    }
}

var settingsPath = config ?? SettingsFile.DefaultPath;
var folder = targets.FirstOrDefault(Directory.Exists);
string currentDirectory;
try { currentDirectory = Directory.GetCurrentDirectory(); }
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    if (folder is null || !Path.IsPathFullyQualified(folder))
    {
        UseUtf8Output();
        Console.Error.WriteLine($"現在のフォルダを開けません: {e.Message}");
        return 1;
    }
    currentDirectory = folder;
}
var shouldReuse = SingleInstance.ShouldReuse(reuseFlag, newWindowFlag, () => SettingsFile.Load(settingsPath).Settings?.Editor.ReuseWindow == true, targets.Count);
if (shouldReuse && SingleInstance.TryOpenInExisting(settingsPath, currentDirectory, targets))
    return 0;

var root = Path.GetFullPath(folder ?? currentDirectory);
var workbench = new Workbench(root, settingsPath) { SharedLsp = LspDaemon.ConnectAsync };
Features.Register(workbench);
using var instance = SingleInstance.Host(workbench);
workbench.Post(() =>
{
    foreach (var target in targets.Where(t => t != folder)) Features.Open(workbench, target);
});
try
{
    workbench.Run();
    return 0;
}
catch (Exception e)
{
    UseUtf8Output();
    Console.Error.WriteLine($"tue は予期しないエラーで終了しました: {e}");
    foreach (var path in workbench.SaveRecovery()) Console.Error.WriteLine($"保存していない内容を書き出しました: {path}");
    return 1;
}
