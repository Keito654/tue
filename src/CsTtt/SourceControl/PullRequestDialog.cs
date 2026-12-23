using CsTtt.App;
using CsTtt.Git;
using CsTtt.PullRequests;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;

namespace CsTtt.SourceControl;

static class PullRequestDialog
{
    public static void Show(Workbench workbench)
    {
        string? repository = null;
        IReadOnlyList<OpenPullRequest> open = [];
        var message = "一覧を読み込んでいます…";
        Dialog dialog = null!;

        var input = new InputBox("番号か URL。ほかの文字は一覧を絞り込みます");
        List<ListRow> rows = [];
        var list = new App.RowList { Count = () => rows.Count, Draw = (buffer, row, area, style) => rows[row].Draw(buffer, area, style), Pressed = (row, e) => { if (e.Button == TerminalMouseButton.Left) OpenRow(row); }, Placeholder = () => message, MinWidth = 72, MinHeight = 12 };
        input.Edited += Filter;
        input.Intercept = e =>
        {
            if (e.Key != TerminalKey.Enter) return list.Move(e.Key);
            var text = input.Value.Trim();
            if (PullRequestAddress.Parse(text) is { } address) Open(address);
            else if (!int.TryParse(text.TrimStart('#'), out var number)) OpenRow(list.Selected);
            else if (repository is not null) Open(new(repository, number));
            else workbench.Error("origin が GitHub のリポジトリではありません。URL を入力してください");
            return true;
        };
        dialog = workbench.Show("プルリクエストを開く", new VStack(input, list).Spacing(1));
        workbench.Focus(input);

        workbench.Start<(string? Repository, string Problem)>(async () =>
        {
            const string unknown = "origin が GitHub のリポジトリではないので、URL を入力してください。";
            try { return (await Cli.RunAsync("git", workbench.Root, ["remote", "get-url", "origin"]).ConfigureAwait(false) is { Ok: true } remote ? PullRequestAddress.RepositoryOf(remote.Text) : null, unknown); }
            catch (IOException e) { return (null, $"{e.Message}。URL を入力すると開けます。"); }
        }, origin =>
        {
            repository = origin.Repository;
            if (repository is null) { Tell(origin.Problem); return; }
            workbench.Start<(IReadOnlyList<OpenPullRequest> Open, string Message)>(async () =>
            {
                try { return await GitHub.ListOpenAsync(repository).ConfigureAwait(false) is { Count: > 0 } found ? (found, "") : ([], $"{repository} に開いているプルリクエストはありません。"); }
                catch (IOException e) { return ([], e.Message); }
            }, found => { open = found.Open; Tell(found.Message); });
        });

        void Tell(string text)
        {
            message = text;
            Filter();
        }

        void Open(PullRequestAddress address)
        {
            dialog.Close();
            PullRequestPanel.Open(workbench, address);
        }

        void OpenRow(int row)
        {
            if (row >= 0) rows[row].Open!();
        }

        void Filter()
        {
            var words = input.Value.TrimStart('#').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            rows = [.. from request in open
                       let author = request.Author?.Login ?? "ghost"
                       where words.All(word => $"{request.Number} {request.Title} {author}".Contains(word, StringComparison.OrdinalIgnoreCase))
                       select new ListRow(($"#{request.Number} ", Palette.Accent), (request.IsDraft ? "下書き " : "", Palette.Muted), (request.Title, Palette.Text))
                       {
                           Right = [(author, Palette.Muted)],
                           Open = () => Open(new(repository!, request.Number)),
                       }];
            list.Select(0);
        }
    }
}
