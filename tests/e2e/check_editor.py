import subprocess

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


def check_split_panes_show_the_same_text(t):
    t.write("a.txt", "本文\n")
    app = t.start("a.txt", wait_for="本文")
    app.press("\x1bv")
    app.click("右に分割")
    app.press("\x1b[F")
    app.type_japanese("right pane")
    row = next(line for line in app.text().splitlines() if "本文" in line)
    assert row.count("本文日本語") == 2, app.text()


def check_folding_hides_lines(t):
    t.write("a.cs", "class A\n{\n    int 値;\n}\nclass B;\n")
    app = t.start("a.cs", wait_for="int 値")
    app.press("\x1b[B", "\x0b", "[")
    app.wait_gone("int 値")
    app.click("⋯ 1 行")
    app.press("\x0b", "9")
    app.wait("int 値")


def check_idle_editor_uses_almost_no_cpu(t):
    t.write("a.cs", "class A { }\n" * 2000)
    app = t.start("a.cs", wait_for="class A")
    app.settle(1)
    before = app.cpu_seconds()
    app.pump(6)
    used = app.cpu_seconds() - before
    assert used < 0.15, f"{used:.2f}s of CPU in 6s"


def check_a_start_that_cannot_work_is_explained(t):
    def start(*args): return subprocess.run(args, cwd=t.root, capture_output=True, text=True, stdin=subprocess.DEVNULL, timeout=10)

    empty = start(t.binary, "")
    assert empty.returncode == 2 and "ファイル名が空です" in empty.stderr, empty
    gone = start("/bin/sh", "-c", 'mkdir gone; cd gone; rmdir ../gone; exec "$0"', t.binary)
    assert gone.returncode == 1 and "現在のフォルダを開けません" in gone.stderr, gone
