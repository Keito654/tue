using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tue.Markdown;

namespace Tue.Tests.Markdown;

[TestClass]
public class BrowserPreviewTests
{
    static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false });

    static (TestApp App, List<string> Opened) CreateApp(params (string Path, string Text)[] files)
    {
        var app = new TestApp(files);
        var opened = new List<string>();
        app.Workbench.OpenUrl = url =>
        {
            lock (opened) opened.Add(url);
            return Task.CompletedTask;
        };
        return (app, opened);
    }

    static string OpenBrowserPreview(TestApp app, List<string> opened, int expectedCount = 1)
    {
        app.Press("ctrl+k shift+b");
        app.WaitFor(() => { lock (opened) return opened.Count >= expectedCount; }, "browser preview launch");
        app.WaitFor(() => app.Screen.Contains("ブラウザでプレビューを開きました"), "browser preview status");
        lock (opened) return opened[expectedCount - 1];
    }

    static string ApiUrlFrom(string previewUrl)
    {
        var uri = new Uri(previewUrl);
        var segments = uri.AbsolutePath.Trim('/').Split('/');
        return $"{uri.Scheme}://{uri.Authority}/{segments[0]}/api/preview/{segments[2]}";
    }

    static string AssetUrlFrom(string previewUrl, string assetName)
    {
        var uri = new Uri(previewUrl);
        var token = uri.AbsolutePath.Trim('/').Split('/')[0];
        return $"{uri.Scheme}://{uri.Authority}/{token}/assets/{assetName}";
    }

    static HttpResponseMessage Get(string url) => Http.GetAsync(url).GetAwaiter().GetResult();
    static string ReadString(HttpResponseMessage response) => response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
    static byte[] ReadBytes(HttpResponseMessage response) => response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();

    [TestMethod]
    public void Renders_github_markdown_features_html_tags_and_mermaid()
    {
        var markdown = """
            ---
            title: 設計書
            # comment line
            author: <Alice>
            ---

            # Hello World

            ~~struck~~ and https://example.com/docs and footnote[^1].

            | Name | Count |
            | :--- | ---: |
            | Apple | 12 |

            - [x] Done
            - [ ] Todo

            > [!NOTE]
            > Note body

            > [!TIP]
            > Tip body

            > [!IMPORTANT]
            > Important body

            > [!WARNING]
            > Warning body

            > [!CAUTION]
            > Caution body

            <details open><summary>詳細</summary><p align="center">中央<br><kbd>Ctrl</kbd> H<sub>2</sub>O x<sup>2</sup> <mark>強調</mark></p></details>
            <table><tr><td>raw cell</td></tr></table>
            <img src="./a.png" width="200">

            ```mermaid
            graph TD
              A["Start<br/>Node"] --> B["End"]
            ```

            [^1]: Footnote body
            """;

        var html = MarkdownHtml.RenderBody(markdown);

        Assert.Contains("<table class=\"yaml-frontmatter\"><thead><tr><th>title</th><th>author</th></tr></thead><tbody><tr><td>設計書</td><td>&lt;Alice&gt;</td></tr></tbody></table>", html);
        Assert.DoesNotContain("# comment line", html);
        Assert.Contains("<h1 id=\"hello-world\">Hello World</h1>", html);
        Assert.Contains("<del>struck</del>", html);
        Assert.Contains("<a href=\"https://example.com/docs\">https://example.com/docs</a>", html);
        Assert.Contains("<table>", html);
        Assert.Contains("<th style=\"text-align: left;\">Name</th>", html);
        Assert.Contains("<th style=\"text-align: right;\">Count</th>", html);
        Assert.Contains("<td style=\"text-align: left;\">Apple</td>", html);
        Assert.Contains("<td style=\"text-align: right;\">12</td>", html);
        Assert.Contains("type=\"checkbox\"", html);
        Assert.Contains("checked=\"checked\"", html);

        foreach (var (kind, label) in (ReadOnlySpan<(string, string)>)[
            ("note", "Note"), ("tip", "Tip"), ("important", "Important"), ("warning", "Warning"), ("caution", "Caution")])
        {
            Assert.Contains($"class=\"markdown-alert markdown-alert-{kind}\"", html);
            Assert.Contains("<p class=\"markdown-alert-title\"><svg ", html);
            Assert.Contains($">{label}</p>", html);
            Assert.Contains($"<p>{label} body</p>", html);
        }

        Assert.Contains("class=\"footnotes\"", html);
        Assert.Contains("Footnote body", html);

        Assert.Contains("<details open><summary>詳細</summary>", html);
        Assert.Contains("<p align=\"center\">中央<br><kbd>Ctrl</kbd> H<sub>2</sub>O x<sup>2</sup> <mark>強調</mark></p>", html);
        Assert.Contains("<table><tr><td>raw cell</td></tr></table>", html);
        Assert.Contains("<img src=\"./a.png\" width=\"200\">", html);

        Assert.Contains("<pre><code class=\"language-mermaid\">", html);
        Assert.Contains("A[&quot;Start&lt;br/&gt;Node&quot;] --&gt; B[&quot;End&quot;]", html);
    }

    [TestMethod]
    public void Deeply_nested_markdown_falls_back_to_escaped_source()
    {
        var deep = new string('>', 5000) + " <script>alert(1)</script>";
        var html = MarkdownHtml.RenderBody(deep);
        Assert.StartsWith("<pre><code>", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
    }

    [TestMethod]
    public void Page_shell_isolates_raw_html_in_escaped_json_and_links_all_assets()
    {
        var payload = new PreviewPayload("doc</script>.md", true, "dark", "<p>hi</p></script><script>alert(1)</script>");
        var page = MarkdownHtml.RenderPage(payload, "/tok123", "/tok123/api/preview/1", "nonce456");

        Assert.Contains("<html lang=\"ja\" data-theme=\"dark\">", page);
        Assert.Contains("<article id=\"markdown-body\" class=\"markdown-body\"></article>", page);
        Assert.Contains("<script id=\"initial-payload\" type=\"application/json\" nonce=\"nonce456\">", page);
        Assert.Contains("<script nonce=\"nonce456\">", page);
        Assert.Contains("id=\"sync-button\"", page);
        Assert.Contains("<span>同期</span>", page);
        Assert.Contains("id=\"dirty-badge\"", page);
        Assert.DoesNotContain("alert(1)</script>", page);

        foreach (var asset in (string[])[
            "github-markdown-light.css", "github-markdown-dark.css",
            "hljs-github.min.css", "hljs-github-dark.min.css",
            "purify.min.js", "highlight.min.js"])
        {
            Assert.Contains($"/tok123/assets/{asset}", page);
        }

        Assert.Contains("id=\"md-theme-light\" rel=\"stylesheet\" href=\"/tok123/assets/github-markdown-light.css\" disabled", page);
        Assert.DoesNotContain("id=\"md-theme-dark\" rel=\"stylesheet\" href=\"/tok123/assets/github-markdown-dark.css\" disabled", page);

        var match = Regex.Match(page, "<script id=\"initial-payload\" type=\"application/json\" nonce=\"nonce456\">(.*?)</script>", RegexOptions.Singleline);
        Assert.IsTrue(match.Success);
        var parsed = JsonSerializer.Deserialize(match.Groups[1].Value, PreviewJson.Default.PreviewPayload);
        Assert.IsNotNull(parsed);
        Assert.AreEqual(payload.Title, parsed.Title);
        Assert.AreEqual(payload.Dirty, parsed.Dirty);
        Assert.AreEqual(payload.Theme, parsed.Theme);
        Assert.AreEqual(payload.Html, parsed.Html);
    }

    [TestMethod]
    [DataRow("file:///etc/passwd")]
    [DataRow("javascript:alert(1)")]
    [DataRow("https://example.com/")]
    [DataRow("not-a-url")]
    public async Task Launcher_rejects_non_loopback_or_non_http_urls(string url)
    {
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => BrowserLauncher.OpenAsync(url));
    }

    [TestMethod]
    [DataRow("a.md", true)]
    [DataRow("b.MARKDOWN", true)]
    [DataRow("c.txt", false)]
    [DataRow(null, false)]
    public void Shortcut_opens_only_for_markdown_sources(string? file, bool expectedOpen)
    {
        var (app, opened) = CreateApp((file ?? "placeholder.txt", "# Title"));
        using (app)
        {
            if (file is not null) app.Open(file);
            app.Press("ctrl+k shift+b");
            if (expectedOpen)
            {
                app.WaitFor(() => { lock (opened) return opened.Count == 1; }, "browser preview url");
                app.WaitFor(() => app.Screen.Contains("ブラウザでプレビューを開きました"), "status message");
            }
            else
            {
                Assert.Contains("Markdown のファイル", app.Screen);
                lock (opened) Assert.IsEmpty(opened);
            }
        }
    }

    [TestMethod]
    public void Opens_from_untitled_document_and_from_tui_preview_tab()
    {
        var (app, opened) = CreateApp(("a.md", "# From TUI"));
        using (app)
        {
            app.Press("ctrl+n");
            app.Type("# 無題の見出し");
            var untitledUrl = OpenBrowserPreview(app, opened, 1);
            using var untitledRes = Get(ApiUrlFrom(untitledUrl));
            var untitledPayload = JsonSerializer.Deserialize(ReadString(untitledRes), PreviewJson.Default.PreviewPayload)!;
            Assert.Contains("無題の見出し", untitledPayload.Html);
            Assert.IsTrue(untitledPayload.Dirty);

            app.Open("a.md");
            app.Press("ctrl+k shift+v");
            app.WaitFor(() => app.Screen.Contains("a.md (プレビュー)"), "tui preview");
            var previewUrl = OpenBrowserPreview(app, opened, 2);
            using var previewRes = Get(ApiUrlFrom(previewUrl));
            var previewPayload = JsonSerializer.Deserialize(ReadString(previewRes), PreviewJson.Default.PreviewPayload)!;
            Assert.AreEqual("a.md", previewPayload.Title);
            Assert.Contains("From TUI", previewPayload.Html);
        }
    }

    [TestMethod]
    public void Serves_page_with_fresh_csp_nonce_and_all_embedded_assets()
    {
        var (app, opened) = CreateApp(("a.md", "# タイトル\n\n```csharp\nint x = 1;\n```"));
        using (app)
        {
            app.Open("a.md");
            var url = OpenBrowserPreview(app, opened);

            using var first = Get(url);
            Assert.AreEqual(HttpStatusCode.OK, first.StatusCode);
            Assert.AreEqual("text/html", first.Content.Headers.ContentType?.MediaType);
            Assert.AreEqual("utf-8", first.Content.Headers.ContentType?.CharSet);
            Assert.AreEqual("no-store", first.Headers.CacheControl?.ToString());
            Assert.AreEqual("nosniff", first.Headers.GetValues("X-Content-Type-Options").Single());

            var firstCsp = first.Headers.GetValues("Content-Security-Policy").Single();
            var nonceMatch = Regex.Match(firstCsp, "'nonce-([0-9a-f]{32})'");
            Assert.IsTrue(nonceMatch.Success, firstCsp);
            var firstNonce = nonceMatch.Groups[1].Value;
            Assert.Contains("https://cdn.jsdelivr.net", firstCsp);
            Assert.Contains("connect-src 'self'", firstCsp);
            Assert.Contains("frame-ancestors 'none'", firstCsp);

            var html = ReadString(first);
            Assert.Contains($"<script id=\"initial-payload\" type=\"application/json\" nonce=\"{firstNonce}\">", html);
            Assert.Contains($"<script nonce=\"{firstNonce}\">", html);

            using var second = Get(url);
            var secondCsp = second.Headers.GetValues("Content-Security-Policy").Single();
            var secondNonce = Regex.Match(secondCsp, "'nonce-([0-9a-f]{32})'").Groups[1].Value;
            Assert.AreNotEqual(firstNonce, secondNonce);

            using var head = Http.Send(new HttpRequestMessage(HttpMethod.Head, url));
            Assert.AreEqual(HttpStatusCode.OK, head.StatusCode);
            Assert.IsTrue(head.Content.Headers.ContentLength > 0);
            Assert.IsEmpty(ReadBytes(head));

            foreach (var (asset, mediaType) in (ReadOnlySpan<(string, string)>)[
                ("github-markdown-light.css", "text/css"),
                ("github-markdown-dark.css", "text/css"),
                ("hljs-github.min.css", "text/css"),
                ("hljs-github-dark.min.css", "text/css"),
                ("purify.min.js", "text/javascript"),
                ("highlight.min.js", "text/javascript")])
            {
                using var res = Get(AssetUrlFrom(url, asset));
                Assert.AreEqual(HttpStatusCode.OK, res.StatusCode, asset);
                Assert.AreEqual(mediaType, res.Content.Headers.ContentType?.MediaType, asset);
                Assert.AreEqual("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single(), asset);
                Assert.IsNotEmpty(ReadBytes(res), asset);
            }

            using var missingAsset = Get(AssetUrlFrom(url, "does-not-exist.js"));
            Assert.AreEqual(HttpStatusCode.NotFound, missingAsset.StatusCode);
        }
    }

    [TestMethod]
    public void Api_reflects_unsaved_edits_saves_and_theme_switches()
    {
        var (app, opened) = CreateApp(("a.md", "初期本文"));
        using (app)
        {
            app.Open("a.md");
            var url = OpenBrowserPreview(app, opened);
            var apiUrl = ApiUrlFrom(url);

            PreviewPayload Fetch()
            {
                using var res = Get(apiUrl);
                Assert.AreEqual(HttpStatusCode.OK, res.StatusCode);
                Assert.AreEqual("application/json", res.Content.Headers.ContentType?.MediaType);
                Assert.AreEqual("no-store", res.Headers.CacheControl?.ToString());
                return JsonSerializer.Deserialize(ReadString(res), PreviewJson.Default.PreviewPayload)!;
            }

            var initial = Fetch();
            Assert.IsFalse(initial.Dirty);
            Assert.AreEqual("dark", initial.Theme);
            Assert.Contains("初期本文", initial.Html);

            app.Type("追記 ");
            var edited = Fetch();
            Assert.IsTrue(edited.Dirty);
            Assert.Contains("追記 初期本文", edited.Html);

            app.Press("ctrl+s");
            var saved = Fetch();
            Assert.IsFalse(saved.Dirty);

            app.Write(".settings/settings.json", """{ "theme": "default-light" }""");
            app.Workbench.ChangeSettings();
            var light = Fetch();
            Assert.AreEqual("light", light.Theme);

            app.Write(".settings/settings.json", """{ "theme": "dracula" }""");
            app.Workbench.ChangeSettings();
            var dark = Fetch();
            Assert.AreEqual("dark", dark.Theme);
        }
    }

    [TestMethod]
    public void Serves_relative_images_and_blocks_traversal_and_non_images()
    {
        var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x00 };
        var (app, opened) = CreateApp(("docs/a.md", "![p](./pic.png)"), ("docs/secret.txt", "secret"));
        var outsideDir = Directory.CreateTempSubdirectory("tue-outside-").FullName;
        var outsidePng = Path.Combine(outsideDir, "secret.png");
        try
        {
            File.WriteAllBytes(app.PathOf("docs/pic.png"), pngBytes);
            File.WriteAllBytes(outsidePng, pngBytes);
            var linkPath = app.PathOf("docs/escape.png");
            var createdLink = false;
            try
            {
                File.CreateSymbolicLink(linkPath, outsidePng);
                createdLink = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

            using (app)
            {
                app.Open("docs/a.md");
                var url = OpenBrowserPreview(app, opened);

                using var img = Get(url + "pic.png");
                Assert.AreEqual(HttpStatusCode.OK, img.StatusCode);
                Assert.AreEqual("image/png", img.Content.Headers.ContentType?.MediaType);
                Assert.AreEqual("sandbox", img.Headers.GetValues("Content-Security-Policy").Single());
                Assert.AreEqual("nosniff", img.Headers.GetValues("X-Content-Type-Options").Single());
                Assert.AreEqual("no-store", img.Headers.CacheControl?.ToString());
                CollectionAssert.AreEqual(pngBytes, ReadBytes(img));

                using var txt = Get(url + "secret.txt");
                Assert.AreEqual(HttpStatusCode.NotFound, txt.StatusCode);

                using var encodedTraversal = Get(url + "%2e%2e/%2e%2e/secret.png");
                Assert.AreEqual(HttpStatusCode.NotFound, encodedTraversal.StatusCode);

                var uri = new Uri(url);
                var rawStatus = SendRawRequest(uri.Port, $"GET {uri.AbsolutePath}../secret.png HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");
                Assert.StartsWith("HTTP/1.1 404 ", rawStatus);

                if (createdLink)
                {
                    using var escaped = Get(url + "escape.png");
                    Assert.AreEqual(HttpStatusCode.NotFound, escaped.StatusCode);
                }
            }
        }
        finally
        {
            try { Directory.Delete(outsideDir, recursive: true); } catch (IOException) { }
        }
    }

    [TestMethod]
    public void Enforces_token_method_and_trailing_slash_redirect()
    {
        var (app, opened) = CreateApp(("a.md", "# Test"));
        using (app)
        {
            app.Open("a.md");
            var url = OpenBrowserPreview(app, opened);
            var uri = new Uri(url);
            var segments = uri.AbsolutePath.Trim('/').Split('/');
            var id = segments[2];

            var badTokenUrl = $"{uri.Scheme}://{uri.Authority}/{"0".PadLeft(32, '0')}/preview/{id}/";
            using var wrongToken = Get(badTokenUrl);
            Assert.AreEqual(HttpStatusCode.NotFound, wrongToken.StatusCode);

            using var post = Http.PostAsync(url, new StringContent("")).GetAwaiter().GetResult();
            Assert.AreEqual(HttpStatusCode.MethodNotAllowed, post.StatusCode);
            CollectionAssert.AreEquivalent(new[] { "GET", "HEAD" }, post.Content.Headers.Allow.ToArray());

            using var noRedirect = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
            using var redirect = noRedirect.GetAsync(url.TrimEnd('/')).GetAwaiter().GetResult();
            Assert.AreEqual(HttpStatusCode.Found, redirect.StatusCode);
            Assert.AreEqual(uri.AbsolutePath, redirect.Headers.Location?.ToString());
        }
    }

    [TestMethod]
    public void Reuses_url_for_same_document_and_stops_server_on_quit()
    {
        var (app, opened) = CreateApp(("a.md", "# First"));
        string url;
        using (app)
        {
            app.Open("a.md");
            url = OpenBrowserPreview(app, opened, 1);
            var secondUrl = OpenBrowserPreview(app, opened, 2);
            Assert.AreEqual(url, secondUrl);

            app.Press("ctrl+w");
            app.Open("a.md");
            var reopenedUrl = OpenBrowserPreview(app, opened, 3);
            Assert.AreEqual(url, reopenedUrl);
        }

        Assert.Throws<HttpRequestException>(() => Get(url));
    }

    static string SendRawRequest(int port, string rawRequest)
    {
        using var client = new TcpClient();
        client.Connect(IPAddress.Loopback, port);
        var stream = client.GetStream();
        stream.Write(Encoding.ASCII.GetBytes(rawRequest));
        var buffer = new byte[512];
        var read = stream.Read(buffer);
        return Encoding.ASCII.GetString(buffer, 0, read);
    }
}
