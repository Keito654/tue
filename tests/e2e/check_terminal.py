import fcntl, json, os, shutil, struct, subprocess, sys, termios, time

CTRL_C, CTRL_D, CTRL_Q, CTRL_T, CTRL_U = "\x03", "\x04", "\x11", "\x14", "\x15"
KANA = "ﾊﾞﾅﾅ ﾊﾟﾝ"
# A plain UTF-8 locale that exists on every system.
LOCALE = {"LC_ALL": "en_US.UTF-8" if sys.platform == "darwin" else "C.UTF-8"}


def start(t, script="", files=()):
    """Opens the editor and its terminal panel, where bash runs a script or shows a prompt."""
    prompt = "export PS1='> ' BASH_SILENCE_DEPRECATION_WARNING=1; exec /bin/bash --norc --noprofile"
    t.write("settings.json", json.dumps({"terminal": {"shell": "/bin/bash", "args": ["-c", script or prompt]}}))
    app = t.start("--config", t.path("settings.json"), *files, env=LOCALE)
    app.send(CTRL_T)
    if not script: app.wait("│>")
    return app


def is_running(pid):
    state = subprocess.run(["ps", "-o", "stat=", "-p", pid], capture_output=True, text=True).stdout.strip()
    return state != "" and not state.startswith("Z")


def see(app, text, seconds=5):
    """Waits for text while the screen keeps changing, and returns the cell after it."""
    app.pump(seconds, until=lambda a: a.find(text))
    at = app.find(text)
    assert at, f"{text!r} did not appear"
    return at


def wait_for(condition, what, app, seconds=5):
    end = time.time() + seconds
    while not condition():
        assert time.time() < end, f"timed out: {what}"
        app.pump(0.05)


def check_japanese_reaches_a_program(t):
    app = start(t)
    app.press("cat > out.txt\r")
    typed = app.type_japanese("cat")
    app.press(" " + KANA)
    assert app.cursor() == app.wait(KANA), f"cursor {app.cursor()} is not after {KANA}"
    app.press("か\u3099👨‍👩‍👧", "\r", CTRL_D, "echo end\r")
    app.wait("│end")
    assert t.read("out.txt") == f"{typed} {KANA}か\u3099👨‍👩‍👧\n", t.read("out.txt")


def check_keys_typed_at_once_keep_their_order(t):
    app = start(t)
    app.send("消える\x15echo 日本語\x7f\x7f𠮟👍\x7f ﾊﾞﾅﾅ\x7f > out.txt\r")
    wait_for(lambda: os.path.exists(t.path("out.txt")) and t.read("out.txt"), "the file", app)
    assert t.read("out.txt") == "日𠮟 ﾊﾞﾅ\n", t.read("out.txt")


def check_japanese_at_the_zsh_prompt(t):
    if not shutil.which("zsh"): return
    app = start(t, "PS1='> ' exec zsh -f")
    app.wait("│>")
    app.press("echo ")
    typed = app.type_japanese("zsh")
    app.press(" " + KANA)
    assert app.cursor() == app.wait(KANA), app.cursor()
    app.press(" > out.txt\r")
    wait_for(lambda: os.path.exists(t.path("out.txt")) and t.read("out.txt"), "the file", app)
    assert t.read("out.txt") == f"{typed} {KANA}\n", t.read("out.txt")


def check_japanese_in_vi(t):
    app = start(t, "exec vi -u NONE -N 日本語.txt")
    app.wait("~")
    app.press("i")
    typed = app.type_japanese("vi")
    app.press(KANA)
    assert app.cursor() == app.wait(KANA), app.cursor()
    app.press("\x1b", ":wq\r")
    app.wait_gone("1: ")
    assert t.read("日本語.txt") == typed + KANA + "\n", t.read("日本語.txt")


REPAINTING = r"""
import os, select, sys, tty
tty.setraw(0)
text, n = b"", 0
os.write(1, b"\x1b[?25l\x1b[2J")
while b"\x03" not in text:
    n += 1
    shown = text.decode(errors="ignore")
    # Several writes for one frame, and the cursor passes over the whole screen.
    for part in (f"\x1b[1;1Hspinner {n}", f"\x1b[8;20Htokens {n * 7}", f"\x1b[4;1H\x1b[KIME>{shown}"): os.write(1, part.encode())
    if select.select([0], [], [], 0.03)[0]: text += os.read(0, 4096)
"""


def check_cursor_stays_at_the_input_of_a_repainting_program(t):
    t.write("repaint.py", REPAINTING)
    app = start(t, f"exec '{sys.executable}' repaint.py")
    see(app, "IME>")
    for part in ["日本語", "𠮟る", "👍", KANA, "が"]:
        app.send(part)
        end = see(app, part)
        seen = len(app.frames)
        app.pump(0.6)
        frames = app.frames[seen:]
        assert len(frames) > 5, "the program stopped painting"
        assert all(f[1:3] == end for f in frames), f"after {part!r} the cursor left {end}: {[f[1:3] for f in frames]}"


def check_nothing_survives_the_editor(t):
    app = start(t)
    app.press("echo $$ > shell1; sleep 1000 & echo $! > background; sh -c 'echo $$ > foreground; exec sleep 1000'\r")
    app.click("表示(V)")
    app.click("ターミナルを右に分割して開く")
    # This shell ignores the first request to end.
    app.press("trap '' HUP; echo $$ > shell2\r")
    files = ["shell1", "background", "foreground", "shell2"]
    wait_for(lambda: all(os.path.exists(t.path(f)) and t.read(f).endswith("\n") for f in files), "the programs to start", app)
    pids = [t.read(f).strip() for f in files]
    assert all(is_running(pid) for pid in pids)
    app.press(CTRL_Q)
    wait_for(lambda: not app.alive, "the editor to end", app)
    left = [name for name, pid in zip(files, pids) if is_running(pid)]
    assert not left, f"still running: {left}"


def check_flood_keeps_the_editor_responsive(t):
    t.write("a.txt", "")
    app = start(t, files=["a.txt"])
    app.send("yes 日本語の行がずっと続きます\r")
    see(app, "続きます")
    app.pump(0.5)
    before = app.rss_mb()
    app.send("\x1b[17;2~")  # Shift+F6 moves up to the editor, the output stays visible.
    slowest = 0
    for typed in ["a", "ab", "abc", "abcd", "abcde"]:
        app.pump(0.1)
        started = time.perf_counter()
        app.send(typed[-1])
        shown = app.pump(3, until=lambda a: a.find("1   " + typed))
        assert shown, "typing did not show"
        slowest = max(slowest, shown - started)
    grown = app.rss_mb() - before
    app.send("\x1b[17~" + CTRL_C + CTRL_U + "echo do''ne\r")
    see(app, "│done")
    print(f"slowest key {slowest * 1000:.0f} ms, memory +{grown} MB")
    assert slowest < 0.25 and grown < 30, f"a key took {slowest:.3f} s, memory grew by {grown} MB"
    app.settle()
    cpu = app.cpu_seconds()
    app.pump(2)
    assert app.cpu_seconds() - cpu < 0.1, "an idle terminal uses the CPU"


def check_program_follows_the_window_size(t):
    app = start(t, "trap 'stty size' WINCH; stty size; while :; do sleep 0.05; done")
    app.wait("11 87")
    app.press("\x1bt")
    app.wait("37 87")
    app.press("\x02")
    app.wait("37 120")
    fcntl.ioctl(app.fd, termios.TIOCSWINSZ, struct.pack("HHHH", 24, 80, 0, 0))
    app.wait("21 80")
