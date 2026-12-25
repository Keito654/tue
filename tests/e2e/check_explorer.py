import os, subprocess, sys, time

EXPLORER = ("\x0b", "e")
DOWN, SHIFT_ENTER, CTRL_S = "\x1b[B", "\x1b[13;2u", "\x13"


def check_new_files_get_japanese_names(t):
    t.write("src/a.txt", "a\n")
    app = t.start(".")
    app.press(*EXPLORER, DOWN, SHIFT_ENTER)
    app.click("新しいファイル…")
    app.wait("src に新しいファイルを作成")
    name = app.type_japanese("new file")
    app.press("\r")
    app.press("本文", CTRL_S)
    app.wait("保存しました")
    assert t.read(f"src/{name}") == "本文\n"


def check_files_are_renamed_to_japanese_names(t):
    t.write("a.txt", "a\n")
    app = t.start(".")
    app.press(*EXPLORER)
    app.click("a.txt", button=2)
    app.click("名前の変更")
    app.wait("a.txt の名前を変更")
    name = app.type_japanese("rename") + "2"
    app.press("2", "\r")
    app.wait(name)
    assert t.read(name) == "a\n"


def check_the_filter_finds_decomposed_names(t):
    t.write("か\u3099めん/ハ\u309aン.txt", "found\n")
    t.write("other.txt", "")
    app = t.start(".")
    app.press(*EXPLORER, DOWN, "\x1b[C", "/")
    app.type_japanese("filter")
    app.press("\x1b", "/", "パ")
    app.wait_gone("other.txt")
    app.wait("がめん")
    app.press("\r")
    app.wait("found")


def check_deleting_uses_the_trash_and_reports_failure(t):
    t.write("sub/ゴミ.txt", "x")
    t.write("sub/keep.txt", "x")
    has_a_trash_of_its_own = sys.platform != "darwin"
    if has_a_trash_of_its_own:
        app = t.start("sub")
        app.press(*EXPLORER, DOWN, DOWN, SHIFT_ENTER)
        app.click("削除…")
        app.press("\r")
        app.wait("ゴミ箱に移しました")
        assert not os.path.exists(t.path("sub/ゴミ.txt"))
        found = subprocess.run(["find", t.base, "-name", "ゴミ.txt"], capture_output=True, text=True).stdout
        assert "Trash/files" in found, found
        os.makedirs(t.path("empty"))
    else: os.chmod(t.path("sub"), 0o555)
    app = t.start("sub", env={"PATH": t.path("empty")} if has_a_trash_of_its_own else None)
    app.press(*EXPLORER)
    app.click("keep.txt", button=2)
    app.click("削除…")
    app.press("\r")
    app.wait("ゴミ箱に移せません")
    os.chmod(t.path("sub"), 0o755)
    assert os.path.exists(t.path("sub/keep.txt"))


def check_the_file_manager_opens_the_folder_of_a_file(t):
    if sys.platform == "darwin": return
    t.write("資料 1/メモ.txt", "x")
    t.write("../bin/xdg-open", """#!/bin/sh\nprintf '%s\\n' "$@" > "$0.log"\n""")
    os.chmod(t.path("../bin/xdg-open"), 0o755)
    os.makedirs(t.path("../empty"))
    log = t.path("../bin/xdg-open.log")

    def choose(path):
        app = t.start(".", env={"PATH": path})
        app.press(*EXPLORER, DOWN, "\x1b[C")
        app.click("メモ.txt", button=2)
        app.click("ファイルマネージャーで開く")
        return app

    app = choose(f"{t.path('../bin')}:{os.environ['PATH']}")
    end = time.time() + 10
    while time.time() < end and not (os.path.exists(log) and os.path.getsize(log)): app.pump(0.05)
    assert t.read("../bin/xdg-open.log") == t.path("資料 1") + "\n"
    choose(t.path("../empty")).wait("xdg-open を実行できません")


def check_changes_outside_show_up_and_idling_is_free(t):
    for i in range(3000): t.write(f"many/{i:04}.txt", "")
    t.write("a.txt", "")
    t.git("init", "-q")
    app = t.start(".")
    app.press(*EXPLORER, DOWN, DOWN, "\x1b[C", "\x1b[F", "\x1b[5~")  # The first one is ".git".
    app.wait("2980.txt")
    t.write("many/2981 新規.txt", "")
    app.wait("2981 新規.txt", seconds=5)
    app.settle(1)
    before = app.cpu_seconds()
    time.sleep(3); app.pump(0.1)
    assert app.cpu_seconds() - before < 0.1, f"used {app.cpu_seconds() - before:.2f}s of CPU in 3s"
    assert app.rss_mb() < 150, f"{app.rss_mb()} MB"
