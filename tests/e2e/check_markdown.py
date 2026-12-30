"""Markdown preview."""
import json, os, signal, time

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


# It ignores the hangup that every program gets when the terminal closes, so that only tue can end it.
PREVIEWER = """#!/bin/sh
trap '' HUP
[ "$1" != --fail ] || { echo '理由はこれです' >&2; exit 3; }
echo '画面に出てはいけない出力'; echo '画面に出てはいけない出力' >&2
printf '%s\\n' "$PWD" "$@" >"$0.args"
cat >"$0.input"
echo $$ >"$0.pid"
exec sleep 600
"""


def start_with_previewer(c, setting=None):
    c.write("../bin/tmv", PREVIEWER)
    os.chmod(c.path("../bin/tmv"), 0o755)
    c.write("題 名.md", "# 題\n")
    if setting: c.write("../settings.json", json.dumps({"markdown": {"previewCommand": setting}}))
    app = c.start(*(("--config", c.path("../settings.json")) if setting else ()), ".", "題 名.md", env={"PATH": f"{c.path('../bin')}:{os.environ['PATH']}"})
    app.wait("# 題")
    return app


def is_running(pid):
    try: os.kill(pid, 0)
    except ProcessLookupError: return False
    return True


def open_browser_preview(c, app):
    app.press("\x0b", "B")
    app.wait("tmv でプレビューを開いています")
    pid = c.path("../bin/tmv.pid")
    app.pump(10, until=lambda _: os.path.exists(pid) and os.path.getsize(pid))
    return int(c.read(pid))


def check_browser_preview_hands_unsaved_text_to_tmv(c):
    app = start_with_previewer(c)
    app.press("追記 ")
    app.wait("追記 # 題")
    pid = open_browser_preview(c, app)
    assert c.read("../bin/tmv.args").splitlines() == [c.root, "-", f"--stdin-filepath={c.path('題 名.md')}"], c.read("../bin/tmv.args")
    assert c.read_bytes("../bin/tmv.input") == "追記 # 題\n".encode(), c.read_bytes("../bin/tmv.input")
    assert c.read("題 名.md") == "# 題\n"

    app.press("続き ")
    app.wait("追記 続き # 題")
    app.press("\x13")
    app.wait("保存しました")
    assert "画面に出てはいけない" not in app.text()

    app.press("\x11")
    app.pump(5, until=lambda _: False)
    assert not app.alive, "the editor is still there"
    end = time.time() + 5
    while is_running(pid) and time.time() < end: time.sleep(0.05)
    assert not is_running(pid), "the command is still there"


def check_the_preview_command_ends_when_tue_is_terminated(c):
    app = start_with_previewer(c)
    pid = open_browser_preview(c, app)
    os.kill(app.pid, signal.SIGTERM)
    end = time.time() + 5
    while is_running(pid) and time.time() < end: time.sleep(0.05)
    assert not is_running(pid), "the command is still there"


def check_a_preview_command_that_fails_says_why(c):
    app = start_with_previewer(c, ["tmv", "--fail"])
    app.press("\x0b", "B")
    app.wait("tmv が失敗しました: 理由はこれです")
    app.press("続き ")
    app.wait("続き # 題")


def check_a_missing_preview_command_is_named(c):
    app = start_with_previewer(c, ["no-such-previewer", "${file}"])
    app.press("\x0b", "B")
    app.wait("no-such-previewer を実行できません。インストールするか、設定 markdown.previewCommand を変えてください")
    app.press("続き ")
    app.wait("続き # 題")
