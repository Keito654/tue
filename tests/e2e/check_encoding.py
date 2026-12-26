"""UTF-8, UTF-8 with a BOM and Shift_JIS in the real binary. What is saved is compared with Python's codecs, byte by byte."""
import functools, json

CTRL_F, CTRL_K, CTRL_S, CTRL_W, CTRL_Z = "\x06", "\x0b", "\x13", "\x17", "\x1a"
ESC, HOME, END, DOWN, F6 = "\x1b", "\x1b[H", "\x1b[F", "\x1b[B", "\x1b[17~"
CODECS = {"UTF-8": "utf-8", "UTF-8 BOM": "utf-8-sig", "Shift_JIS": "cp932"}

# 表, ソ and 能 have a second byte that is a backslash or a bar. ｱｲｳ take one byte each. ～ has a twin that Shift_JIS lacks.
TEXT = "表示ソート 能力\r\n半角ｱｲｳ ～全角\r\n最後の行\r\n"


def in_every_encoding(check):
    """Adds one check for each encoding. It gets the context, the name on the status bar, and ways to write and compare files."""
    for name, codec in CODECS.items():
        def run(t, name=name, codec=codec):
            def put(file, text): t.write_bytes(file, text.encode(codec))
            def same(got, text): assert got == text.encode(codec), f"\n got {got!r}\nwant {text.encode(codec)!r}"

            check(t, name, put, same)
        globals()[f"{check.__name__}_in_{name.replace(' ', '_')}"] = functools.wraps(check)(run)
    return None


@in_every_encoding
def check_japanese_is_typed_and_undone(t, name, put, same):
    put("a.txt", TEXT)
    app = t.start("a.txt", wait_for="表示ソート")
    app.wait(name)
    app.press(END)
    typed = app.type_japanese(name, ["日本語", "ﾊﾞﾅﾅ", "が"] + ([] if name == "Shift_JIS" else ["𠮟る", "👍"]))
    app.press(CTRL_S)
    app.wait("a.txt を保存しました")
    same(t.read_bytes("a.txt"), TEXT.replace("能力", "能力" + typed))
    for _ in range(5):
        if not app.find("日本語"): break
        app.press(CTRL_Z)
    app.press(CTRL_S)
    app.wait_gone("ﾊﾞﾅﾅ")
    app.settle(0.4)
    same(t.read_bytes("a.txt"), TEXT)


@in_every_encoding
def check_text_is_found_and_replaced(t, name, put, same):
    put("a.txt", TEXT)
    put("b.txt", "能力と能力\n")
    app = t.start(".", wait_for="a.txt")
    app.press(CTRL_K, "r", "能力")
    app.wait("3 件 / 2 ファイル")
    app.press("\t", "表現")
    app.settle(0.6)
    app.press("\x1ba")
    app.wait("置換します")
    app.press("r")
    app.wait("置換しました")
    same(t.read_bytes("a.txt"), TEXT.replace("能力", "表現"))
    same(t.read_bytes("b.txt"), "表現と表現\n")


@in_every_encoding
def check_a_file_opens_from_the_explorer(t, name, put, same):
    put("表 ソ.txt", TEXT)
    app = t.start(".")
    app.click("表 ソ.txt")
    app.wait("半角ｱｲｳ")
    app.wait(name)


@in_every_encoding
def check_changes_are_edited_staged_and_discarded(t, name, put, same):
    t.git("init"); put("a.txt", TEXT); t.git("add", "-A"); t.git("commit", "-m", "最初")
    put("a.txt", TEXT.replace("最後の行", "変えた行"))
    app = t.start(".", wait_for="a.txt")
    app.press(CTRL_K, "c")
    app.wait("変更 (1)")
    app.press(DOWN, "\r")
    app.wait("変えた行"); app.wait("最後の行")
    app.press("能", CTRL_S)
    app.wait("a.txt を保存しました")
    now = TEXT.replace("最後の行", "能変えた行")
    same(t.read_bytes("a.txt"), now)
    app.press(CTRL_K, "c", " ")
    app.wait("ステージ済み (1)")
    same(t.git_bytes("show", ":a.txt"), now)
    app.press(" ")
    app.wait("変更 (1)")
    app.press("d")
    app.wait("元に戻せません")
    app.press("d")
    app.wait("変更はありません")
    same(t.read_bytes("a.txt"), TEXT)


@in_every_encoding
def check_a_conflict_is_resolved_with_both_sides(t, name, put, same):
    t.git("init"); put("a.txt", TEXT); t.git("add", "-A"); t.git("commit", "-m", "最初")
    t.git("checkout", "-b", "機能"); put("a.txt", TEXT.replace("最後の行", "相手の表")); t.git("commit", "-am", "相手")
    t.git("checkout", "main"); put("a.txt", TEXT.replace("最後の行", "自分のソ")); t.git("commit", "-am", "自分")
    t.git("merge", "機能", check=False)
    app = t.start(".", wait_for="a.txt")
    app.press(CTRL_K, "c")
    app.wait("競合 (1)")
    app.press(DOWN, "\r")
    app.wait("相手の表")
    app.press(" ", F6, " ")
    app.click("完了")
    app.wait("解決し、ステージ")
    both = TEXT.replace("最後の行", "相手の表\r\n自分のソ")
    same(t.read_bytes("a.txt"), both)
    same(t.git_bytes("show", ":a.txt"), both)


@in_every_encoding
def check_untouched_bytes_stay(t, name, put, same):
    """Mixed line breaks, and in Shift_JIS also characters in the second of their two codes, which no program writes by itself."""
    codec = CODECS[name]
    odd = bytes([0x87, 0x90, 0xED, 0x40]) if name == "Shift_JIS" else "≒纊".encode()
    word, new, end = (text.encode(codec.replace("-sig", "")) for text in ("能力", "表能力", "終"))
    before = "".encode(codec) + odd + b"\r\n" + word + odd + b"\n" + odd + end + b"\r\n"
    t.write_bytes("a.txt", before)
    t.write_bytes("b.txt", before)
    app = t.start("a.txt", wait_for="能力")
    app.wait(name)
    app.press(DOWN, "表", CTRL_S)
    app.wait("a.txt を保存しました")
    assert t.read_bytes("a.txt") == before.replace(word, new), t.read_bytes("a.txt")
    app.press(CTRL_K, "r", "能力")
    app.wait("2 件 / 2 ファイル")
    app.press("\t", "表能力")
    app.settle(0.6)
    app.press("\x1ba")
    app.wait("置換します")
    app.press("r")
    app.wait("置換しました")
    assert t.read_bytes("b.txt") == before.replace(word, new), t.read_bytes("b.txt")


@in_every_encoding
def check_a_wave_dash_typed_on_macos_is_found_again(t, name, put, same):
    put("a.txt", "表示\r\n")
    app = t.start("a.txt", wait_for="表示")
    app.press("10〜20 ", CTRL_S)
    app.wait("a.txt を保存しました")
    same(t.read_bytes("a.txt"), ("10～20" if name == "Shift_JIS" else "10〜20") + " 表示\r\n")
    app.press(CTRL_F, "〜")
    app.wait("1/1")
    app.press(ESC, CTRL_W, CTRL_K, "f", "〜20")
    app.wait("1 件 / 1 ファイル")


@in_every_encoding
def check_the_settings_choose_the_encoding_of_new_files(t, name, put, same):
    t.write("s.json", json.dumps({"editor": {"encoding": {"UTF-8": "utf-8", "UTF-8 BOM": "utf-8-bom", "Shift_JIS": "shift_jis"}[name]}}))
    app = t.start("--config", "s.json", "新規.txt", wait_for=name)
    app.press("表示ソート 能力", CTRL_S)
    app.wait("新規.txt を保存しました")
    same(t.read_bytes("新規.txt"), "表示ソート 能力\n")


def check_an_emoji_in_a_shift_jis_file_is_not_lost(t):
    t.write_bytes("a.txt", "表示\n".encode("cp932"))
    app = t.start("a.txt", wait_for="表示")
    app.press("👍", CTRL_S)
    app.wait("にない文字です")
    assert t.read_bytes("a.txt") == "表示\n".encode("cp932")
    app.press("\r")
    app.wait("保存しました")
    assert t.read("a.txt") == "👍表示\n"


def check_search_finds_every_encoding(t):
    for name, codec in CODECS.items(): t.write_bytes(f"{codec}.txt", "表 検索語 ソ\n".encode(codec))
    app = t.start(".")
    app.press(CTRL_K, "f", "検索語")
    app.wait("3 件 / 3 ファイル")
