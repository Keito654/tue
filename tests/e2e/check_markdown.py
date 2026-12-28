"""Markdown preview."""
import json, os, re, sys, time, urllib.parse, urllib.request

TEXT = """# 果物の一覧

これは**とても長い**段落です。半角ｶﾞﾅﾀﾞと𠮟と👍が混ざっても、折り返しの位置とカーソルの位置がずれないことを確かめるための文章です。
続きの行は空白なしでつながります。

| 名前 | 数 |
|---|--:|
| ﾊﾞﾅﾅ | 1 |
| りんご | 12 |
"""


def check_preview_shows_the_text_laid_out(c):
    c.write("a.md", TEXT)
    app = c.start(".", "a.md")
    app.wait("# 果物")
    app.press("\x0b", "V")
    app.wait("a.md (プレビュー)")
    app.wait_gone("**")
    assert app.wait("ﾊﾞﾅﾅ   │")[0] == app.wait("りんご │")[0]
    assert app.wait("│  1")[0] == app.wait("│ 12")[0]
    app.press("\x1b[B", "\x1b[B", "\x1b[F")
    app.wait_cursor_after("位置とカーソ", "at the end of the row")
    app.press("\x0b", "V")
    app.wait("**とても長い**")


def check_preview_on_the_right_follows_typing(c):
    c.write("a.md", "本文\n")
    app = c.start(".", "a.md")
    app.wait("本文")
    app.press("\x0b", "v")
    app.wait("a.md (プレビュー)")
    app.press("- ")
    app.wait("• 本文")
    app.type_japanese("the source")
    app.press("\x1b[17~", "\x13")
    app.wait("保存しました")
    assert c.read("a.md") == "- 日本語𠮟る👍ﾊﾞﾅﾅが本文\n"


EDIT_TEXT = """hello
- first

| 名前 | 数 |
|---|--:|
| ﾊﾞﾅﾅ | 1 |
| りんご | 12 |
"""


def check_markdown_editing_and_table_formatting(c):
    c.write("edit.md", EDIT_TEXT)
    app = c.start(".", "edit.md")
    app.wait("hello")
    app.wait("検索")
    app.press("\x02")
    app.wait_gone("検索")
    assert "**hello**" not in app.text()
    app.press("\x1bOP")
    app.wait("新しいファイル")
    app.send("options.toggleMarkdownEditing")
    app.wait("Markdown の編集支援の切り替え")
    app.press("\r")
    app.wait_gone("Markdown の編集支援の切り替え")
    app.press("\x02")
    app.wait("**hello**")
    app.press("\x1b[B", "\x1b[F")
    app.wait_cursor_after("- first", "end of list item")
    app.press("\r")
    app.wait_cursor_after("- ", "continued list item")
    app.press("\t")
    app.wait_cursor_after("  - ", "nested list item")
    app.send("child")
    app.wait("  - child")
    app.press("\x1bc")
    app.wait("  - [ ] child")
    app.press("\x1bc")
    app.wait("  - [x] child")
    app.press("\x1bF")
    app.wait("整形しました")
    app.wait("| ﾊﾞﾅﾅ   |   1 |")
    app.press("\x13")
    app.wait("保存しました")
    expected = """**hello**
- first
  - [x] child

| 名前   |  数 |
| ------ | --: |
| ﾊﾞﾅﾅ   |   1 |
| りんご |  12 |
"""
    assert c.read("edit.md") == expected, repr(c.read("edit.md"))


def check_browser_preview_serves_markdown_and_syncs_unsaved_edits(c):
    if sys.platform == "darwin": return
    doc = """# ブラウザ確認

<details><summary>開閉</summary><p>HTML本文</p></details>

```csharp
int n = 1;
```

```mermaid
graph TD
  A --> B
```

![pic](./pic.png)
"""
    png = b"\x89PNG\r\n\x1a\n\x00\x00\x00\x00"
    c.write("doc.md", doc)
    c.write_bytes("pic.png", png)
    c.write("../bin/xdg-open", "#!/bin/sh\nprintf '%s\\n' \"$@\" > \"$0.log\"\n")
    os.chmod(c.path("../bin/xdg-open"), 0o755)
    os.makedirs(c.path("../empty"))
    log = c.path("../bin/xdg-open.log")

    app = c.start(".", "doc.md", env={"PATH": f"{c.path('../bin')}:{os.environ['PATH']}"})
    app.wait("# ブラウザ確認")
    app.press("\x0b", "B")
    app.wait("ブラウザでプレビューを開きました")
    end = time.time() + 10
    while time.time() < end and not (os.path.exists(log) and os.path.getsize(log)): app.pump(0.05)
    url = c.read("../bin/xdg-open.log").strip()
    assert url.startswith("http://127.0.0.1:") and url.endswith("/"), repr(url)

    parsed = urllib.parse.urlparse(url)
    segments = parsed.path.strip("/").split("/")
    token, preview_id = segments[0], segments[2]
    origin = f"{parsed.scheme}://{parsed.netloc}"

    with urllib.request.urlopen(url, timeout=5) as res:
        assert res.status == 200
        csp = res.headers["Content-Security-Policy"]
        m = re.search(r"'nonce-([0-9a-f]{32})'", csp)
        assert m, csp
        nonce = m.group(1)
        page = res.read().decode("utf-8")
        assert f'<script id="initial-payload" type="application/json" nonce="{nonce}">' in page
        assert 'id="sync-button"' in page and "<span>同期</span>" in page
        assert f"/{token}/assets/purify.min.js" in page
        assert f"/{token}/assets/highlight.min.js" in page
        payload_match = re.search(rf'<script id="initial-payload" type="application/json" nonce="{nonce}">(.*?)</script>', page, re.S)
        assert payload_match
        initial = json.loads(payload_match.group(1))
        assert initial["dirty"] is False
        assert "<details><summary>開閉</summary><p>HTML本文</p></details>" in initial["html"]
        assert "language-mermaid" in initial["html"]
        assert "A --&gt; B" in initial["html"]

    for asset in ("github-markdown-light.css", "github-markdown-dark.css", "hljs-github.min.css", "hljs-github-dark.min.css", "purify.min.js", "highlight.min.js"):
        with urllib.request.urlopen(f"{origin}/{token}/assets/{asset}", timeout=5) as res:
            assert res.status == 200 and len(res.read()) > 0

    with urllib.request.urlopen(url + "pic.png", timeout=5) as res:
        assert res.status == 200
        assert res.headers["Content-Type"] == "image/png"
        assert res.headers["Content-Security-Policy"] == "sandbox"
        assert res.read() == png

    app.press("未保存の追記 ")
    app.wait("未保存の追記 # ブラウザ確認")
    synced = None
    end = time.time() + 10
    while time.time() < end:
        with urllib.request.urlopen(f"{origin}/{token}/api/preview/{preview_id}", timeout=5) as res:
            assert res.status == 200
            synced = json.loads(res.read().decode("utf-8"))
        if synced["dirty"] is True and "未保存の追記" in synced["html"]:
            break
        app.pump(0.05)
    assert synced is not None and synced["dirty"] is True and "未保存の追記" in synced["html"], repr(synced)

    missing = c.start(".", "doc.md", env={"PATH": c.path("../empty")})
    missing.wait("# ブラウザ確認")
    missing.press("\x0b", "B")
    missing.wait("xdg-open を実行できません")
