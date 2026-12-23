import tui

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
    assert len(rows(app, "10 行目")) == 1 and rows(app, "10 行目")[0].count("10 行目") == 2
    app.press("\x1b[1;5F")
    app.type_japanese("the last hidden line")
    app.wait("40 行目")


def check_diff_fits_a_small_screen(t):
    tui.COLS, tui.ROWS = 80, 24
    app = open_diff(t, l20="20 行目でした。とても長い行なので右に続きます。\n")
    app.press(CTRL_B)
    app.wait(f"{NAME} (差分)")
    # The caret leaves the visible part, so both sides scroll sideways.
    app.press(END)
    app.type_japanese("scrolled sideways")
    app.press(SHIFT_F6, HOME)
    x, y = app.cursor()
    assert x < 40 and "20 行目です" in app.text().split("\n")[y], (x, y)
    # The old side is read-only.
    app.press("x", "\x7f", CTRL_S, F6)
    app.type_japanese("back on the new side")
