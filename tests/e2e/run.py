"""Runs every check_*.py against a built binary, each check in its own process, folder and pseudo-terminal.

    [KEYS=kitty] [LAG=0.15] python run.py <path to tue> [name filter]
"""
import concurrent.futures, glob, importlib, os, shutil, subprocess, sys, tempfile, time, traceback

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)


class Context:
    """What a check gets: a private folder, and a way to start the editor in it."""

    def __init__(self, binary):
        self.binary = binary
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
        from tui import IS_KITTY, Tui
        app = Tui([self.binary, *args], self.base + "/home", cwd=self.root, env=env)
        self.apps.append(app)
        app.wait(wait_for)
        if IS_KITTY and not app.reports_keys: app.pump(5, until=lambda a: a.reports_keys)
        assert app.reports_keys == IS_KITTY, "the editor did not ask for the other form of keys"
        return app

    def close(self):
        for app in self.apps: app.close()
        shutil.rmtree(self.base, ignore_errors=True)


def run_one(binary, module, name):
    context, started = Context(binary), time.time()
    tui = importlib.import_module("tui")
    tui.COLS, tui.ROWS = 120, 40
    try:
        getattr(importlib.import_module(module), name)(context)
        return module, name, None, time.time() - started
    except BaseException:
        screens = "\n".join(f"--- screen ---\n{app.text()}" for app in context.apps)
        return module, name, f"{traceback.format_exc()}\n{screens}", time.time() - started
    finally:
        context.close()


def main():
    binary, wanted = os.path.abspath(sys.argv[1]), sys.argv[2] if len(sys.argv) > 2 else ""
    checks = []
    for file in sorted(glob.glob(HERE + "/check_*.py")):
        module = os.path.basename(file)[:-3]
        found = vars(importlib.import_module(module))
        names = [n for n in found if n.startswith("check_") and found[n]]
        checks += [(module, n) for n in names if wanted in f"{module}.{n}"]
    failed = 0
    with concurrent.futures.ProcessPoolExecutor(max_workers=max(2, (os.cpu_count() or 4) // 2)) as pool:
        for done in concurrent.futures.as_completed([pool.submit(run_one, binary, *c) for c in checks]):
            module, name, error, seconds = done.result()
            failed += error is not None
            print(f"{'FAIL' if error else 'ok  '} {module}.{name} ({seconds:.1f}s)" + (f"\n{error}" if error else ""), flush=True)
    print(f"{len(checks) - failed} passed, {failed} failed")
    return 1 if failed or not checks else 0


if __name__ == "__main__": sys.exit(main())
