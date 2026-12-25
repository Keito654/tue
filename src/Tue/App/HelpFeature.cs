using System.Reflection;
using System.Runtime.InteropServices;
using Tue.Editing;
using Tue.Markdown;

namespace Tue.App;

static class HelpFeature
{
    public static string Version => Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);

    public static void Register(Workbench workbench)
    {
        workbench.Commands.Add("help.reference", "リファレンス", null, Scope.App, () =>
        {
            using var file = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("reference.md")!);
            workbench.OpenTab(new PreviewTab(workbench, Document.FromText("リファレンス", "reference.md", file.ReadToEnd().ReplaceLineEndings("\n").Split('\n'), workbench.Settings, workbench.Post)));
        });
        workbench.Commands.Add("about", "バージョン情報", null, Scope.App, () => workbench.Report("tue", $"""
            バージョン {Version}
            {RuntimeInformation.RuntimeIdentifier}、{RuntimeInformation.FrameworkDescription}
            キーの送り方: {Stroke.EncodingOf(workbench.Focused?.App) switch { KeyEncoding.Kitty => "kitty keyboard protocol", KeyEncoding.Windows => "Windows", _ => "従来の端末" }}
            設定: {workbench.SettingsPath}
            """));
    }
}
