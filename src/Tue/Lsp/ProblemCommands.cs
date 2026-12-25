using Tue.App;
using Tue.Editing;

namespace Tue.Lsp;

static class ProblemCommands
{
    public static void Register(Workbench workbench, LanguageServers servers)
    {
        workbench.Commands.Add("problems.next", "次の問題へ移動", "f8|alt+f8", Scope.Editor, () => Step(1));
        workbench.Commands.Add("problems.prev", "前の問題へ移動", "shift+f8|shift+alt+f8", Scope.Editor, () => Step(-1));
        PlacesPanel panel = null!;
        panel = new PlacesPanel(workbench, "problems", "問題", "問題はありません") { Shown = Fill };
        workbench.BottomPanels.Add(panel);
        workbench.Commands.Add("panel.problems", "問題のパネル", "ctrl+shift+m|shift+cmd+m|ctrl+k shift+m", Scope.App, Toggle);
        workbench.AddStatus(new(Count, Toggle), left: true);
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

        void Fill() => panel.Show([.. servers.Problems.Where(found => found.Problem.IsSerious).OrderBy(found => found.Problem.Severity).ThenBy(found => found.Path, StringComparer.Ordinal).ThenBy(found => found.Problem.Span.Start)
            .Select(found => workbench.RowOf(new(found.Path, found.Problem.Span), found.Problem.Message, found.Problem.Severity.ColorOf(), () => workbench.OpenFile(found.Path, found.Problem.Span.Start, preview: true)))]);

        void Toggle()
        {
            if (workbench.IsBottomPanelVisible && panel.FocusTarget.HasFocus) workbench.ShowBottomPanel(false);
            else workbench.ShowPanel(panel);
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
