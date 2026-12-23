using CsTtt.App;
using CsTtt.Editing;

namespace CsTtt.Lsp;

static class ProblemCommands
{
    public static void Register(Workbench workbench, LanguageServers servers)
    {
        workbench.Commands.Add("problems.show", "問題の一覧", "ctrl+l p", Scope.App, Show);
        workbench.Commands.Add("problems.next", "次の問題へ移動", "f8", Scope.Editor, () => Step(1));
        workbench.Commands.Add("problems.prev", "前の問題へ移動", "shift+f8", Scope.Editor, () => Step(-1));
        workbench.AddStatus(new(Count, Show), left: true);

        string Count()
        {
            var (errors, warnings) = (0, 0);
            foreach (var (_, _, problem) in servers.Problems)
            {
                if (problem.Severity == Severity.Error) errors++;
                else if (problem.Severity == Severity.Warning) warnings++;
            }
            return $"{(errors > 0 ? $"エラー {errors}" : "")}  {(warnings > 0 ? $"警告 {warnings}" : "")}".Trim();
        }

        void Show()
        {
            var problems = servers.Problems.Where(found => found.Problem.IsSerious).OrderBy(found => found.Problem.Severity).ThenBy(found => found.Path, StringComparer.Ordinal).ThenBy(found => found.Problem.Span.Start).ToArray();
            if (problems.Length == 0) workbench.Info("問題はありません");
            else Picker.Show(workbench, "問題の一覧", "ファイル名やメッセージで絞り込み", [.. problems.Select(found => workbench.RowOf(new(found.Path, found.Problem.Span), found.Problem.Message, found.Problem.Severity.ColorOf(), () => workbench.OpenFile(found.Path, found.Problem.Span.Start, preview: true)))]);
        }

        void Step(int step)
        {
            var editor = workbench.ActiveEditor!;
            if (editor.GoToProblem(step) is not { } problem) workbench.Info("このファイルに問題はありません");
            else if (problem.Severity == Severity.Error) workbench.Error(problem.Message);
            else workbench.Info(problem.Message);
        }
    }

    /// <summary>A path as the user should see it: inside the open folder without that folder.</summary>
    public static string Shown(this Workbench workbench, string path) => Path.GetRelativePath(workbench.Root, path) is var inside && inside.StartsWith("..", StringComparison.Ordinal) ? path : inside;

    /// <summary>A row of a <see cref="Picker"/> for a place in a file.</summary>
    public static ListRow RowOf(this Workbench workbench, Location place, string text, XenoAtom.Terminal.UI.Color color, Action open)
    {
        return new(($"{workbench.Shown(place.Path)}:{place.Span.Start.Line + 1}  ", Palette.Text), (text.ReplaceLineEndings(" "), color)) { Open = open };
    }
}
