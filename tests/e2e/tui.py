"""Drives a TUI in a pseudo-terminal and tracks where the real cursor ends each frame."""
import fcntl, os, pty, re, select, signal, struct, subprocess, termios, time
import pyte
COLS, ROWS = 120, 40
STRIP = re.compile(rb"\x1b\[[<>=?][0-9;]*[umpqn]|\x1bP.*?\x1b\\|\x1b\][^\x07\x1b]*(?:\x07|\x1b\\)|\x1b\[[0-9;]* q|\x1b\[\?[0-9;]*\$p|\x1b_.*?\x1b\\", re.S)
POINTER = re.compile(rb"\x1b\]22;([a-z-]*)\x1b\\")
SHAPE = re.compile(rb"\x1b\[(\d) q")
SYNC_START, SYNC_END = b"\x1b[?2026h", b"\x1b[?2026l"
ASKED = re.compile(rb"\x1b\[(?:6n|\?u|0?c|>1u)")

# With a lag, the app's output reaches the test that many seconds late, as from a slow machine. What follows the first frame after some input takes twice as long,
# because that frame often shows only that the app is busy. Every read is also cut inside the sequences that need an answer and inside its last one.
# Keys reach the app late as well, and act() returns before they do. Otherwise the app could have saved a file by then, and a check that reads it
# without waiting would pass here and fail on a slow machine.
CUTS = re.compile(rb"(?<=\x1b\[)(?=6n|\?u|0?c|>1u|[^\x1b]+\Z)")

# Terminals such as kitty and Ghostty report keys in another form to programs that ask for it.
KEY = re.compile(r"\x1b\[200~.*?\x1b\[201~|\x1b\[[0-9;<?]*[A-Za-z~]|\x1bO[A-Z]|\x1b[^\x1b]|[\x00-\x1f]", re.S)
KITTY_KEYS = {"\x1b": "\x1b[27u", "\x1b[Z": "\x1b[9;2u", "\x1bOR": "\x1b[13~", "\x1b[1;2R": "\x1b[13;2~", "\x00": "\x1b[32;5u", "\x1f": "\x1b[47;5u", "\x1c": "\x1b[92;5u", "\r": "\r", "\t": "\t"}


def as_kitty_reports(keys):
    def report(match):
        key = match.group()
        if key in KITTY_KEYS: return KITTY_KEYS[key]
        if len(key) == 1: return f"\x1b[{ord(key) + 0x60};5u"
        if len(key) == 2: return f"\x1b[{ord(key[1].lower())};{4 if key[1].isupper() else 3}u"
        return key
    return KEY.sub(report, keys)


class Tui:
    def __init__(self, cmd, home, cwd=None, env=None, kitty=False, lag=0):
        extra = env or {}
        self.kitty, self.lag = kitty, lag
        env = {**os.environ, "HOME": home, "TERM": "xterm-256color", "COLORTERM": "truecolor", "LANG": "en_US.UTF-8"}
        for k, d in dict(XDG_CONFIG_HOME="c", XDG_DATA_HOME="d", XDG_STATE_HOME="s", XDG_CACHE_HOME="k").items(): env[k] = f"{home}/{d}"
        env.update(extra)
        os.makedirs(home, exist_ok=True)
        size = struct.pack("HHHH", ROWS, COLS, 0, 0)
        self.pid, self.fd = pty.fork()
        if self.pid == 0:
            signal.signal(signal.SIGHUP, signal.SIG_DFL)
            fcntl.ioctl(0, termios.TIOCSWINSZ, size)
            if cwd: os.chdir(cwd)
            os.execvpe(cmd[0], cmd, env)
        os.set_inheritable(self.fd, False)
        fcntl.ioctl(self.fd, termios.TIOCSWINSZ, size)
        self.t0 = time.perf_counter()
        self.screen = pyte.Screen(COLS, ROWS); self.stream = pyte.ByteStream(self.screen)
        self.tail = b""; self._frames = []; self.visible = True; self.bytes = 0; self.alive = True; self.reports_keys = False; self.carry = b""; self.late = []; self.typed = []; self.is_first_frame = True; self.pointer = None; self.shape = None
    def _type(self, data):
        self.typed.append((time.perf_counter() + self.lag, data))
        self._deliver()
    def _deliver(self):
        while self.typed and self.typed[0][0] <= time.perf_counter():
            self.is_first_frame = True
            os.write(self.fd, self.typed.pop(0)[1])
    def _read(self):
        """Queues what the app has written. Nothing at all marks the end."""
        try: d = os.read(self.fd, 1 << 16)
        except OSError: d = b""
        arrived = time.perf_counter()  # before the lag, and before the slow Python screen model runs
        due = arrived + (self.lag if self.is_first_frame else 2 * self.lag)
        if SYNC_END in d: self.is_first_frame = False
        self.late += [(arrived, due, piece) for piece in (CUTS.split(d) if self.lag else [d])]
    def _feed(self, data, arrived):
        self.bytes += len(data); self.tail += data
        if pointers := POINTER.findall(self.tail): self.pointer = pointers[-1].decode()
        if shapes := SHAPE.findall(self.tail): self.shape = int(shapes[-1])
        while True:
            i = self.tail.find(SYNC_END)
            if i < 0: break
            part, self.tail = self.tail[:i + len(SYNC_END)], self.tail[i + len(SYNC_END):]
            self._apply(part); self._frames.append((arrived, self.screen.cursor.x, self.screen.cursor.y, self.visible))
        cut = self.tail.rfind(b"\x1b")
        if SYNC_START not in self.tail and (cut < 0 or len(self.tail) - cut > 64): self._apply(self.tail); self.tail = b""
    def _apply(self, d):
        for m in re.finditer(rb"\x1b\[\?25([hl])", d): self.visible = m.group(1) == b"h"
        self.stream.feed(STRIP.sub(b"", d))
    def _answer(self, data):
        """Answers what the app asks the terminal. A sequence can arrive split between two reads."""
        both = self.carry + data
        asked = {m.group() for m in ASKED.finditer(both) if m.end() > len(self.carry)}
        self.carry = both[-4:]
        if b"\x1b[6n" in asked: self._type(b"\x1b[%d;%dR" % (self.screen.cursor.y + 1, self.screen.cursor.x + 1))
        # The answer about keys has to come before the one about the kind of terminal, which every terminal gives.
        if self.kitty and b"\x1b[?u" in asked: self._type(b"\x1b[?0u")
        if asked & {b"\x1b[c", b"\x1b[0c"}: self._type(b"\x1b[?62;22c")
        if b"\x1b[>1u" in asked: self.reports_keys = True
    def _take(self, deadline):
        """Waits until some output is due and takes it in. Tells whether there was any before the deadline."""
        while self.alive:
            self._deliver()
            now = time.perf_counter()
            if self.late and self.late[0][1] <= now:
                arrived, _, data = self.late.pop(0)
                if not data: self.alive = False; return False
                self._answer(data); self._feed(data, arrived)
                return True
            has_ended = self.late and not self.late[-1][2]
            wake = min([deadline, *(due for _, due, _ in self.late[:1]), *(due for due, _ in self.typed[:1])])
            if select.select([] if has_ended else [self.fd], [], [], max(0, wake - now))[0]: self._read()
            elif now >= deadline: return False
        return False
    def pump(self, seconds, until=None):
        end = time.perf_counter() + seconds
        while self.alive and (now := time.perf_counter()) < end:
            # What is waited for can also be outside of the screen, such as a file.
            self._take(min(end, now + 0.02) if until else end)
            if self.alive and until and until(self): return self._frames[-1][0] if self._frames else time.perf_counter()
        return None
    def send(self, s):
        self._type((as_kitty_reports(s) if self.reports_keys else s).encode() if isinstance(s, str) else s)
    def find(self, text):
        """Cell position just after `text`, or None."""
        for y in range(ROWS):
            row = self.screen.buffer[y]; cells = [(x, row[x].data) for x in range(COLS) if row[x].data != ""]
            joined = "".join(c for _, c in cells); i = joined.rfind(text)
            if i < 0: continue
            n = 0
            for k, (x, c) in enumerate(cells):
                n += len(c)
                if n >= i + len(text): return (cells[k + 1][0] if k + 1 < len(cells) else COLS), y
        return None
    def text(self): return "\n".join(line.rstrip() for line in self.screen.display)
    def _is_cursor_after(self, text):
        _, x, y, _ = self._frames[-1]; row = self.screen.buffer[y]
        is_inside_wide_character = row[x].data == ""
        return not is_inside_wide_character and "".join(row[i].data for i in range(x)).endswith(text)
    def settle(self, quiet=0.25, limit=5):
        """Reads until the app has been silent for a moment. A key and the answer to it can be under way for three times the lag."""
        self._read_until_quiet(quiet + 3 * self.lag, limit)
    def _read_until_quiet(self, quiet, limit=5):
        last = time.perf_counter()
        end = last + limit
        while self.alive and time.perf_counter() < end:
            is_inside_frame = SYNC_START in self.tail
            if self._take(end if is_inside_frame else min(last + quiet, end)): last = time.perf_counter()
            elif not is_inside_frame: return
    def wait(self, text, seconds=10):
        """Waits until text is on the screen and returns the cell just after it."""
        if not self.find(text): self.pump(seconds, until=lambda t: t.find(text))
        self._read_until_quiet(0.01)
        at = self.find(text)
        assert at, f"{text!r} did not appear"
        return at
    def wait_gone(self, text, seconds=10):
        if self.find(text): self.pump(seconds, until=lambda t: not t.find(text))
        assert not self.find(text), f"{text!r} is still there"
    def wait_cursor_after(self, text, where="here"):
        """Waits until the cursor is right after a text, and checks that it stays there."""
        if not self._is_cursor_after(text): self.pump(10, until=lambda t: t._is_cursor_after(text))
        self._read_until_quiet(0.05)
        assert self._is_cursor_after(text), f"{where}: the cursor is at {self._frames[-1][1:3]}, not after {text!r}"
    def frame_count(self): return len(self._frames)
    def next_cursors(self, count):
        """Waits for that many frames and returns the cell of the cursor in each."""
        seen = len(self._frames)
        self.pump(10, until=lambda t: len(t._frames) >= seen + count)
        assert len(self._frames) >= seen + count, "the screen no longer changes"
        return [frame[1:3] for frame in self._frames[seen:seen + count]]
    def resize(self, rows, columns):
        self.screen.resize(rows, columns)
        fcntl.ioctl(self.fd, termios.TIOCSWINSZ, struct.pack("HHHH", rows, columns, 0, 0))
    def act(self, keys):
        """Sends raw key bytes. The app may not have reacted yet afterwards, so a check that needs the reaction has to wait for what it shows."""
        seen = self.bytes
        self.send(keys)
        self.pump(0 if self.lag else 0.5, until=lambda t: t.bytes > seen and SYNC_START not in t.tail)
        self._read_until_quiet(0.015)
    def press(self, *keys):
        """Sends raw key bytes apart from each other, as act does."""
        for key in keys: self.act(key)
    def run(self, command):
        """Runs a command that has no key."""
        self.press("\x1bOP", command, "\r")
    def click(self, text, button=0):
        """Clicks the last cell of a text on the screen. Button 2 is the right one."""
        x, y = self.wait(text)
        self.act(f"\x1b[<{button};{x};{y + 1}M\x1b[<{button};{x};{y + 1}m")
    def type_japanese(self, field="here", parts=("日本語", "𠮟る", "👍", "ﾊﾞﾅﾅ", "が")):
        """Types what an IME commits and checks that the text shows and the cursor stays right after it."""
        for part in parts:
            self.send(part)
            self.wait_cursor_after(part, field)
        return "".join(parts)
    def cpu_seconds(self):
        stat = f"/proc/{self.pid}/stat"
        if os.path.exists(stat):
            with open(stat) as f: fields = f.read().rsplit(")", 1)[1].split()
            return (int(fields[11]) + int(fields[12])) / os.sysconf("SC_CLK_TCK")
        t = subprocess.run(["ps", "-o", "time=", "-p", str(self.pid)], capture_output=True, text=True).stdout.strip()
        p = [float(x) for x in t.replace("-", ":").split(":")]; return sum(v * 60 ** i for i, v in enumerate(reversed(p)))
    def rss_mb(self): return int(subprocess.run(["ps", "-o", "rss=", "-p", str(self.pid)], capture_output=True, text=True).stdout or 0) // 1024
    def close_window(self):
        """Takes the terminal away from the app and waits until the app is gone."""
        os.close(self.fd); self.fd = None
        end = time.perf_counter() + 5
        while os.waitpid(self.pid, os.WNOHANG)[0] == 0:
            assert time.perf_counter() < end, "the app goes on without a terminal"
            time.sleep(0.005)
        self.pid = None
    def close(self):
        try:
            if self.pid: os.kill(self.pid, signal.SIGKILL); os.waitpid(self.pid, 0)
        except (ProcessLookupError, ChildProcessError): pass
        if self.fd: os.close(self.fd)
