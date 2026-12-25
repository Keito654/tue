import json, os, urllib.parse
import tui

CTRL_B, END, ENTER, DOWN, F6, F10 = "\x02", "\x1b[F", "\r", "\x1b[B", "\x1b[17~", "\x1b[21~"
HERE = os.path.dirname(os.path.abspath(__file__))
NAME = "文書/変更メモ.txt"


def fake_github(t):
    """Answers for tests/e2e/gh, which takes the place of the real command."""
    def answer(name, text): t.write(f"../github/{name}", text)

    file = urllib.parse.quote(NAME)
    answer("view-12.json", json.dumps(dict(title="メモを直す", author=dict(login="hanako"), state="OPEN", isDraft=False, body="説明です。\n\n" + "長い説明が続きます。" * 20,
        baseRefName="main", headRefName="topic", baseRefOid="base", headRefOid="head", changedFiles=2)))
    answer("files.jsonl", "".join(json.dumps(dict(path=path, oldPath=None, status=status, additions=1, deletions=deletions)) + "\n" for path, status, deletions in [(NAME, "modified", 1), ("new.txt", "added", 0)]))
    answer("start", "start1\n")
    answer(f"start1/{file}", "一行目\n前の行\n")
    answer(f"head/{file}", "一行目\n後の行\n")
    answer("head/new.txt", "追加した行\n")
    answer("list.json", json.dumps([dict(number=12, title="メモを直す", author=dict(login="hanako"), isDraft=False), dict(number=7, title="Fix the build", author=dict(login="taro"), isDraft=True)]))
    return dict(PATH=f"{HERE}:{os.environ['PATH']}", FAKE_GITHUB=t.path("../github"))


def check_a_pull_request_opens_from_the_command_line(t):
    app = t.start("https://github.com/octo/app/pull/12", env=fake_github(t))
    app.wait("#12 メモを直す")
    app.press(ENTER)
    app.wait("後の行")
    assert any("前の行" in row and "後の行" in row for row in app.text().split("\n")), "Both versions are not level."
    app.press(F6, DOWN, ENTER)
    app.wait("追加した行")
    with open(t.path("../github/log")) as log: assert not [line for line in log if not line.startswith(("api ", "pr view ", "pr list "))]


def check_a_pull_request_is_chosen_in_a_dialog(t):
    env = fake_github(t)
    t.git("init", "-q")
    t.git("remote", "add", "origin", "git@github.com:octo/app.git")
    app = t.start(env=env)
    app.press(F10, ENTER)
    app.click("プルリクエストを開く")
    app.wait("Fix the build")
    typed = app.type_japanese("pull request dialog")
    app.wait_gone("Fix the build")
    app.press(*["\x7f"] * len(typed))
    app.press("メモ", ENTER)
    app.wait("オープン  hanako")


def check_pull_requests_fit_a_small_screen(t):
    tui.COLS, tui.ROWS = 80, 24
    app = t.start("https://github.com/octo/app/pull/12", env=fake_github(t))
    app.wait("続きを表示")
    app.press(ENTER)
    app.wait("後の行")
    app.press(F10, ENTER)
    app.click("プルリクエストを開く")
    app.wait("origin が GitHub のリポジトリではない")
    app.type_japanese("dialog on a small screen")
