"""usage: checks.py <spike-binary> <check>...   Each check prints one JSON line."""
import json, os, re, sys, time
sys.path.insert(0, os.path.dirname(__file__)); from tui import Tui
HERE = os.path.dirname(os.path.abspath(__file__)); DATA = os.path.join(HERE, ".data"); PY = sys.executable
CHILD = ["--", PY, os.path.join(HERE, "child_ime.py")]; QUIET = ["--", "/bin/cat"]
FLOOD = ["--", PY, "-c", "import sys\ni=0\nwhile True:\n i+=1; sys.stdout.write(f'\\x1b[3{i%8}mline {i} 日本語ログ出力 some output here\\x1b[0m\\r\\n')"]

def small():
    os.makedirs(DATA + "/small", exist_ok=True); p = DATA + "/small/Small.cs"
    open(p, "w").write("\nnamespace Demo;\n\npublic static class Program\n{\n" + "".join(f"    public static int Method{i}(int a) => a + {i}; // コメント {i}\n" for i in range(200)) + "}\n"); return p
def big(lines=200_000):
    d = f"{DATA}/big{lines}"; os.makedirs(d, exist_ok=True); p = d + "/Big.cs"
    if not os.path.exists(p):
        with open(p, "w") as f:
            f.write("\nnamespace Demo;\npublic static class Big\n{\n"); [f.write(f"    public static int Method{i}(int a) => a * {i}; // 行 {i}\n") for i in range(lines)]; f.write("}\n")
    return p
def start(binary, name, args):
    if os.path.basename(binary) == "fresh": args = ["--simple", "--no-plugins", "--no-upgrade-check", args[0]]
    return Tui([binary, *args], os.path.join(HERE, ".home_" + name + os.path.basename(binary)))
def ready(t, text="namespace"):
    until = time.perf_counter() + 25
    while time.perf_counter() < until and t.alive:
        t.pump(0.05, lambda t: t.find(text) is not None)
        if t.find(text): return (time.perf_counter() - t.t0) * 1000
    raise SystemExit("never ready:\n" + "\n".join(t.screen.display))
def pct(v, p): v = sorted(v); return round(v[min(len(v) - 1, int(len(v) * p))], 1)
def latency(t, n=60, gap=0.03):
    out, lost = [], 0
    for _ in range(n):
        x = t.screen.cursor.x; a = time.perf_counter(); t.send("x")
        b = t.pump(2, lambda t: t.frames and t.frames[-1][1] == x + 1)
        if b is None: lost += 1
        else: out.append((b - a) * 1000)
        t.pump(gap)
    return dict(n=len(out), lost=lost, p50=pct(out, .5) if out else None, p95=pct(out, .95) if out else None, max=pct(out, 1) if out else None)

def editor_caret(b):
    t = start(b, "ec", [small(), "--no-terminal"]); ready(t); t.pump(0.5); res = {}
    for s in ["日本語", "ｱｲｳ", "①○→※", "漢字とkana混在", "\U00020B9F"]:
        t.send(s); t.pump(0.4); exp, got = t.find(s), (t.frames[-1][1], t.frames[-1][2]); res[s] = dict(ok=exp == got, expected=exp, got=got); t.send("\r"); t.pump(0.2)
    t.close(); return dict(ok=all(v["ok"] for v in res.values()) and t.visible, cases=res)
def terminal_caret(b, sample=1.5):
    t = start(b, "tc" + os.environ.get("SPIKE_SETTLE_MS", "") + os.environ.get("SPIKE_OBEY_HIDE", ""), [small(), "--focus", "terminal", *CHILD]); ready(t, "spinner"); t.pump(0.5); res = {}; typed = "IME>"
    for s in ["", "日本語", "と\U00020B9Fる", "ok"]:
        if s: t.send(s); typed += s
        t.pump(0.6); mark = len(t.frames); t.pump(sample); exp = t.find(typed); fr = t.frames[mark:]
        res[s or "(empty)"] = dict(frames=len(fr), off=sum((x, y) != exp for _, x, y, _ in fr), hidden=sum(not v for *_, v in fr), expected=exp, last=fr[-1][1:3] if fr else None)
    t.close(); off, n = sum(v["off"] for v in res.values()), sum(v["frames"] for v in res.values())
    return dict(ok=n > 20 and off == 0 and all(v["expected"] and v["hidden"] == 0 for v in res.values()), off=off, frames=n, cases=res)
def terminal_caret_long(b): r = terminal_caret(b, 7); r.pop("cases"); return r
def terminal_caret_negative_control(b):
    os.environ["SPIKE_OBEY_HIDE"] = "1"; r = terminal_caret(b); del os.environ["SPIKE_OBEY_HIDE"]
    return dict(ok=not r["ok"], note="must be detected as broken", cases=r["cases"])
def flood_line(t):
    return max([int(m) for row in t.screen.display for m in re.findall(r"line (\d+) ", row)] or [0])
def flood(b):
    r = {}
    for name, child in (("quiet", QUIET), ("flood", FLOOD), ("quiet2", QUIET), ("flood2", FLOOD)):
        t = start(b, "fl", [small(), "--focus", "editor", *child]); ready(t); t.pump(1.0); b0, f0, a, l0, c0 = t.bytes, len(t.frames), time.perf_counter(), flood_line(t), t.cpu_seconds()
        r[name] = latency(t); s = time.perf_counter() - a; r[name].update(fps=round((len(t.frames) - f0) / s), out_kBps=round((t.bytes - b0) / s / 1000), lines_per_s=round((flood_line(t) - l0) / s), cpu_pct=round((t.cpu_seconds() - c0) / s * 100), rss=t.rss_mb()); t.close()
    return dict(ok=all(v["lost"] == 0 and v["p95"] < 33 for v in r.values()), cases=r)
def bigfile(b):
    t = start(b, "bf", [big(), "--no-terminal"]); ms = ready(t); t.pump(1.5); r = dict(size_MB=round(os.path.getsize(big()) / 1e6, 1), first_content_ms=round(ms), top=latency(t, 30))
    t.send("\x1b[1;5F"); t.pump(3); r["at_end"] = t.find("Method199999") is not None; t.send("\r"); t.pump(0.5); r["end"] = latency(t, 30); r["rss"] = t.rss_mb(); t.close()
    return dict(ok=r["at_end"] and r["top"]["lost"] + r["end"]["lost"] == 0 and max(r["top"]["p95"], r["end"]["p95"]) < 33, **r)
def scaling(b):
    r = {}
    for lines in (2_000, 20_000, 200_000):
        for hl in (True, False):
            t = start(b, "sc", [big(lines), "--no-terminal"] + ([] if hl else ["--no-highlight"])); ms = ready(t); t.pump(1.0); c, b0 = t.cpu_seconds(), t.bytes; v = latency(t, 25); r[f"{lines}{'' if hl else ' no-hl'}"] = dict(open_ms=round(ms), p50=v["p50"], p95=v["p95"], lost=v["lost"], cpu_ms_per_key=round((t.cpu_seconds() - c) * 1000 / 25), bytes_per_key=round((t.bytes - b0) / 25), rss=t.rss_mb()); t.close()
    return dict(ok=True, cases=r)
def profile(b):
    """Not for numbers: samples the process while typing, so the cost can be named."""
    import subprocess; r = {}
    for name, args in (("200k_nohl", [big(), "--no-terminal", "--no-highlight"]), ("2k_hl", [big(2_000), "--no-terminal"])):
        t = start(b, "pr", args); ready(t); t.pump(1.0); out = f"{DATA}/{name}.sample.txt"
        p = subprocess.Popen(["sample", str(t.pid), "3", "-file", out], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL); latency(t, 80); p.wait(); t.close(); r[name] = out
    return dict(ok=True, files=r)
def latency_rounds(b, rounds=5):
    """Alternates file sizes so drift favours neither. Per-key time ends when the frame's bytes arrive."""
    r = {n: [] for n in (2_000, 20_000, 200_000)}
    for _ in range(rounds):
        for n in r:
            t = start(b, "lr", [big(n), "--no-terminal"]); ready(t); t.pump(0.8); r[n].append(latency(t, 20)); t.close()
    return dict(ok=all(v["lost"] == 0 for l in r.values() for v in l), cases={n: dict(p50_per_round=[v["p50"] for v in l], p95_per_round=[v["p95"] for v in l]) for n, l in r.items()})
def kit(b):
    """The path a Windows tester follows: built-in child, F6, log file, Ctrl+Q."""
    log = DATA + "/kit.log"; t = start(b, "kt", [small(), "--log", log, "--focus", "terminal", "--", "self"]); ready(t, "spinner"); t.pump(0.5)
    t.send("日本語"); t.pump(0.8); pane = t.find("IME>日本語") == t.frames[-1][1:3]
    t.send("\x1b[17~"); t.pump(0.5); t.send("漢字"); t.pump(0.5); editor = t.find("漢字") == t.frames[-1][1:3]
    t.send("\x11"); t.pump(2); lines = open(log, encoding="utf-8-sig").read()
    holds = [float(m) for m in re.findall(r"settle hold=([\d.]+)", lines)]; r = dict(pane=pane, f6_editor=editor, exited=not t.alive, logged="pane text=日" in lines and "editor text=漢" in lines, settle_ms_p50=pct(holds, .5), settle_ms_p95=pct(holds, .95))
    t.close(); return dict(ok=pane and editor and r["exited"] and r["logged"], **r)
def idle(b):
    t = start(b, "id", [small(), "--focus", "editor", *QUIET]); ready(t); t.pump(3); c, f = t.cpu_seconds(), len(t.frames); t.pump(10); d = t.cpu_seconds() - c; r = dict(cpu_pct=round(d * 10, 1), frames=len(t.frames) - f, rss=t.rss_mb()); t.close()
    return dict(ok=r["cpu_pct"] < 1.0, **r)
if __name__ == "__main__":
    for c in sys.argv[2:]:
        try: r = globals()[c](sys.argv[1])
        except SystemExit as e: r = dict(ok=False, error=str(e)[:1500])
        print(json.dumps({"check": c, **r}, ensure_ascii=False), flush=True)
