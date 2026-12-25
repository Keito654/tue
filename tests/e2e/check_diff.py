import subprocess, tui

CTRL_K, CTRL_S, CTRL_Z, CTRL_B, END, HOME, F6, SHIFT_F6, F7 = "\x0b", "\x13", "\x1a", "\x02", "\x1b[F", "\x1b[H", "\x1b[17~", "\x1b[17;2~", "\x1b[18~"
NAME = "変更メモ.txt"


def lines(**changed):
    return "".join(changed.get(f"l{i}", f"{i} 行目です\n") for i in range(1, 41))


def open_diff(t, **changed):
    t.write(NAME, lines())
    t.git("init", "-q")
    t.git("add", ".")
    t.git("commit", "-qm", "init")
    t.write(NAME, lines(**changed))
    app = t.start(NAME, wait_for="1 行目")
    app.press(CTRL_K, "d")
    app.wait("変更 1/")
    return app


def rows(app, text): return [row for row in app.text().split("\n") if text in row]


def check_japanese_is_typed_into_a_diff(t):
    app = open_diff(t, l20="20 行目でした\n", l30="")
    app.press(END)
    typed = app.type_japanese("diff, side by side")
    assert "20 行目です" in rows(app, typed)[0], "The old line is no longer beside the new one."
    app.press(CTRL_S)
    app.wait("保存しました")
    assert t.read(NAME) == lines(l20=f"20 行目でした{typed}\n", l30=""), t.read(NAME)


def check_japanese_is_typed_into_a_diff_in_one_column(t):
    app = open_diff(t, l20="20 行目でした\n", l30="")
    app.click("上下")
    app.press(F7, HOME)
    typed = app.type_japanese("diff, one column")
    app.press(CTRL_S)
    app.wait("保存しました")
    assert t.read(NAME) == lines(l20="20 行目でした\n", l30="", l31=f"{typed}31 行目です\n"), t.read(NAME)


def check_a_hidden_part_opens_when_typed_into(t):
    app = open_diff(t, l20="20 行目でした\n")
    app.click("⋯ 16 行 ⋯")
    app.wait("10 行目")
    assert len(rows(app, "10 行目")) == 1 and rows(app, "10 行目")[0].count("10 行目") == 2
    app.press("\x1b[1;5F")
    app.type_japanese("the last hidden line")
    app.wait("40 行目")


def check_diff_fits_a_small_screen(t):
    tui.COLS, tui.ROWS = 80, 24
    app = open_diff(t, l20="20 行目でした。とても長い行なので右に続きます。\n")
    app.press(CTRL_B)
    app.wait(f"{NAME} (差分)")
    app.press(END)
    app.type_japanese("scrolled sideways")
    app.press(SHIFT_F6)
    app.send(HOME); app.settle(0.05)
    x, y = app.cursor()
    assert x < 40 and "20 行目です" in app.text().split("\n")[y], (x, y)
    app.send("x"); app.send("\x7f")
    app.press(CTRL_S, F6)
    app.type_japanese("back on the new side")


def check_the_changes_panel_opens_files_in_their_encoding(t):
    """From the rows of the panel through diffs and a conflict into the index, compared as bytes."""
    files = {"表.txt": "cp932", "印.txt": "utf-8-sig", "競合.txt": "cp932"}

    def write(name, text): t.write_bytes(name, text.replace("\n", "\r\n").encode(files[name]))
    def staged(name): return subprocess.run(["git", "cat-file", "blob", f":{name}"], cwd=t.root, capture_output=True, check=True).stdout

    t.git("init", "-q", "-b", "main")
    for name in files: write(name, "表示\n元の行\n")
    t.git("add", ".")
    t.git("commit", "-qm", "最初")
    t.git("switch", "-qc", "機能/ソート")
    write("競合.txt", "表示\n相手の能力\n")
    t.git("commit", "-qam", "相手")
    t.git("switch", "-q", "main")
    write("競合.txt", "表示\n自分の能力\n")
    t.git("commit", "-qam", "自分")
    t.git("merge", "機能/ソート", check=False)
    for name in ("表.txt", "印.txt"): write(name, "表示\n予定の行\n")

    app = t.start(".")
    app.press(CTRL_K, "c")
    typed = {}
    for i, name in enumerate(("表.txt", "印.txt"), 1):
        app.click(f"M {name}")
        app.wait(f"{name} (差分)")
        app.wait("予定の行")
        assert "元の行" in rows(app, "予定の行")[0], "The versions are not side by side."
        app.press(END)
        typed[name] = app.type_japanese(f"diff of {name}", ["日本語", "ﾊﾞﾅﾅ", "が"])
        app.press(CTRL_S)
        app.wait("保存しました")
        app.press(CTRL_K, "c", " ")
        app.wait(f"ステージ済み {i}")
        expected = f"表示\r\n予定の行{typed[name]}\r\n".encode(files[name])
        assert t.read_bytes(name) == expected, t.read_bytes(name)
        assert staged(name) == expected, staged(name)
        app.click(f"M {name}")
        app.wait(f"{name} (ステージ済み)")
        app.wait(typed[name])
        assert "元の行" in rows(app, typed[name])[0], "The staged version is not beside the old one."

    app.click("! 競合.txt")
    app.wait("競合.txt (競合)")
    app.press(" ", F6, F6, END)
    text = app.type_japanese("result", ["日本語", "ﾊﾞﾅﾅ", "が"])
    app.click("完了")
    app.wait("ステージしました")
    expected = f"表示\r\n相手の能力{text}\r\n".encode("cp932")
    assert t.read_bytes("競合.txt") == staged("競合.txt") == expected, t.read_bytes("競合.txt")
