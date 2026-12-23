using CsTtt.App;
using CsTtt.Git;
using CsTtt.PullRequests;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;

namespace CsTtt.SourceControl;

/// <summary>Asks which pull request to open: a number, a URL, or one of the open ones of the repository at "origin".</summary>
static class PullRequestDialog
{
    public static void Show(Workbench workbench)
    {
        string? repository = null;
        IReadOnlyList<OpenPullRequest> open = [];
        var message = "一覧を読み込んでいます…";
        Dialog dialog = null!;

        var input = new InputBox("番号か URL。ほかの文字は一覧を絞り込みます");
        var list = new RowList(Rows, driven: true) { MinWidth = 72, MinHeight = 12 };
        input.Edited += () => { list.Refresh(); list.Select(0); };
        input.Intercept = e =>
        {
            if (e.Key != TerminalKey.Enter) return list.OnKey(e);
            var text = input.Value.Trim();
            if (PullRequestAddress.Parse(text) is { } address) Open(address);
            else if (!int.TryParse(text.TrimStart('#'), out var number)) return list.OnKey(e);
            else if (repository is not null) Open(new(repository, number));
            else workbench.Error("origin が GitHub のリポジトリではありません。URL を入力してください");
            return true;
        };
        dialog = workbench.Show("プルリクエストを開く", new VStack(input, list).Spacing(1));
        workbench.Focus(input);
        list.Select(0);

        workbench.Start(() => Cli.RunAsync("git", workbench.Root, ["remote", "get-url", "origin"]), remote =>
        {
            repository = remote.Ok ? PullRequestAddress.RepositoryOf(remote.Text) : null;
            if (repository is null) { Tell("origin が GitHub のリポジトリではないので、URL を入力してください。"); return; }
            workbench.Start<(IReadOnlyList<OpenPullRequest> Open, string Message)>(async () =>
            {
                try { return await GitHub.ListOpenAsync(repository).ConfigureAwait(false) is { Count: > 0 } found ? (found, "") : ([], $"{repository} に開いているプルリクエストはありません。"); }
                catch (IOException e) { return ([], e.Message); }
            }, found => { open = found.Open; Tell(found.Message); });
        });

        void Tell(string text)
        {
            message = text;
            list.Refresh();
            list.Select(0);
        }

        void Open(PullRequestAddress address)
        {
            dialog.Close();
            PullRequestPanel.Open(workbench, address);
        }

        List<ListRow> Rows(int width)
        {
            if (message.Length > 0) return [.. TextWrap.Lines(message, width).Select(line => new ListRow((line, Palette.Muted)))];
            var words = input.Value.TrimStart('#').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return [.. from request in open
                       let author = request.Author?.Login ?? "ghost"
                       where words.All(word => $"{request.Number} {request.Title} {author}".Contains(word, StringComparison.OrdinalIgnoreCase))
                       select new ListRow(($"#{request.Number} ", Palette.Accent), (request.IsDraft ? "下書き " : "", Palette.Muted), (request.Title, Palette.Text))
                       {
                           Right = [(author, Palette.Muted)],
                           Open = () => Open(new(repository!, request.Number)),
                       }];
        }
    }
}
