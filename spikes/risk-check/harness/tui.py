"""Drives a TUI in a pseudo-terminal and tracks where the real cursor ends each frame."""
import fcntl, os, pty, re, select, signal, struct, subprocess, termios, time
import pyte
COLS, ROWS = 120, 40
STRIP = re.compile(rb"\x1b\[[<>=?][0-9;]*[umpqn]|\x1bP.*?\x1b\\|\x1b\][^\x07\x1b]*(?:\x07|\x1b\\)|\x1b\[[0-9;]* q|\x1b\[\?[0-9;]*\$p|\x1b_.*?\x1b\\", re.S)
SYNC_END = b"\x1b[?2026l"
class Tui:
    def __init__(self, cmd, home, cwd=None):
        env = {**os.environ, "HOME": home, "TERM": "xterm-256color", "COLORTERM": "truecolor", "LANG": "en_US.UTF-8"}
        for k, d in dict(XDG_CONFIG_HOME="c", XDG_DATA_HOME="d", XDG_STATE_HOME="s", XDG_CACHE_HOME="k").items(): env[k] = f"{home}/{d}"
        os.makedirs(home, exist_ok=True)
        self.pid, self.fd = pty.fork()
        if self.pid == 0:
            if cwd: os.chdir(cwd)
            time.sleep(0.05); os.execvpe(cmd[0], cmd, env)
        fcntl.ioctl(self.fd, termios.TIOCSWINSZ, struct.pack("HHHH", ROWS, COLS, 0, 0))
        self.t0 = time.perf_counter() + 0.05
        self.screen = pyte.Screen(COLS, ROWS); self.stream = pyte.ByteStream(self.screen)
        self.tail = b""; self.frames = []; self.visible = True; self.bytes = 0; self.alive = True
    def _feed(self, data):
        arrived = time.perf_counter()  # before the slow Python screen model runs
        self.bytes += len(data); self.tail += data
        while True:
            i = self.tail.find(SYNC_END)
            if i < 0: break
            part, self.tail = self.tail[:i + len(SYNC_END)], self.tail[i + len(SYNC_END):]
            self._apply(part); self.frames.append((arrived, self.screen.cursor.x, self.screen.cursor.y, self.visible))
        # Hold back a partial escape sequence or a partial UTF-8 character.
        cut = self.tail.rfind(b"\x1b")
        if b"\x1b[?2026h" not in self.tail and (cut < 0 or len(self.tail) - cut > 64): self._apply(self.tail); self.tail = b""
    def _apply(self, d):
        for m in re.finditer(rb"\x1b\[\?25([hl])", d): self.visible = m.group(1) == b"h"
        self.stream.feed(STRIP.sub(b"", d))
    def pump(self, seconds, until=None):
        end = time.perf_counter() + seconds
        while time.perf_counter() < end:
            if not select.select([self.fd], [], [], 0.002)[0]: continue
            try: d = os.read(self.fd, 1 << 16)
            except OSError: self.alive = False; return None
            if not d: self.alive = False; return None
            if b"\x1b[6n" in d: os.write(self.fd, b"\x1b[%d;%dR" % (self.screen.cursor.y + 1, self.screen.cursor.x + 1))
            if re.search(rb"\x1b\[0?c", d): os.write(self.fd, b"\x1b[?62;22c")
            self._feed(d)
            if until and until(self): return self.frames[-1][0] if self.frames else time.perf_counter()
        return None
    def send(self, s): os.write(self.fd, s.encode() if isinstance(s, str) else s)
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
    def cpu_seconds(self):
        t = subprocess.run(["ps", "-o", "time=", "-p", str(self.pid)], capture_output=True, text=True).stdout.strip()
        p = [float(x) for x in t.replace("-", ":").split(":")]; return sum(v * 60 ** i for i, v in enumerate(reversed(p)))
    def rss_mb(self): return int(subprocess.run(["ps", "-o", "rss=", "-p", str(self.pid)], capture_output=True, text=True).stdout or 0) // 1024
    def close(self):
        try: os.kill(self.pid, signal.SIGKILL); os.waitpid(self.pid, 0)
        except (ProcessLookupError, ChildProcessError): pass
        os.close(self.fd)
