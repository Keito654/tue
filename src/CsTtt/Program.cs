using System.Reflection;
using System.Text;
using CsTtt.App;
using CsTtt.Files;
using CsTtt.Settings;
using CsTtt.Text;

const string help = """
    使い方: cs-ttt [オプション] [フォルダ | ファイル[:行[:列]]]...

      フォルダ            サイドバーに表示するフォルダ (省略時は現在のフォルダ)
      ファイル[:行[:列]]  開くファイル
      https://github.com/<所有者>/<リポジトリ>/pull/<番号>
                          開くプルリクエスト (gh コマンドが必要)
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
var targets = new List<string>();
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--help" or "-h": UseUtf8Output(); Console.WriteLine(help); return 0;
        case "--version": UseUtf8Output(); Console.WriteLine($"cs-ttt {Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)}"); return 0;
        case "--config" when i + 1 < args.Length && args[i + 1].Length > 0: config = FileNames.ExpandHome(args[++i]); break;
        case "": UseUtf8Output(); Console.Error.WriteLine($"ファイル名が空です\n\n{help}"); return 2;
        case ['-', ..]: UseUtf8Output(); Console.Error.WriteLine($"不明なオプション、または値がありません: {args[i]}\n\n{help}"); return 2;
        default: targets.Add(FileNames.ExpandHome(args[i])); break;
    }
}

var folder = targets.FirstOrDefault(Directory.Exists);
string root;
try { root = Path.GetFullPath(folder ?? Directory.GetCurrentDirectory()); }
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    UseUtf8Output();
    Console.Error.WriteLine($"現在のフォルダを開けません: {e.Message}");
    return 1;
}
var workbench = new Workbench(root, config ?? SettingsFile.DefaultPath);
Features.Register(workbench);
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
    Console.Error.WriteLine($"cs-ttt は予期しないエラーで終了しました: {e}");
    foreach (var path in workbench.SaveRecovery()) Console.Error.WriteLine($"保存していない内容を書き出しました: {path}");
    return 1;
}
