import os

SEARCH, REPLACE = ("\x0b", "f"), ("\x0b", "r")
DOWN, TAB, ALT_R, ALT_A, ALT_W = "\x1b[B", "\t", "\x1br", "\x1ba", "\x1bw"


def check_japanese_is_searched_and_replaced(t):
    t.write("dir/資料.txt", "一行目\r\n前 日本語𠮟る👍ﾊﾞﾅﾅが 後\r\n")
    app = t.start(".")
    app.press(*SEARCH)
    text = app.type_japanese("search")
    app.wait("1 件 / 1 ファイル")
    app.press(DOWN, "\r")
    app.wait("Ln 2")
    app.press("猫", "\x13")
    app.wait("保存しました")
    assert t.read("dir/資料.txt") == "一行目\r\n前 猫 後\r\n", t.read("dir/資料.txt")
    app.press(*REPLACE, "猫")
    app.wait("1 件 / 1 ファイル")
    app.press(TAB)
    app.type_japanese("replace")
    app.press(ALT_A, "\r")
    app.wait("1 件を置換しました")
    assert t.read("dir/資料.txt") == f"一行目\r\n前 {text} 後\r\n", t.read("dir/資料.txt")


def check_whole_words_are_searched_in_files_and_in_the_text(t):
    t.write("a.txt", "猫 cat concat\ncat_1 (cat)\n")
    app = t.start(".")
    app.press(*SEARCH, "cat")
    app.wait("4 件 / 1 ファイル")
    app.press(ALT_W)
    app.wait("2 件 / 1 ファイル")
    app.press(DOWN, "\r")
    app.wait("a.txt ✕")
    app.press("\x06")
    app.wait("Aa ab .*")
    app.wait("1/4")
    app.press(ALT_W)
    app.wait("1/2")


def check_the_included_files_are_named_in_japanese(t):
    filter_files(t, "include", [], "日本語𠮟る👍ﾊﾞﾅﾅが.txt")


def check_the_excluded_files_are_named_in_japanese(t):
    filter_files(t, "exclude", [TAB], "other.txt")


def filter_files(t, field, keys, expected):
    for name in ["日本語𠮟る👍ﾊﾞﾅﾅが.txt", "other.txt"]: t.write(name, "foo\n")
    app = t.start(".")
    app.press(*SEARCH)
    app.click("─ ‹")
    app.press(*keys)
    app.type_japanese(field)
    app.press("*", *SEARCH, "foo")
    app.wait("1 件 / 1 ファイル")
    app.wait(f"⌄ {expected}")


def check_a_missing_ripgrep_is_explained(t):
    t.write("a.txt", "foo\n")
    os.makedirs(t.path("empty"))
    app = t.start(".", env={"PATH": t.path("empty")})
    app.press(*SEARCH, "foo")
    app.wait("brew install ripgrep")
    app.wait("sudo apt install ripgrep")


def check_minified_files_stay_fast(t):
    t.write("min.js", "var a=1;" * 1_000_000 + "needle" + "x" * 1_000_000)
    t.write("a.txt", "needle 猫\n")
    app = t.start(".")
    app.press(*SEARCH, "a")
    app.press("\x7f", "needle")
    app.wait("2 件 / 2 ファイル", seconds=4)
    app.wait("猫")
    assert app.rss_mb() < 250, f"{app.rss_mb()} MB"
