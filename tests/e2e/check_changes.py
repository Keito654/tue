import os

CHANGES, UP, DOWN, ESC, ENTER = ("\x0b", "c"), "\x1b[A", "\x1b[B", "\x1b", "\r"
ENV = {"GIT_CONFIG_GLOBAL": "/dev/null", "GIT_CONFIG_NOSYSTEM": "1", "GIT_AUTHOR_NAME": "山田 太郎", "GIT_AUTHOR_EMAIL": "t@example.com",
       "GIT_COMMITTER_NAME": "山田 太郎", "GIT_COMMITTER_EMAIL": "t@example.com"}


def repository(t, **files):
    t.git("init", "-b", "main")
    for name, text in {"議事録 ぎ.txt": "一\n二\n三\n", **files}.items(): t.write(name, text)
    t.git("add", "-A")
    t.git("commit", "-m", "最初")


def choose(app, entry):
    """Picks an entry of the panel's "⋮" menu. The editor has a "⋮" of its own further right."""
    x, y = app.wait("⋮ │")
    app.press(f"\x1b[<0;{x - 2};{y + 1}M\x1b[<0;{x - 2};{y + 1}m")
    app.wait("すべてステージ解除")  # A message on the screen can also contain the text of the entry.
    app.click(entry)


def check_a_japanese_file_is_staged_and_committed_with_a_japanese_message(t):
    repository(t)
    t.write("議事録 ぎ.txt", "一\n二\n変更\n")
    t.write("-新規 ﾌｧｲﾙ.txt", "x\n")
    app = t.start("議事録 ぎ.txt", wait_for="変更", env=ENV)
    app.press(*CHANGES)
    app.wait("変更 (2)")
    app.press(DOWN, " ")
    app.wait("ステージ済み (1)")
    app.click("にコミット")
    message = app.type_japanese("commit message")
    app.press(ENTER)
    app.wait("コミットしました")
    assert t.git("log", "-1", "--format=%an %s").strip() == f"山田 太郎 {message}"
    assert t.git("-c", "core.quotepath=false", "show", "--format=", "--name-only").strip() == "議事録 ぎ.txt"
    app.wait(f"› ● {message}")
    app.wait("にコミット")  # The field is empty again.


def check_discard_and_new_branch(t):
    repository(t)
    t.write("議事録 ぎ.txt", "一\n")
    app = t.start(env=ENV)
    app.press(*CHANGES)
    app.click("M 議事録 ぎ.txt")
    app.wait("(差分)")
    app.press("d")  # A click leaves the focus in the list.
    app.wait("元に戻せません")
    app.press(ENTER)  # The question starts on "キャンセル".
    app.wait_gone("元に戻せません")
    assert t.read("議事録 ぎ.txt") == "一\n"
    app.press("d", "d")
    app.wait("変更はありません")
    assert t.read("議事録 ぎ.txt") == "一\n二\n三\n"
    t.write("消える.txt", "x\n")
    app.wait("変更 (1)")
    app.click("U 消える.txt", button=2)
    app.click("変更を破棄…")
    app.wait("ファイルが削除され")
    app.press("d")
    app.wait("変更はありません")
    assert not os.path.exists(t.path("消える.txt"))
    choose(app, "新しいブランチ…")
    app.wait("新しいブランチの名前")
    name = app.type_japanese("branch name")
    app.press(ENTER)
    app.wait("に切り替えました")
    assert t.git("branch", "--show-current").strip() == name


def check_push_and_pull_with_a_remote(t):
    repository(t)
    remote, other = t.base + "/遠い.git", t.base + "/other"
    t.git("init", "--bare", "-b", "main", remote)
    app = t.start("議事録 ぎ.txt", wait_for="三", env=ENV)
    app.press(*CHANGES)
    app.wait("› ● 最初")
    choose(app, "push")
    app.wait("リモートがありません")
    t.git("remote", "add", "origin", remote)
    choose(app, "push")
    app.wait("push しました")
    t.git("clone", remote, other)
    with open(other + "/議事録 ぎ.txt", "w") as f: f.write("他の人の変更\n")
    t.git("-C", other, "commit", "-am", "他の人")
    t.git("-C", other, "push")
    choose(app, "pull")
    app.wait("pull しました")
    app.wait("他の人の変更")
    for folder, text in ((other, "甲\n"), (t.root, "乙\n")):
        with open(folder + "/議事録 ぎ.txt", "w") as f: f.write(text)
        t.git("-C", folder, "commit", "-am", text.strip())
    t.git("-C", other, "push")
    t.git("config", "pull.rebase", "false")
    choose(app, "pull")
    app.wait("pullに失敗しました")
    app.wait("CONFLICT")
    app.press(ENTER)
    app.wait("競合 (1)")
    app.wait("! 議事録 ぎ.txt")


def check_marks_blame_and_changes_from_outside(t):
    repository(t)
    app = t.start("議事録 ぎ.txt", wait_for="三", env=ENV)
    app.wait("Test, たった今, 最初")
    app.press(DOWN, "x")
    app.wait("▎")
    app.wait("未コミット")
    app.press("\x13")
    app.wait("保存しました")
    t.git("commit", "-am", "外で")
    app.wait("Test, たった今, 外で")
    app.wait_gone("▎")
    t.git("checkout", "-b", "別の枝")
    app.wait("別の枝")


def check_keys_jump_between_changes(t):
    lines = [f"行 {i}\n" for i in range(1, 60)]
    repository(t, **{"長い.txt": "".join(lines)})
    lines[9], lines[49] = "変更 甲\n", "変更 乙\n"
    t.write("長い.txt", "".join(lines))
    app = t.start("長い.txt", wait_for="▎", env=ENV)
    next_change, previous_change = "\x1b[15;3~", "\x1b[15;4~"  # Alt+F5, Shift+Alt+F5
    for key, place in ((next_change, "Ln 10, Col 1"), (next_change, "Ln 50, Col 1"), (previous_change, "Ln 10, Col 1")):
        app.press(key)
        app.wait(place)


def check_an_idle_panel_costs_almost_nothing(t):
    repository(t)
    app = t.start("議事録 ぎ.txt", wait_for="三", env=ENV)
    app.press(*CHANGES)
    app.wait("› ● 最初")
    app.settle(0.5)
    before = app.cpu_seconds()
    app.pump(6)
    used = app.cpu_seconds() - before
    assert used < 0.12, f"{used:.2f}s of CPU in 6s"


def check_explains_missing_git_and_offers_init(t):
    app = t.start(env={"PATH": "/nowhere"})
    app.press(*CHANGES)
    app.wait("git を実行できません")
    app.wait("トールされているか")
    app = t.start(env=ENV)
    app.press(*CHANGES)
    app.click("git init で作成")
    app.wait("まだコミットがありません")
    assert os.path.isdir(t.path(".git"))
