CTRL_S, CTRL_W, CTRL_Q, CTRL_Z, END = "\x13", "\x17", "\x11", "\x1a", "\x1b[F"


def check_japanese_is_typed_saved_and_undone(t):
    t.write("a.cs", "class 日本\n{\n}\n")
    app = t.start("a.cs", wait_for="class 日本")
    app.press(END)
    typed = app.type_japanese("editor")
    app.press(CTRL_S)
    app.wait("保存しました")
    assert t.read("a.cs") == f"class 日本{typed}\n{{\n}}\n", t.read("a.cs")
    app.press(CTRL_Z, CTRL_S)
    assert t.read("a.cs") == "class 日本\n{\n}\n", t.read("a.cs")


def check_quit_asks_about_unsaved_text(t):
    t.write("a.txt", "one\n")
    app = t.start("a.txt", wait_for="one")
    app.press("日", CTRL_Q)
    app.wait("保存していないファイル")
    app.press("\r")
    app.pump(3)
    assert not app.alive and t.read("a.txt") == "日one\n"


def check_text_fields_accept_japanese(t):
    t.write("a.txt", "本文\n")
    app = t.start("a.txt", wait_for="本文")
    app.press("\x06")
    app.type_japanese("find bar")
    app.press("\x1b", "\x0b", "s")
    app.wait("名前を付けて保存")
    app.press("\x7f" * 5)
    name = app.type_japanese("save as")
    app.press("\r")
    app.wait("保存しました")
    assert t.read(name) == "本文\n"
