"""Shift_JIS and UTF-8 with a BOM in the real binary: detection, Japanese input, saving and search."""
CTRL_S, ESC, END = "\x13", "\x1b", "\x1b[F"


def check_japanese_is_typed_into_a_shift_jis_file(t):
    t.write_bytes("a.txt", "表示\r\nソース\r\n".encode("cp932"))
    app = t.start("a.txt", wait_for="表示")
    app.wait("Shift_JIS")
    app.press(END)
    typed = app.type_japanese("Shift_JIS file", ["日本語", "ﾊﾞﾅﾅ", "が"])
    app.press(CTRL_S)
    app.wait("保存しました")
    assert t.read_bytes("a.txt") == f"表示{typed}\r\nソース\r\n".encode("cp932"), t.read_bytes("a.txt")


def check_a_bom_is_kept(t):
    t.write_bytes("a.txt", "本文\n".encode("utf-8-sig"))
    app = t.start("a.txt", wait_for="本文")
    app.wait("UTF-8 BOM")
    app.press(END)
    typed = app.type_japanese("file with a BOM")
    app.press(CTRL_S)
    app.wait("保存しました")
    assert t.read_bytes("a.txt") == f"本文{typed}\n".encode("utf-8-sig"), t.read_bytes("a.txt")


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
    t.write_bytes("sjis.txt", "表 検索語 ソ\n".encode("cp932"))
    t.write_bytes("bom.txt", "検索語\n".encode("utf-8-sig"))
    t.write("utf8.txt", "検索語\n")
    app = t.start(".")
    app.press("\x0b", "f")
    app.press("検索語")
    app.wait("3 個のファイルに 3 件")
