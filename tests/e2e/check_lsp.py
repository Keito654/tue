"""Language servers, with fake_server.py in the place of a real one."""
import json, os, sys, time

F8, F12, SHIFT_F12, CTRL_SPACE, CTRL_T, SAVE, END = "\x1b[19~", "\x1b[24~", "\x1b[24;2~", "\x00", "\x14", "\x13", "\x1b[1;5F"
HOVER, BACK, RENAME, SHIFT_ALT_F = ("\x0b", "i"), ("\x0b", "-"), ("\x0b", "n"), "\x1bF"
SERVER = os.path.join(os.path.dirname(os.path.abspath(__file__)), "fake_server.py")


# Ctrl+Shift+O and Ctrl+. arrive only with the kitty protocol.
def symbols(t): return ("\x1b[111;6u",) if t.kitty else ("\x0b", "O")
def quick_fix(t): return ("\x1b[46;5u",) if t.kitty else ("\x0b", ".")


def way_back(t):
    """As in VS Code. Without the kitty protocol, Ctrl+- of macOS does not arrive."""
    if sys.platform != "darwin": return ("\x1b[1;3D",)
    return ("\x1b[45;5u",) if t.kitty else BACK


def start(t, *files, command=(sys.executable, SERVER)):
    t.write("settings.json", json.dumps({"lsp": {"servers": {"fake": {"command": list(command), "languages": {".fk": "fake"}}}}}))
    app = t.start("--config", t.path("settings.json"), *files)
    app.wait("(LSP")
    return app


def check_words_are_completed_behind_japanese_text(t):
    t.write("日 本.fk", "𠮟る👍 counter = 1\n")
    app = start(t, "日 本.fk")
    app.wait("(LSP)")
    app.press(END, "𠮟る👍ﾊﾞ ", "co")
    app.wait("変数")
    app.wait_cursor_after("ﾊﾞ co", "beside the list")
    app.press("\r")
    app.wait("ﾊﾞ counter")
    app.press("\r", CTRL_SPACE)
    app.wait("変数")
    app.type_japanese("the editor while a list is open", ("日本語", "🍣"))
    app.press(SAVE)
    app.wait("保存しました")
    assert t.read("日 本.fk") == "𠮟る👍 counter = 1\n𠮟る👍ﾊﾞ counter\n日本語🍣\n", t.read("日 本.fk")


def check_a_name_is_found_explained_and_changed_in_all_files(t):
    t.write("a.fk", "👍 名前 = 1\r\n")
    t.write("dir/b.fk", "一\r\n𠮟👍  名前\r\n")
    t.write("dir/c.fk", "名前\r\n")
    app = start(t, "dir/b.fk")
    app.wait("(LSP)")
    app.press(END, "\x1b[D", "\x1b[D", *HOVER)
    app.wait("「名前」の説明")
    app.press("\x1b", F12)
    app.wait("👍 名前 = 1")
    app.press(*BACK)
    app.wait("𠮟👍  名前")
    app.press(SHIFT_F12)
    app.wait("参照 (3 件)")
    app.wait("a.fk:1  👍 名前 = 1")
    app.press("\x1b", *RENAME)
    app.wait("名前を変更")
    app.type_japanese("the new name", ("合計", "値"))
    app.press("\r")
    app.wait("開いていない 1 個のファイル")
    app.press("r")
    app.wait("3 か所を変更しました")
    app.press(SHIFT_ALT_F)
    app.wait("整形しました")
    app.press(SAVE)
    app.wait("保存しました")
    assert t.read("dir/c.fk") == "合計値\r\n", t.read("dir/c.fk")
    assert t.read("dir/b.fk") == "一\r\n𠮟👍 合計値\r\n", t.read("dir/b.fk")


def check_references_stay_in_the_panel_and_lead_there_and_back(t):
    t.write("a.fk", "👍 名前 = 1\n")
    t.write("b.fk", "一\n名前\n")
    app = start(t, "b.fk")
    app.wait("(LSP)")
    app.press("\x1b[B", SHIFT_F12)
    app.wait("参照 (2 件)")
    app.press("\x1b", CTRL_T)
    app.wait("[>1]")
    app.click("参照")
    app.wait("a.fk:1  👍 名前 = 1")
    app.click("a.fk:1")
    app.wait("a.fk ✕")
    app.press(*way_back(t))
    app.wait("b.fk ✕")
    app.wait("Ln 2, Col 1")
    # The key of the terminal goes there first, and hides the panel only from there.
    app.press(CTRL_T)
    app.wait_gone("a.fk:1")
    app.press(CTRL_T)
    app.wait_gone("ターミナル")


def check_problems_are_counted_and_follow_the_text(t):
    t.write("a.fk", "ok\n👍 bad\n")
    app = start(t, "a.fk")
    app.wait("エラー 1")
    app.press(F8)
    app.wait("よくない名前です")
    app.wait("Ln 2, Col 3")
    app.press("x")
    app.wait_gone("エラー 1")


def check_a_problem_is_fixed_by_the_server(t):
    t.write("a.fk", "ok\n👍 bad\n")
    app = start(t, "a.fk")
    app.wait("エラー 1")
    app.press(F8, *quick_fix(t))
    app.wait("good に直す")
    app.press("\r")
    app.wait("👍 good")
    app.wait_gone("エラー 1")
    app.press("\x1a")
    app.wait("👍 bad")


def check_symbols_are_shown_while_choosing(t):
    t.write("a.fk", "def 始め\n" + "一\n" * 80 + "def 終わり\n")
    app = start(t, "a.fk")
    app.wait("(LSP)")
    app.press(*symbols(t))
    app.wait("関数")
    app.press("\x1b[B")
    app.wait("def 終わり")
    app.press("\x1b")
    app.wait("def 始め")
    app.wait("Ln 1, Col 1")
    app.press("\x10", "@")
    app.wait("関数")
    app.type_japanese("the name of a symbol", ("終わり",))
    app.press("\r")
    app.wait("Ln 82, Col 5")


def check_arguments_are_explained_while_typing(t):
    t.write("a.fk", "\n" * 6)
    app = start(t, "a.fk")
    app.wait("(LSP)")
    app.press(END, "足す(")
    app.wait("足す(値, 幅)")
    app.type_japanese("an argument", ("日本語",))
    app.press(",")
    app.wait("足す(日本語,")
    app.wait("足す(値, 幅)")
    app.press(")")
    app.wait_gone("足す(値, 幅)")


def check_the_server_ends_with_the_editor(t):
    t.write("a.fk", "a\n")
    app = start(t, "a.fk")
    app.wait("(LSP)")
    pid = int(t.read("server.pid"))
    app.press("\x11")
    app.pump(5, until=lambda _: False)
    assert not app.alive, "the editor is still there"
    for _ in range(50):
        if not is_running(pid): return
        time.sleep(0.1)
    assert False, "the server is still there"


def is_running(pid):
    try: os.kill(pid, 0)
    except ProcessLookupError: return False
    return True


def check_a_server_that_fails_leaves_the_editor_alone(t):
    t.write("a.fk", "a\n")
    app = start(t, "a.fk", command=("sh", "-c", "echo 壊れています >&2; exit 5"))
    app.wait("(LSP エラー)")
    app.type_japanese("the editor")
    app.click("(LSP エラー")
    app.wait("終了コード 5")
    app.wait("壊れています")


def check_two_editors_share_one_server_and_survive_window_close(t):
    t.write("a.fk", "ok\n👍 bad\n")
    t.write("b.fk", "名前\n")
    first = start(t, "a.fk")
    first.wait("エラー 1")
    second = t.start("--config", t.path("settings.json"), "b.fk")
    second.wait("(LSP)")
    second.wait("エラー 1")
    pids = t.read("server.pids").strip().splitlines()
    assert len(pids) == 1, f"expected 1 server process, got {pids}"
    pid = int(pids[0])
    first.close_window()
    assert is_running(pid), "the shared server ended with the first editor"
    second.press(*HOVER)
    second.wait("「名前」の説明")
    second.press("\x1b", "\x11")
    second.pump(5, until=lambda _: False)
    assert not second.alive, "the second editor is still there"
    deadline = time.perf_counter() + 0.5
    while time.perf_counter() < deadline:
        if not is_running(pid): return
        time.sleep(0.01)
    assert not is_running(pid), "the shared server outlived the last editor"
