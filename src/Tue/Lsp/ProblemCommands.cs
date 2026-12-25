using Tue.App;
using Tue.Editing;

namespace Tue.Lsp;

static class ProblemCommands
{
    public static void Register(Workbench workbench, LanguageServers servers)
    {
        workbench.Commands.Add("problems.show", "問題の一覧", "ctrl+shift+m|shift+cmd+m|ctrl+k shift+m", Scope.App, Show);
        workbench.Commands.Add("problems.next", "次の問題へ移動", "f8|alt+f8", Scope.Editor, () => Step(1));
        workbench.Commands.Add("problems.prev", "前の問題へ移動", "shift+f8|shift+alt+f8", Scope.Editor, () => Step(-1));
        workbench.AddStatus(new(Count, Show), left: true);
        PlacesPanel panel = null!;
        panel = new PlacesPanel(workbench, "problems", "問題", "問題はありません") { Shown = Fill };
        workbench.BottomPanels.Add(panel);
        workbench.Commands.Add("panel.problems", "問題のパネル", null, Scope.App, () => workbench.ShowPanel(panel));
        servers.ProblemsChanged += () => { if (panel.IsShown) Fill(); };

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

        ListRow[] Rows() => [.. servers.Problems.Where(found => found.Problem.IsSerious).OrderBy(found => found.Problem.Severity).ThenBy(found => found.Path, StringComparer.Ordinal).ThenBy(found => found.Problem.Span.Start)
            .Select(found => workbench.RowOf(new(found.Path, found.Problem.Span), found.Problem.Message, found.Problem.Severity.ColorOf(), () => workbench.OpenFile(found.Path, found.Problem.Span.Start, preview: true)))];

        void Fill() => panel.Show(Rows());

        void Show()
        {
            if (Rows() is { Length: > 0 } rows) Picker.Show(workbench, "問題の一覧", "ファイル名やメッセージで絞り込み", rows);
            else workbench.Info("問題はありません");
        }

        void Step(int step)
        {
            var editor = workbench.ActiveEditor!;
            if (editor.GoToProblem(step) is not { } problem) workbench.Info("このファイルに問題はありません");
            else if (problem.Severity == Severity.Error) workbench.Error(problem.Message);
            else workbench.Info(problem.Message);
        }
    }

    public static string Shown(this Workbench workbench, string path) => Path.GetRelativePath(workbench.Root, path) is var inside && inside.StartsWith("..", StringComparison.Ordinal) ? path : inside;

    public static ListRow RowOf(this Workbench workbench, Location place, string text, Tone color, Action open)
    {
        return new(($"{workbench.Shown(place.Path)}:{place.Span.Start.Line + 1}  ", Palette.Text), (text.ReplaceLineEndings(" "), color)) { Open = open };
    }
}
