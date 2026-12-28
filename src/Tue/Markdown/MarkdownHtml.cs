using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Extensions.Yaml;

namespace Tue.Markdown;

sealed record PreviewSnapshot(string Title, string? BaseDirectory, string[] Lines, bool IsDirty, bool IsDark);

sealed record PreviewPayload(string Title, bool Dirty, string Theme, string Html);

[JsonSerializable(typeof(PreviewPayload))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
sealed partial class PreviewJson : JsonSerializerContext;

static class MarkdownHtml
{
    static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseTaskLists()
        .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough)
        .UseCjkFriendlyEmphasis()
        .UseAutoLinks()
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
        .UseAlertBlocks()
        .UseFootnotes()
        .UseYamlFrontMatter()
        .Build();

    public static string RenderBody(string markdown)
    {
        try
        {
            var document = Markdig.Markdown.Parse(markdown, Pipeline);
            var frontMatter = document.FirstOrDefault() is YamlFrontMatterBlock yaml ? RenderFrontMatter(yaml) : "";
            return frontMatter + Markdig.Markdown.ToHtml(document, Pipeline);
        }
        // Markdig's ThrowHelper.CheckDepthLimit throws ArgumentException on deeply nested Markdown.
        catch (ArgumentException)
        {
            return $"<pre><code>{WebUtility.HtmlEncode(markdown)}</code></pre>";
        }
    }

    public static PreviewPayload BuildPayload(PreviewSnapshot snapshot)
        => new(snapshot.Title, snapshot.IsDirty, snapshot.IsDark ? "dark" : "light", RenderBody(string.Join('\n', snapshot.Lines)));

    public static string RenderPage(PreviewPayload payload, string tokenPrefix, string apiPath, string nonce)
    {
        var isDark = payload.Theme == "dark";
        var encodedTitle = WebUtility.HtmlEncode(payload.Title);
        var encodedPrefix = WebUtility.HtmlEncode(tokenPrefix);
        var encodedApiPath = WebUtility.HtmlEncode(apiPath);
        var encodedNonce = WebUtility.HtmlEncode(nonce);
        var safeJson = JsonSerializer.Serialize(payload, PreviewJson.Default.PreviewPayload).Replace("</", "<\\/", StringComparison.Ordinal);
        var disabledIfDark = isDark ? " disabled" : "";
        var disabledIfLight = isDark ? "" : " disabled";
        var hiddenIfClean = payload.Dirty ? "" : " hidden";

        return $$"""
            <!doctype html>
            <html lang="ja" data-theme="{{(isDark ? "dark" : "light")}}">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{encodedTitle}} - tue Markdown プレビュー</title>
            <link rel="icon" href="data:,">
            <link id="md-theme-light" rel="stylesheet" href="{{encodedPrefix}}/assets/github-markdown-light.css"{{disabledIfDark}}>
            <link id="md-theme-dark" rel="stylesheet" href="{{encodedPrefix}}/assets/github-markdown-dark.css"{{disabledIfLight}}>
            <link id="hljs-theme-light" rel="stylesheet" href="{{encodedPrefix}}/assets/hljs-github.min.css"{{disabledIfDark}}>
            <link id="hljs-theme-dark" rel="stylesheet" href="{{encodedPrefix}}/assets/hljs-github-dark.min.css"{{disabledIfLight}}>
            <style>
            :root {
              --canvas-bg: #ffffff;
              --canvas-fg: #1f2328;
              --toolbar-bg: #f6f8fa;
              --toolbar-border: #d1d9e0;
              --muted-fg: #59636e;
              --btn-bg: #f6f8fa;
              --btn-hover: #eff2f5;
              --btn-border: #d1d9e0;
              --dirty-bg: #fff8c5;
              --dirty-fg: #9a6700;
              --dirty-border: #d4a72c66;
              --error-bg: #ffebe9;
              --error-fg: #cf222e;
              --error-border: #ff818266;
            }
            :root[data-theme="dark"] {
              --canvas-bg: #0d1117;
              --canvas-fg: #f0f6fc;
              --toolbar-bg: #161b22;
              --toolbar-border: #30363d;
              --muted-fg: #9198a1;
              --btn-bg: #21262d;
              --btn-hover: #30363d;
              --btn-border: #30363d;
              --dirty-bg: #bb800926;
              --dirty-fg: #d29922;
              --dirty-border: #bb800966;
              --error-bg: #f851491a;
              --error-fg: #f85149;
              --error-border: #f8514966;
            }
            * { box-sizing: border-box; }
            [hidden] { display: none !important; }
            body {
              margin: 0;
              background-color: var(--canvas-bg);
              color: var(--canvas-fg);
              font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", "Noto Sans", Helvetica, Arial, sans-serif;
            }
            .preview-toolbar {
              position: sticky;
              top: 0;
              z-index: 10;
              display: flex;
              align-items: center;
              justify-content: space-between;
              gap: 12px;
              padding: 10px 24px;
              background-color: var(--toolbar-bg);
              border-bottom: 1px solid var(--toolbar-border);
            }
            .toolbar-left, .toolbar-right {
              display: flex;
              align-items: center;
              gap: 10px;
              min-width: 0;
            }
            .doc-title {
              font-size: 14px;
              font-weight: 600;
              overflow: hidden;
              text-overflow: ellipsis;
              white-space: nowrap;
            }
            .dirty-badge {
              display: inline-flex;
              align-items: center;
              padding: 1px 8px;
              border-radius: 999px;
              font-size: 12px;
              font-weight: 500;
              background-color: var(--dirty-bg);
              color: var(--dirty-fg);
              border: 1px solid var(--dirty-border);
              white-space: nowrap;
            }
            .sync-status {
              font-size: 12px;
              color: var(--muted-fg);
              white-space: nowrap;
            }
            .sync-status.is-error {
              color: var(--error-fg);
            }
            .sync-button {
              display: inline-flex;
              align-items: center;
              gap: 6px;
              padding: 5px 12px;
              border-radius: 6px;
              border: 1px solid var(--btn-border);
              background-color: var(--btn-bg);
              color: var(--canvas-fg);
              font: inherit;
              font-size: 13px;
              font-weight: 500;
              cursor: pointer;
              white-space: nowrap;
            }
            .sync-button:hover:not(:disabled) {
              background-color: var(--btn-hover);
            }
            .sync-button:disabled {
              opacity: 0.6;
              cursor: default;
            }
            .sync-button svg {
              width: 14px;
              height: 14px;
              fill: currentColor;
              flex-shrink: 0;
            }
            .sync-button.is-syncing svg {
              animation: tue-spin 0.9s linear infinite;
            }
            @keyframes tue-spin {
              from { transform: rotate(0deg); }
              to { transform: rotate(360deg); }
            }
            .preview-container {
              max-width: 980px;
              margin: 0 auto;
              padding: 32px 24px 64px;
            }
            .markdown-body {
              background-color: transparent;
            }
            .markdown-body pre code.hljs {
              padding: 0;
              background: transparent;
              overflow: visible;
            }
            .markdown-body .markdown-alert-title svg {
              fill: currentColor;
              margin-right: 8px;
              flex-shrink: 0;
            }
            .markdown-body .task-list-item > input[type="checkbox"] {
              margin: 0 .4em .2em -1.4em;
              vertical-align: middle;
            }
            .markdown-body .yaml-frontmatter {
              font-size: 13px;
              margin-bottom: 24px;
            }
            .markdown-body .mermaid-diagram {
              display: flex;
              justify-content: center;
              margin: 16px 0;
              overflow-x: auto;
            }
            .markdown-body .mermaid-diagram svg {
              max-width: 100%;
              height: auto;
            }
            .markdown-body .mermaid-error {
              margin: 16px 0 8px;
              padding: 8px 12px;
              border-radius: 6px;
              border: 1px solid var(--error-border);
              background-color: var(--error-bg);
              color: var(--error-fg);
              font-size: 13px;
            }
            </style>
            <script src="{{encodedPrefix}}/assets/purify.min.js" defer></script>
            <script src="{{encodedPrefix}}/assets/highlight.min.js" defer></script>
            </head>
            <body>
            <header class="preview-toolbar">
              <div class="toolbar-left">
                <span id="doc-title" class="doc-title">{{encodedTitle}}</span>
                <span id="dirty-badge" class="dirty-badge"{{hiddenIfClean}}>未保存</span>
              </div>
              <div class="toolbar-right">
                <span id="sync-status" class="sync-status" aria-live="polite">同期済み</span>
                <button id="sync-button" class="sync-button" type="button" data-api="{{encodedApiPath}}">
                  <svg viewBox="0 0 16 16" aria-hidden="true"><path d="M1.705 8.005a.75.75 0 0 1 .834.656 5.5 5.5 0 0 0 9.592 2.97l-1.204-1.204a.25.25 0 0 1 .177-.427h3.646a.25.25 0 0 1 .25.25v3.646a.25.25 0 0 1-.427.177l-1.38-1.38A7.002 7.002 0 0 1 1.05 8.84a.75.75 0 0 1 .656-.834ZM8 2.5a5.487 5.487 0 0 0-4.131 1.869l1.204 1.204A.25.25 0 0 1 4.896 6H1.25A.25.25 0 0 1 1 5.75V2.104a.25.25 0 0 1 .427-.177l1.38 1.38A7.002 7.002 0 0 1 14.95 7.16a.75.75 0 0 1-1.49.178A5.5 5.5 0 0 0 8 2.5Z"></path></svg>
                  <span>同期</span>
                </button>
              </div>
            </header>
            <main class="preview-container">
              <article id="markdown-body" class="markdown-body"></article>
            </main>
            <script id="initial-payload" type="application/json" nonce="{{encodedNonce}}">{{safeJson}}</script>
            <script nonce="{{encodedNonce}}">
            document.addEventListener('DOMContentLoaded', () => {
              const MERMAID_URL = 'https://cdn.jsdelivr.net/npm/mermaid@11/dist/mermaid.min.js';
              const bodyEl = document.getElementById('markdown-body');
              const titleEl = document.getElementById('doc-title');
              const dirtyEl = document.getElementById('dirty-badge');
              const statusEl = document.getElementById('sync-status');
              const syncButton = document.getElementById('sync-button');
              const mdLight = document.getElementById('md-theme-light');
              const mdDark = document.getElementById('md-theme-dark');
              const hljsLight = document.getElementById('hljs-theme-light');
              const hljsDark = document.getElementById('hljs-theme-dark');
              const apiPath = syncButton.dataset.api;

              let mermaidLoadPromise = null;
              let mermaidSeq = 0;
              let renderGeneration = 0;
              let syncing = false;

              DOMPurify.addHook('afterSanitizeAttributes', (node) => {
                if (node.tagName === 'INPUT') {
                  if ((node.getAttribute('type') || '').toLowerCase() !== 'checkbox') {
                    node.remove();
                  } else {
                    node.setAttribute('disabled', '');
                  }
                } else if (node.tagName === 'A') {
                  const href = node.getAttribute('href') || '';
                  if (/^https?:\/\//i.test(href)) {
                    node.setAttribute('target', '_blank');
                    node.setAttribute('rel', 'noopener noreferrer');
                  }
                }
              });

              function sanitizeHtml(html) {
                return DOMPurify.sanitize(html, {
                  FORBID_TAGS: ['style', 'form', 'button', 'textarea', 'select', 'option', 'iframe', 'object', 'embed'],
                  ADD_ATTR: ['target', 'open']
                });
              }

              function loadMermaid() {
                if (window.mermaid) return Promise.resolve(window.mermaid);
                if (!mermaidLoadPromise) {
                  mermaidLoadPromise = new Promise((resolve, reject) => {
                    const script = document.createElement('script');
                    script.src = MERMAID_URL;
                    script.async = true;
                    script.onload = () => window.mermaid ? resolve(window.mermaid) : reject(new Error('Mermaid の読み込みに失敗しました'));
                    script.onerror = () => reject(new Error('Mermaid を読み込めません (オフラインまたは CDN に接続できません)'));
                    document.head.appendChild(script);
                  }).catch((err) => {
                    mermaidLoadPromise = null;
                    throw err;
                  });
                }
                return mermaidLoadPromise;
              }

              function insertMermaidError(pre, message) {
                const banner = document.createElement('div');
                banner.className = 'mermaid-error';
                banner.textContent = message;
                pre.parentNode.insertBefore(banner, pre);
              }

              function isMermaidCode(code) {
                for (const cls of code.classList) {
                  if (cls.toLowerCase() === 'language-mermaid') return true;
                }
                return false;
              }

              async function renderMermaidBlocks(isDark, generation) {
                const blocks = Array.from(bodyEl.querySelectorAll('pre > code')).filter(isMermaidCode);
                if (blocks.length === 0) return;

                let mermaid;
                try {
                  mermaid = await loadMermaid();
                } catch (err) {
                  if (generation !== renderGeneration) return;
                  const message = err && err.message ? err.message : 'Mermaid を読み込めません';
                  for (const code of blocks) insertMermaidError(code.parentElement, message);
                  return;
                }
                if (generation !== renderGeneration) return;

                mermaid.initialize({
                  startOnLoad: false,
                  theme: isDark ? 'dark' : 'default',
                  securityLevel: 'strict'
                });

                for (const code of blocks) {
                  if (generation !== renderGeneration) return;
                  const pre = code.parentElement;
                  const source = code.textContent || '';
                  const id = 'mermaid-svg-' + (++mermaidSeq);
                  try {
                    const { svg, bindFunctions } = await mermaid.render(id, source);
                    if (generation !== renderGeneration) return;
                    const wrapper = document.createElement('div');
                    wrapper.className = 'mermaid-diagram';
                    wrapper.innerHTML = svg;
                    if (bindFunctions) bindFunctions(wrapper);
                    pre.replaceWith(wrapper);
                  } catch (err) {
                    document.getElementById('d' + id)?.remove();
                    document.getElementById(id)?.remove();
                    if (generation !== renderGeneration) return;
                    const detail = err && err.message ? err.message : String(err);
                    insertMermaidError(pre, 'Mermaid 構文エラー: ' + detail);
                  }
                }
              }

              async function applyPayload(data, preserveScroll) {
                const generation = ++renderGeneration;
                const scrollY = preserveScroll ? window.scrollY : 0;
                const isDark = data.theme === 'dark';

                document.documentElement.dataset.theme = isDark ? 'dark' : 'light';
                mdLight.disabled = isDark;
                mdDark.disabled = !isDark;
                hljsLight.disabled = isDark;
                hljsDark.disabled = !isDark;

                titleEl.textContent = data.title;
                document.title = data.title + ' - tue Markdown プレビュー';
                dirtyEl.hidden = !data.dirty;

                bodyEl.innerHTML = sanitizeHtml(data.html || '');

                if (window.hljs) {
                  for (const code of bodyEl.querySelectorAll('pre > code[class*="language-"]')) {
                    if (isMermaidCode(code)) continue;
                    try { window.hljs.highlightElement(code); } catch {}
                  }
                }

                await renderMermaidBlocks(isDark, generation);

                if (preserveScroll && generation === renderGeneration) {
                  window.scrollTo(0, scrollY);
                }
              }

              function formatTime(date) {
                const pad = (n) => String(n).padStart(2, '0');
                return pad(date.getHours()) + ':' + pad(date.getMinutes()) + ':' + pad(date.getSeconds());
              }

              syncButton.addEventListener('click', async () => {
                if (syncing) return;
                syncing = true;
                syncButton.disabled = true;
                syncButton.classList.add('is-syncing');
                statusEl.classList.remove('is-error');
                statusEl.textContent = '同期中…';
                try {
                  const res = await fetch(apiPath, { cache: 'no-store' });
                  if (!res.ok) {
                    statusEl.classList.add('is-error');
                    statusEl.textContent = res.status === 404 ? 'プレビュー対象が見つかりません' : '同期に失敗しました (' + res.status + ')';
                    return;
                  }
                  const data = await res.json();
                  await applyPayload(data, true);
                  statusEl.textContent = '同期済み ' + formatTime(new Date());
                } catch {
                  statusEl.classList.add('is-error');
                  statusEl.textContent = 'tue と接続できません';
                } finally {
                  syncing = false;
                  syncButton.disabled = false;
                  syncButton.classList.remove('is-syncing');
                }
              });

              const initial = JSON.parse(document.getElementById('initial-payload').textContent);
              applyPayload(initial, false);
            });
            </script>
            </body>
            </html>
            """;
    }

    static string RenderFrontMatter(YamlFrontMatterBlock yaml)
    {
        var entries = new List<(string Key, string Value)>();
        for (var i = 0; i < yaml.Lines.Count; i++)
        {
            var raw = yaml.Lines.Lines[i].Slice.ToString();
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var trimmedStart = raw.TrimStart();
            if (trimmedStart.StartsWith('#') || char.IsWhiteSpace(raw[0])) continue;
            var colon = raw.IndexOf(':');
            if (colon <= 0) continue;
            if (colon + 1 < raw.Length && !char.IsWhiteSpace(raw[colon + 1])) continue;
            var key = raw[..colon].Trim();
            if (key.Length == 0) continue;
            entries.Add((key, raw[(colon + 1)..].Trim()));
        }
        if (entries.Count == 0) return "";
        var html = new StringBuilder("<table class=\"yaml-frontmatter\"><thead><tr>");
        foreach (var (key, _) in entries) html.Append("<th>").Append(WebUtility.HtmlEncode(key)).Append("</th>");
        html.Append("</tr></thead><tbody><tr>");
        foreach (var (_, value) in entries) html.Append("<td>").Append(WebUtility.HtmlEncode(value)).Append("</td>");
        html.Append("</tr></tbody></table>\n");
        return html.ToString();
    }
}
