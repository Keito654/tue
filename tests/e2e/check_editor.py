import contextlib, errno, json, os, random, subprocess, sys, time

CTRL_D, CTRL_S, CTRL_W, CTRL_Q, CTRL_Z, END = "\x04", "\x13", "\x17", "\x11", "\x1a", "\x1b[F"


def check_japanese_is_typed_saved_and_undone(t):
    t.write("a.cs", "class 日本\n{\n}\n")
    app = t.start("a.cs", wait_for="class 日本")
    app.press(END)
    typed = app.type_japanese("editor")
    app.press(CTRL_S)
    app.wait("保存しました")
    assert t.read("a.cs") == f"class 日本{typed}\n{{\n}}\n", t.read("a.cs")
    app.press(CTRL_Z)
    app.wait("●")
    app.press(CTRL_S)
    app.wait_gone("●")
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
    app.press("\x1b", "\x0b", "S")
    app.wait("名前を付けて保存")
    app.press("\x7f" * 5)
    name = app.type_japanese("save as")
    app.press("\r")
    app.wait("保存しました")
    assert t.read(name) == "本文\n"


def check_replace_and_open_folder_accept_japanese(t):
    t.write("a.txt", "本文\n")
    name = "日本語𠮟る👍ﾊﾞﾅﾅが"
    t.write(f"sub/{name}/中のファイル.txt", "")
    app = t.start("a.txt", wait_for="本文")
    app.press("\x12", "本文", "\t")
    text = app.type_japanese("replacement")
    app.press("\r", "\x1b", CTRL_S)
    app.wait("a.txt を保存しました")
    assert t.read("a.txt") == text + "\n", t.read("a.txt")
    app.press(CTRL_W, "\x0f", t.path("sub") + "/")
    assert app.type_japanese("open folder") == name
    app.press("\r")
    app.wait("中のファイル.txt")


def check_split_panes_show_the_same_text(t):
    t.write("a.txt", "本文\n")
    app = t.start("a.txt", wait_for="本文")
    app.press("\x1bv")
    app.click("分割 ")
    app.click(" 右に分割")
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


def check_several_carets_type_japanese(t):
    t.write("a.cs", "値 = 値 + 値;\n")
    app = t.start("a.cs", wait_for="値 = 値")
    app.press(CTRL_D, CTRL_D, CTRL_D)
    app.wait("3 カーソル")
    app.send("合計"); app.wait("合計 = 合計 + 合計;")
    app.press("\x1b", CTRL_S)
    app.wait("a.cs を保存しました")
    assert t.read("a.cs") == "合計 = 合計 + 合計;\n", t.read("a.cs")
    app.press(CTRL_Z)
    app.wait("●")
    app.press(CTRL_S)
    app.wait_gone("●")
    assert t.read("a.cs") == "値 = 値 + 値;\n", t.read("a.cs")


def check_brackets_and_quotes_come_in_pairs(t):
    t.write("settings.json", json.dumps({"editor": {"autoClosing": {"brackets": True, "quotes": True}}}))
    t.write("a.cs", "\n値;\n")
    app = t.start("--config", t.path("settings.json"), "a.cs", wait_for="C#")
    app.press("f", "(", '"', "あ", '"', ")", "[", "\x7f", "\x1b[B", "\x1b[H", CTRL_D, "{", CTRL_S)
    app.wait("a.cs を保存しました")
    assert t.read("a.cs") == 'f("あ")\n{値};\n', t.read("a.cs")


def check_a_long_line_wraps_at_the_right_edge(t):
    t.write("settings.json", json.dumps({"editor": {"wordWrap": True}}))
    line = "かきくけこ、" * 40
    t.write("a.txt", f"{line}\n次の行\n")
    app = t.start("--config", t.path("settings.json"), "a.txt", wait_for="次の行")
    assert app.text().count("か") == app.text().count("、") == 40, app.text()
    app.press(END)
    typed = app.type_japanese("wrapped line")
    app.resize(39, 90)
    app.press("\x1b[D", "\x1b[C", CTRL_S)
    app.wait("a.txt を保存しました")
    assert t.read("a.txt") == f"{line}{typed}\n次の行\n", t.read("a.txt")


def check_alt_z_wraps_what_the_bottom_bar_scrolls_and_is_kept(t):
    def rows():
        """The cells where the text starts in the rows of the long line, and all of its text."""
        found = []
        for y in range(app.screen.lines):
            row = app.screen.buffer[y]
            cells = [x for x in range(app.screen.columns) if row[x].data and row[x].data in "あいうえお"]
            if cells: found.append((cells[0], "".join(row[x].data for x in cells)))
        return [start for start, _ in found], "".join(text for _, text in found)

    line = "あいうえお" * 40
    t.write("a.txt", f"    {line}\n次の行\n")
    app = t.start("a.txt", wait_for="次の行")
    app.wait("▄")
    assert len(rows()[0]) == 1, app.text()
    app.press(END)
    app.wait_cursor_after("お")
    app.press("\x1bz")
    app.wait_gone("▄")
    app.press(CTRL_Q)
    app.pump(10)
    assert not app.alive

    app = t.start("a.txt", wait_for="次の行")
    starts, text = rows()
    assert "▄" not in app.text() and text == line and len(starts) > 1 and len(set(starts)) == 1, (starts, app.text())
    app.press("\x1bz")
    app.wait("▄")


def check_line_comments_are_added_removed_and_toggled(t):
    before = "int 値;\n// int b;\n"
    t.write("a.cs", before)
    app = t.start("a.cs", wait_for="int 値")
    app.press("\x01")
    for keys, after in (("\x0b\x03", "// int 値;\n// // int b;\n"), ("\x0b\x15", before), ("\x0b\x15", "int 値;\nint b;\n"), ("\x1f", "// int 値;\n// int b;\n")):
        app.press(*keys)
        app.wait("●")
        app.press(CTRL_S)
        app.wait_gone("●")
        assert t.read("a.cs") == after, (keys, t.read("a.cs"))


def check_block_comments_are_toggled(t):
    before = "値 { }\n"
    t.write("a.css", before)
    app = t.start("a.css", wait_for="値")
    for key, after in (("\x1bA", "/*  */値 { }\n"), ("\x1bA", before), ("\x1f", "/* 値 { } */\n"), ("\x1f", before)):
        app.press(key)
        app.wait("●")
        app.press(CTRL_S)
        app.wait_gone("●")
        assert t.read("a.css") == after, (key, t.read("a.css"))


def check_idle_editor_uses_almost_no_cpu(t):
    t.write("a.cs", "class A { }\n" * 2000)
    app = t.start("a.cs", wait_for="class A")
    app.act("\x1b[<35;60;10M")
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


def check_letters_and_keys_typed_at_once_keep_their_order(t):
    t.write("a.txt", "")
    app, dice = t.start("a.txt"), random.Random(1)
    typed, after = "", ""
    for _ in range(300):
        burst = ""
        for _ in range(dice.randint(1, 6)):
            key = dice.choice([*"日本語あいう𠮟👍ab", "\x7f", "\x7f", "\r", "\r", "\x13"])
            burst += key
            if key == "\x7f": typed = typed[:-1]
            elif key == "\r": typed += "\n"
            elif key != "\x13": typed += key
            elif typed + after and not (typed + after).endswith("\n"): after = "\n"  # Saving ends the last line. The cursor stays before that.
        app.send(burst); app.pump(dice.choice([0, 0.002, 0.01]))
    app.send("\x13")
    want = (typed + after).rstrip("\n")
    app.pump(20, until=lambda _: t.read("a.txt").rstrip("\n") == want)
    got = t.read("a.txt").rstrip("\n")
    assert got == want, f"\n got {got!r}\nwant {want!r}"


def check_a_full_disk_keeps_the_old_file(t):
    with small_disk(t) as disk:
        path, filler, old = disk + "/日本語.txt", disk + "/filler", "元の行\n" * 100
        with open(path, "w", encoding="utf-8") as f: f.write(old)
        before = os.stat(path).st_mtime_ns
        fill(filler)
        os.makedirs(t.path("tmp"))
        app = t.start(path, env={"TMPDIR": t.path("tmp")})
        app.press("\x1b[200~" + "新しい行\n" * 3000 + "\x1b[201~", "\x13")
        app.wait("保存できません")
        app.settle(2.5)
        app.wait("保存できません")
        with open(path, encoding="utf-8") as f: assert f.read() == old
        assert os.stat(path).st_mtime_ns // 100 == before // 100, (os.stat(path).st_mtime_ns, before)  # .NET counts in 100 ns.
        os.remove(filler)
        app.press("\x13")
        app.wait("日本語.txt を保存しました")
        with open(path, encoding="utf-8") as f: assert f.read() == "新しい行\n" * 3000 + old
        assert os.listdir(t.path("tmp")) == []
        t.apps.remove(app)
        app.close()


@contextlib.contextmanager
def small_disk(t):
    if sys.platform != "darwin":
        yield "/small/" + ("kitty" if t.kitty else "xterm")  # linux.sh and ci.yml provide them.
        return
    image, disk = t.base + "/small.dmg", t.base + "/small"
    subprocess.run(["hdiutil", "create", "-quiet", "-size", "1m", "-fs", "HFS+", image], check=True)
    subprocess.run(["hdiutil", "attach", "-quiet", "-nobrowse", "-noautoopen", "-mountpoint", disk, image], check=True)
    try: yield disk
    finally:
        for attempt in range(5):
            result = subprocess.run(["hdiutil", "detach", "-quiet", "-force", disk])
            if result.returncode == 0 or not os.path.ismount(disk): break
            if attempt == 4: result.check_returncode()
            time.sleep(0.2)


def fill(path):
    file = os.open(path, os.O_WRONLY | os.O_CREAT)
    for size in (65536, 4096, 512):
        try:
            while True: os.write(file, b"x" * size)
        except OSError as e: assert e.errno == errno.ENOSPC, e
    os.close(file)


def check_a_shortcut_waits_for_its_second_key(t):
    t.write("a.txt", "1行目\n2行目\n3行目\n4行目\n")
    app = t.start("a.txt")
    for between in (lambda: app.send("\x1b[<35;60;10M"), lambda: app.resize(39, 120), lambda: app.settle(2)):
        app.press("\x0b"); app.wait("次のキーを待っています")
        between(); app.settle(0.1)
        app.press("k"); app.wait_gone("次のキーを待っています")
    app.press("\x13"); app.wait("a.txt を保存しました")
    assert t.read("a.txt") == "4行目\n", t.read("a.txt")
