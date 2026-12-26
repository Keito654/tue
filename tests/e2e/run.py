"""Runs every check_*.py against a built binary, each check in its own process, folder and pseudo-terminal.

    [KEYS=xterm,kitty] [LAG=0,0.15] python run.py <path to tue> [name filter]

KEYS names the kinds of terminal to run the checks in. LAG is the lag in each of them, or one for all; see tui.py.
"""
import concurrent.futures, glob, importlib, os, shutil, subprocess, sys, tempfile, time, traceback

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)


class Context:
    """What a check gets: a private folder, and a way to start the editor in it."""

    def __init__(self, binary, kitty=False, lag=0):
        self.binary = binary
        self.kitty = kitty
        self.lag = lag
        self.base = os.path.realpath(tempfile.mkdtemp(prefix="tue-e2e-"))
        self.root = self.base + "/work"
        self.apps = []
        os.makedirs(self.root)

    def path(self, name): return os.path.join(self.root, name)

    def write(self, name, text):
        os.makedirs(os.path.dirname(self.path(name)), exist_ok=True)
        with open(self.path(name), "w", encoding="utf-8", newline="") as f: f.write(text)

    def read(self, name):
        with open(self.path(name), encoding="utf-8", newline="") as f: return f.read()

    def write_bytes(self, name, data):
        with open(self.path(name), "wb") as f: f.write(data)

    def read_bytes(self, name):
        with open(self.path(name), "rb") as f: return f.read()

    def git(self, *args, check=True): return self.git_bytes(*args, check=check).decode()

    def git_bytes(self, *args, check=True):
        config = ["-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false", "-c", "init.defaultBranch=main"]
        return subprocess.run(["git", *config, *args], cwd=self.root, check=check, capture_output=True).stdout

    def start(self, *args, wait_for="ファイル(F)", env=None):
        from tui import Tui
        app = Tui([self.binary, *args], self.base + "/home", cwd=self.root, env=env, kitty=self.kitty, lag=self.lag)
        self.apps.append(app)
        app.wait(wait_for)
        if self.kitty and not app.reports_keys: app.pump(5, until=lambda a: a.reports_keys)
        assert app.reports_keys == self.kitty, "the editor did not ask for the other form of keys"
        return app

    def close(self):
        for app in self.apps: app.close()
        shutil.rmtree(self.base, ignore_errors=True)


SLOW = (
    "check_idle_editor_uses_almost_no_cpu",
    "check_changes_outside_show_up_and_idling_is_free",
    "check_an_idle_panel_costs_almost_nothing",
    "check_marks_blame_and_changes_from_outside",
    "check_a_full_disk_keeps_the_old_file",
    "check_a_shortcut_waits_for_its_second_key",
    "check_discard_and_new_branch",
    "check_letters_and_keys_typed_at_once_keep_their_order",
    "check_cursor_stays_at_the_input_of_a_repainting_program",
    "check_flood_keeps_the_editor_responsive",
)


def run_one(binary, mode, lag, module, name):
    context, started = Context(binary, mode == "kitty", lag), time.time()
    tui = importlib.import_module("tui")
    tui.COLS, tui.ROWS = 120, 40
    try:
        getattr(importlib.import_module(module), name)(context)
        return mode, module, name, None, time.time() - started
    except BaseException:
        screens = "\n".join(f"--- screen ---\n{app.text()}" for app in context.apps)
        return mode, module, name, f"{traceback.format_exc()}\n{screens}", time.time() - started
    finally:
        context.close()


def main():
    binary, wanted = os.path.abspath(sys.argv[1]), sys.argv[2] if len(sys.argv) > 2 else ""
    modes = [m.strip() for m in os.environ.get("KEYS", "xterm").split(",") if m.strip()] or ["xterm"]
    lags = [float(lag) for lag in (os.environ.get("LAG") or "0").split(",")]
    if len(lags) == 1: lags *= len(modes)
    assert len(lags) == len(modes), "LAG needs one number, or one for each of KEYS"
    lag_of = dict(zip(modes, lags))
    checks = []
    for file in sorted(glob.glob(HERE + "/check_*.py")):
        module = os.path.basename(file)[:-3]
        found = vars(importlib.import_module(module))
        names = [n for n in found if n.startswith("check_") and found[n]]
        checks += [(module, n) for n in names if wanted in f"{module}.{n}"]
    slow_rank = {name: i for i, name in enumerate(SLOW)}
    mode_rank = {mode: i for i, mode in enumerate(modes)}
    jobs = [(mode, module, name) for mode in modes for module, name in checks]
    jobs.sort(key=lambda job: (0 if job[2] in slow_rank else 1, mode_rank[job[0]], slow_rank.get(job[2], 0)))
    cpus = len(os.sched_getaffinity(0)) if hasattr(os, "sched_getaffinity") else (os.cpu_count() or 4)
    workers = min(10, max(4, cpus + 2))
    failed = 0
    with concurrent.futures.ProcessPoolExecutor(max_workers=workers) as pool:
        for done in concurrent.futures.as_completed([pool.submit(run_one, binary, mode, lag_of[mode], module, name) for mode, module, name in jobs]):
            mode, module, name, error, seconds = done.result()
            failed += error is not None
            label = f"{module}.{name}" + (f" [{mode}]" if len(modes) > 1 else "")
            print(f"{'FAIL' if error else 'ok  '} {label} ({seconds:.1f}s)" + (f"\n{error}" if error else ""), flush=True)
    print(f"{len(jobs) - failed} passed, {failed} failed")
    return 1 if failed or not jobs else 0


if __name__ == "__main__": sys.exit(main())
