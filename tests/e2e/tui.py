"""Drives a TUI in a pseudo-terminal and tracks where the real cursor ends each frame."""
import fcntl, os, pty, re, select, signal, struct, subprocess, termios, time
import pyte
COLS, ROWS = 120, 40
STRIP = re.compile(rb"\x1b\[[<>=?][0-9;]*[umpqn]|\x1bP.*?\x1b\\|\x1b\][^\x07\x1b]*(?:\x07|\x1b\\)|\x1b\[[0-9;]* q|\x1b\[\?[0-9;]*\$p|\x1b_.*?\x1b\\", re.S)
SYNC_START, SYNC_END = b"\x1b[?2026h", b"\x1b[?2026l"
POINTER = re.compile(rb"\x1b\]22;([a-z-]*)\x1b\\")
ASKED = re.compile(rb"\x1b\[(?:6n|\?u|0?c|>1u)")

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
    def __init__(self, cmd, home, cwd=None, env=None, kitty=False):
        extra = env or {}
        self.kitty = kitty
        env = {**os.environ, "HOME": home, "TERM": "xterm-256color", "COLORTERM": "truecolor", "LANG": "en_US.UTF-8"}
        for k, d in dict(XDG_CONFIG_HOME="c", XDG_DATA_HOME="d", XDG_STATE_HOME="s", XDG_CACHE_HOME="k").items(): env[k] = f"{home}/{d}"
        env.update(extra)
        os.makedirs(home, exist_ok=True)
        size = struct.pack("HHHH", ROWS, COLS, 0, 0)
        self.pid, self.fd = pty.fork()
        if self.pid == 0:
            fcntl.ioctl(0, termios.TIOCSWINSZ, size)
            if cwd: os.chdir(cwd)
            os.execvpe(cmd[0], cmd, env)
        fcntl.ioctl(self.fd, termios.TIOCSWINSZ, size)
        self.t0 = time.perf_counter()
        self.screen = pyte.Screen(COLS, ROWS); self.stream = pyte.ByteStream(self.screen)
        self.tail = b""; self.frames = []; self.visible = True; self.bytes = 0; self.alive = True; self.reports_keys = False; self.carry = b""; self.pointer = None; self.shape = None
    def _feed(self, data):
        arrived = time.perf_counter()  # before the slow Python screen model runs
        self.bytes += len(data); self.tail += data
        if shapes := POINTER.findall(self.tail): self.pointer = shapes[-1].decode()
        while True:
            i = self.tail.find(SYNC_END)
            if i < 0: break
            part, self.tail = self.tail[:i + len(SYNC_END)], self.tail[i + len(SYNC_END):]
            self._apply(part); self.frames.append((arrived, self.screen.cursor.x, self.screen.cursor.y, self.visible))
        cut = self.tail.rfind(b"\x1b")
        if SYNC_START not in self.tail and (cut < 0 or len(self.tail) - cut > 64): self._apply(self.tail); self.tail = b""
    def _apply(self, d):
        for m in re.finditer(rb"\x1b\[\?25([hl])", d): self.visible = m.group(1) == b"h"
        self.stream.feed(STRIP.sub(b"", d))
    def _read_once(self):
        try: d = os.read(self.fd, 1 << 16)
        except OSError: self.alive = False; return False
        if not d: self.alive = False; return False
        both = self.carry + d
        asked = {m.group() for m in ASKED.finditer(both) if m.end() > len(self.carry)}
        for m in re.finditer(rb"\x1b\[(\d) q", both): self.shape = int(m.group(1))
        self.carry = both[-4:]
        if b"\x1b[6n" in asked: os.write(self.fd, b"\x1b[%d;%dR" % (self.screen.cursor.y + 1, self.screen.cursor.x + 1))
        # The answer about keys has to come before the one about the kind of terminal, which every terminal gives.
        if self.kitty and b"\x1b[?u" in asked: os.write(self.fd, b"\x1b[?0u")
        if asked & {b"\x1b[c", b"\x1b[0c"}: os.write(self.fd, b"\x1b[?62;22c")
        if b"\x1b[>1u" in asked: self.reports_keys = True
        self._feed(d)
        return True
    def pump(self, seconds, until=None):
        end = time.perf_counter() + seconds
        while self.alive:
            left = end - time.perf_counter()
            if left <= 0: break
            if not select.select([self.fd], [], [], min(0.005 if until else 0.02, left))[0]:
                if until and until(self): return self.frames[-1][0] if self.frames else time.perf_counter()
                continue
            if not self._read_once(): return None
            if until and until(self): return self.frames[-1][0] if self.frames else time.perf_counter()
        return None
    def send(self, s): os.write(self.fd, (as_kitty_reports(s) if self.reports_keys else s).encode() if isinstance(s, str) else s)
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
    def cursor(self): return self.frames[-1][1:3]
    def is_right_after(self, text):
        """Whether the cursor is on the cell just after `text`. The same text can be on the screen in other places."""
        x, y = self.cursor()
        row = self.screen.buffer[y]
        return "".join(row[i].data for i in range(x)).endswith(text) and (x == COLS or row[x].data != "")
    def settle(self, quiet=0.25, limit=5):
        """Reads until the app has been silent for a moment."""
        now = time.perf_counter()
        last, end = now, now + limit
        while self.alive and now < end:
            wait = min(last + quiet, end) - now
            timeout = max(0.0, wait if wait > 0 else (end - now if SYNC_START in self.tail else 0.0))
            if select.select([self.fd], [], [], timeout)[0]:
                if not self._read_once(): return
                now = time.perf_counter()
                last = now
            else:
                now = time.perf_counter()
                if now >= last + quiet and SYNC_START not in self.tail: return
    def wait(self, text, seconds=10):
        """Waits until text is on the screen and returns the cell just after it."""
        if not self.find(text): self.pump(seconds, until=lambda t: t.find(text))
        self.settle(0.01)
        at = self.find(text)
        assert at, f"{text!r} did not appear"
        return at
    def wait_gone(self, text, seconds=10):
        if self.find(text): self.pump(seconds, until=lambda t: not t.find(text))
        assert not self.find(text), f"{text!r} is still there"
    def resize(self, rows, columns):
        self.screen.resize(rows, columns)
        fcntl.ioctl(self.fd, termios.TIOCSWINSZ, struct.pack("HHHH", rows, columns, 0, 0))
    def act(self, keys):
        """Sends raw key bytes and waits for the app's reaction. Some keys have none."""
        seen = self.bytes
        self.send(keys)
        self.pump(0.5, until=lambda t: t.bytes > seen and SYNC_START not in t.tail)
        self.settle(0.015)
    def press(self, *keys):
        """Sends raw key bytes one by one, letting the app react to each."""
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
            self.pump(10, until=lambda t: t.is_right_after(part))
            self.settle(0.05)
            assert self.is_right_after(part), f"{field}: cursor {self.cursor()} is not after {part!r}, last found at {self.find(part)}"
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
