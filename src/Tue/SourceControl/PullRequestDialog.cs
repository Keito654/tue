using Tue.App;
using Tue.Git;
using Tue.PullRequests;

namespace Tue.SourceControl;

static class PullRequestDialog
{
    public static void Show(Workbench workbench)
    {
        string? repository = null;
        IReadOnlyList<OpenPullRequest> open = [];
        var message = "一覧を読み込んでいます…";
        Picker picker = null!;
        picker = new Picker(workbench, Find)
        {
            Title = "プルリクエストを開く", Placeholder = "番号か URL。ほかの文字は一覧を絞り込みます", Nothing = () => message, Width = 72,
            Entered = text =>
            {
                if (PullRequestAddress.Parse(text) is { } address) Open(address);
                else if (!int.TryParse(text.TrimStart('#'), out var number)) return false;
                else if (repository is not null) Open(new(repository, number));
                else workbench.Error("origin が GitHub のリポジトリではありません。URL を入力してください");
                return true;
            },
        };
        picker.Show();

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
            picker.Refresh();
        }

        void Open(PullRequestAddress address)
        {
            picker.Close();
            PullRequestPanel.Open(workbench, address);
        }

        IReadOnlyList<ListRow> Find(string text)
        {
            var words = text.TrimStart('#').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return [.. from request in open
                       let author = request.Author?.Login ?? "ghost"
                       where words.All(word => $"{request.Number} {request.Title} {author}".Contains(word, StringComparison.OrdinalIgnoreCase))
                       select new ListRow(($"#{request.Number} ", Palette.Accent), (request.IsDraft ? "下書き " : "", Palette.Muted), (request.Title, Palette.Text))
                       {
                           Right = [(author, Palette.Muted)],
                           Open = () => PullRequestPanel.Open(workbench, new(repository!, request.Number)),
                       }];
        }
    }
}
