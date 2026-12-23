"""Compares the memory of cs-ttt and ttt after the same work, at rest and at its peak.

    python memory.py <path to cs-ttt> <path to ttt> [repetitions] [scene ...]

macOS reports the footprint that Activity Monitor shows, Linux the resident set size. Medians, in MB.
"""
import concurrent.futures, glob, os, re, shutil, statistics, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
CTRL_K, CTRL_T, DOWN = "\x0b", "\x14", "\x1b[B"
OPEN_FIRST_CHANGE = [CTRL_K, "c", DOWN, "\r"]
# Name: folder, file to open, keys, and a text that shows that the work is done.
SCENES = {
    "one small file": ("project", "Program.cs", [], "Program"),
    "100,000 lines": ("project", "big.cs", [], "using"),
    "explorer": ("project", "Program.cs", [CTRL_K, "e"], "ChangeMarks.cs"),
    "search": ("project", "Program.cs", [CTRL_K, "f", "public"], "public"),
    "changes": ("project", "Program.cs", [CTRL_K, "c"], "changed.cs"),
    "terminal": ("project", "Program.cs", [CTRL_T, "seq 1 3000\r"], "3000"),
    "diff, 300 lines": ("diff-300", None, OPEN_FIRST_CHANGE, "edited"),
    "diff, 100,000 lines": ("diff-100000", None, OPEN_FIRST_CHANGE, "edited"),
    "conflict, 300 lines": ("conflict-300", None, OPEN_FIRST_CHANGE, "theirs"),
    "conflict, 100,000 lines": ("conflict-100000", None, OPEN_FIRST_CHANGE, "theirs"),
}


def git(folder, *args, check=True):
    config = ["-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false", "-c", "init.defaultBranch=main"]
    subprocess.run(["git", *config, *args], cwd=folder, check=check, capture_output=True)


def write(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as f: f.write(text)


def make_material(base):
    project, source = base + "/project", []
    os.makedirs(project)
    for file in sorted(glob.glob(HERE + "/../../src/CsTtt*/**/*.cs", recursive=True)):
        if re.search(r"/(bin|obj)/", file): continue
        with open(file, encoding="utf-8-sig") as f: source += f.read().splitlines()
        shutil.copy(file, project)
    write(project + "/big.cs", "\n".join((source * (100_000 // len(source) + 1))[:100_000]) + "\n")
    write(project + "/changed.cs", "class A;\n")
    git(project, "init"); git(project, "add", "-A"); git(project, "commit", "-m", "base")
    write(project + "/changed.cs", "class B;\n")
    for count in (300, 100_000):
        def lines(word): return "".join(f"    var line{i} = {i}; // 行{word if i in (5, count // 3, count * 2 // 3) else ''}\n" for i in range(count))

        for kind in ("diff", "conflict"):
            folder = f"{base}/{kind}-{count}"
            write(folder + "/a.cs", lines("")); git(folder, "init"); git(folder, "add", "-A"); git(folder, "commit", "-m", "base")
            if kind == "conflict":
                git(folder, "checkout", "-b", "other"); write(folder + "/a.cs", lines(" theirs")); git(folder, "commit", "-am", "theirs")
                git(folder, "checkout", "main"); write(folder + "/a.cs", lines(" ours")); git(folder, "commit", "-am", "ours")
                git(folder, "merge", "other", check=False)
            else: write(folder + "/a.cs", lines(" edited"))


def memory(pid):
    if sys.platform == "darwin":
        report = subprocess.run(["footprint", "-f", "bytes", "-p", str(pid)], capture_output=True, text=True, check=True).stdout
        return [int(re.search(name + r": (\d+) B", report).group(1)) / 2**20 for name in ("Footprint", "phys_footprint_peak")]
    with open(f"/proc/{pid}/status") as f: report = f.read()
    return [int(re.search(name + r":\s+(\d+) kB", report).group(1)) / 2**10 for name in ("VmRSS", "VmHWM")]


def measure(binary, base, scene):
    from tui import Tui
    folder, file, keys, proof = SCENES[scene]
    home = tempfile.mkdtemp(dir=base)
    app = Tui([binary, ".", *([file] if file else [])], home, cwd=f"{base}/{folder}")
    try:
        app.settle(1, 15)
        for key in keys: app.send(key); app.pump(0.15); app.settle(0.8, 10)
        app.wait(proof)
        app.settle(1, 10)
        return memory(app.pid)
    except AssertionError as e: raise AssertionError(f"{binary}, {scene}: {e}\n{app.text()}")
    finally: app.close()


def main():
    editors, repetitions = [os.path.abspath(p) for p in sys.argv[1:3]], int(sys.argv[3]) if len(sys.argv) > 3 else 5
    scenes = sys.argv[4:] or list(SCENES)
    for editor in editors:
        if not (os.path.isfile(editor) and os.access(editor, os.X_OK)): sys.exit(f"{editor} is not a program")
    base = os.path.realpath(tempfile.mkdtemp(prefix="cs-ttt-memory-"))
    try:
        make_material(base)
        jobs = [(editor, base, scene) for i in range(repetitions) for scene in scenes for editor in editors[::1 if i % 2 == 0 else -1]]
        with concurrent.futures.ProcessPoolExecutor(max_workers=4) as pool: results = list(zip(jobs, pool.map(measure, *zip(*jobs))))
    finally: shutil.rmtree(base, ignore_errors=True)
    print(f"{'':24}  {'at rest':^30}  {'peak':^30}\n{'':24}" + f"  {'cs-ttt':>9} {'ttt':>9} {'more':>10}" * 2)
    for scene in scenes:
        row = f"{scene:24}"
        for i in (0, 1):
            ours, theirs = (statistics.median(r[i] for (e, _, s), r in results if (e, s) == (editor, scene)) for editor in editors)
            row += f"  {ours:9.1f} {theirs:9.1f} {ours - theirs:+10.1f}"
        print(row)


if __name__ == "__main__": main()
