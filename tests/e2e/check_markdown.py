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
