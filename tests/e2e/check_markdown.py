"""Markdown preview."""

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
    app.press("\x0b", "v")
    app.wait("a.md (プレビュー)")
    app.wait_gone("**")
    assert app.wait("ﾊﾞﾅﾅ   │")[0] == app.wait("りんご │")[0]
    assert app.wait("│  1")[0] == app.wait("│ 12")[0]
    app.press("\x1b[B", "\x1b[B", "\x1b[F")
    assert app.wait("位置とカーソ") == app.cursor(), "the cursor is not at the end of the row"
    app.press("\x0b", "v")
    app.wait("**とても長い**")


def check_preview_on_the_right_follows_typing(c):
    c.write("a.md", "本文\n")
    app = c.start(".", "a.md")
    app.wait("本文")
    app.press("\x10", "previewRight")
    app.wait("右に分割して開く")
    app.press("\r")
    app.wait("a.md (プレビュー)")
    app.press("- ")
    app.wait("◦ 本文")
    app.type_japanese("the source")
    app.press("\x1b[17~", "\x13")
    app.wait("保存しました")
    assert c.read("a.md") == "- 日本語𠮟る👍ﾊﾞﾅﾅが本文\n"
