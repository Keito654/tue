import tui

CTRL_K, CTRL_S, CTRL_B, END, F6, SHIFT_F6, F7 = "\x0b", "\x13", "\x02", "\x1b[F", "\x1b[17~", "\x1b[17;2~", "\x1b[18~"
NAME = "競合メモ.txt"


def text(first, second):
    return "".join({3: f"{first}\n", 12: f"{second}\n"}.get(i, f"{i} 行目です\n") for i in range(1, 21))


def open_conflict(t):
    def commit(content):
        t.write(NAME, content)
        t.git("add", ".")
        t.git("commit", "-qm", "change")

    t.git("init", "-q", "-b", "main")
    commit(text("元の三", "元の十二"))
    t.git("switch", "-qc", "topic")
    commit(text("相手の三", "相手の十二"))
    t.git("switch", "-q", "main")
    commit(text("自分の三", "自分の十二"))
    t.git("merge", "topic", check=False)
    app = t.start(NAME, wait_for="<<<<<<< HEAD")
    app.press(CTRL_K, "d")
    app.wait("結果 0/2 確認済み")
    return app


def check_conflicts_are_resolved_with_japanese_typed_into_the_result(t):
    app = open_conflict(t)
    app.press(" ")
    app.wait("結果 1/2 確認済み")
    app.press(F7, F6, " ")
    app.wait("結果 2/2 確認済み")
    app.press(F6, END)
    typed = app.type_japanese("result of a merge")
    app.click("完了")
    app.wait("ステージしました")
    assert t.read(NAME) == text("相手の三", f"自分の十二{typed}"), t.read(NAME)
    assert t.git("status", "--porcelain", "-z") == f"M  {NAME}\0"


def check_a_half_resolved_file_can_be_put_aside(t):
    app = open_conflict(t)
    app.click("☐ 競合 1/2")
    app.wait("結果 1/2 確認済み")
    app.press(CTRL_S)
    app.wait("保存しました")
    expected = text("自分の三", "<<<<<<< HEAD\n自分の十二\n=======\n相手の十二\n>>>>>>> topic")
    assert t.read(NAME) == expected, t.read(NAME)
    app.click("完了")
    app.wait("確認していない競合が 1 件")
    app.press("\x1b")
    assert t.git("ls-files", "-u")


def check_shift_jis_and_a_japanese_branch_name(t):
    def sjis(content):
        return content.replace("\n", "\r\n").encode("cp932")

    def commit(content):
        t.write_bytes(NAME, sjis(content))
        t.git("add", ".")
        t.git("commit", "-qm", "変更")

    t.git("init", "-q", "-b", "main")
    commit(text("元の表", "元の能力"))
    t.git("switch", "-qc", "機能/表示👍")
    commit(text("相手の表", "相手の能力"))
    t.git("switch", "-q", "main")
    commit(text("自分の表", "自分の能力"))
    t.git("merge", "機能/表示👍", check=False)
    app = t.start(NAME, wait_for="<<<<<<< HEAD")
    app.press(CTRL_B, CTRL_K, "d")
    app.wait("Incoming (機能/表示👍)")
    app.press(" ")
    app.wait("結果 1/2 確認済み")
    app.press(CTRL_S)
    app.wait("保存しました")
    head, tail = sjis(text("相手の表", "|")).split(b"|")
    half = b"<<<<<<< HEAD\r\n" + sjis("自分の能力\n=======\n相手の能力\n") + ">>>>>>> 機能/表示👍".encode()
    assert t.read_bytes(NAME) == head + half + tail, t.read_bytes(NAME)

    app.press(F7, F6, " ")
    app.wait("結果 2/2 確認済み")
    app.press(F6, END)
    typed = app.type_japanese("result in Shift_JIS", ["日本語", "ﾊﾞﾅﾅ", "が"])
    app.click("完了")
    app.wait("ステージしました")
    assert t.read_bytes(NAME) == sjis(text("相手の表", f"自分の能力{typed}")), t.read_bytes(NAME)
    assert t.git("status", "--porcelain", "-z") == f"M  {NAME}\0"


def check_merge_fits_a_small_screen(t):
    tui.COLS, tui.ROWS = 80, 24
    app = open_conflict(t)
    app.press(CTRL_B, F7, SHIFT_F6, END)
    app.type_japanese("small result")
    rows = app.text().split("\n")
    assert sum("相手の十二" in row and "自分の十二" in row for row in rows) == 1, "Both sides are not level."
