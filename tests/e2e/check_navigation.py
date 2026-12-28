"""Quick open, tabs and the way back, with the keys that a terminal sends."""

CTRL_P, CTRL_K, CTRL_BACKSLASH, CTRL_ENTER = "\x10", "\x0b", "\x1c", "\x1b[13;5u"
CTRL_TAB, CTRL_SHIFT_T, SHIFT_F10 = "\x1b[9;5u", "\x1b[116;6u", "\x1b[21;2~"


def files(c):
    c.write("src/app/Program.cs", "".join(f"line {i}\n" for i in range(1, 100)))
    c.write("docs/notes.txt", "notes\n")
    c.write("README.md", "readme\n")


def check_quick_open(c):
    files(c)
    app = c.start(".")
    app.press(CTRL_P)
    app.press("prog:50:3")
    app.wait("src/app")
    app.press("\r")
    app.wait("Ln 50, Col 3")
    app.press(CTRL_P)
    app.type_japanese("quick open")
    app.press("\x1b", CTRL_P, "note", CTRL_ENTER if c.kitty else CTRL_BACKSLASH)
    app.wait("Ln 1, Col 1")
    assert app.find("line 50") and app.find("notes.txt ✕"), "the file did not open beside the other one"
    # The last file comes first, also after a restart.
    app.press("\x11")
    app.pump(5, until=lambda a: not a.alive)
    app = c.start(".")
    app.press(CTRL_P, "\r")
    app.wait("notes.txt ✕")


def check_what_was_used_last_is_known_after_the_window_was_closed(c):
    files(c)
    app = c.start(".", "README.md", "docs/notes.txt")
    app.press("\x1bOP", "wordWrap")
    app.wait("右端での折り返しの切り替え")
    app.press("\r")
    app.wait_gone("右端での折り返しの切り替え")
    app.close_window()
    app = c.start(".")
    app.press(CTRL_P, "\r")
    app.wait("notes.txt ✕")
    app.press("\x1bOP")
    (_, used), (_, usually_first) = app.wait("右端での折り返しの切り替え"), app.wait("新しいファイル")
    assert used < usually_first, "the command that ran last does not come first"


def check_tabs_and_the_way_back(c):
    files(c)
    app = c.start(".", "README.md", "docs/notes.txt", "src/app/Program.cs")
    app.press("\x1b1")
    app.wait("readme")
    app.press(*([CTRL_TAB] if c.kitty else [CTRL_K, "l"]))
    app.wait("line 1")
    app.press("\x07", "90", "\r")
    app.wait("Ln 90")
    app.press(CTRL_K, "-")
    app.wait("Ln 1,")
    app.press("\x17")
    app.wait_gone("Program.cs ✕")
    app.press(*([CTRL_SHIFT_T] if c.kitty else [CTRL_K, "T"]))
    app.wait("Program.cs ✕")
    app.press(SHIFT_F10)
    app.wait("すべて選択")
    app.press("\x1b")
    app.click("notes.txt", button=2)
    app.wait("相対パスをコピー")
