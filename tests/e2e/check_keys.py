"""Keyboard shortcuts."""
from tui import IS_KITTY

F1, CTRL_SHIFT_P, CTRL_SHIFT_E = "\x1bOP", "\x1b[112;6u", "\x1b[101;6u"


def check_the_screen_shows_keys_that_arrive(c):
    app = c.start(".")
    app.wait("Ctrl+Shift+P  コマンドパレット" if IS_KITTY else "F1        コマンドパレット")
    app.press(CTRL_SHIFT_P if IS_KITTY else F1)
    app.wait("新しいファイル  file.new")
    app.press("\x1b", "\x02")
    app.wait_gone("エクスプローラー  検索")
    app.press(*([CTRL_SHIFT_E] if IS_KITTY else ["\x0b", "e"]))
    app.wait("エクスプローラー  検索")


def check_own_keys_work_as_soon_as_the_file_is_saved(c):
    c.write("a.txt", "one\ntwo\n")
    app = c.start(".", "a.txt")
    app.press("\x0b", "\x13")
    app.wait("keybindings.json")
    app.press("\x01", "\x1b[200~" + '{ "editor.deleteLine": "alt+9" }' + "\x1b[201~", "\x13")
    app.wait("keybindings.json を保存しました")
    app.press("\x17", "\x1b9")
    app.wait_gone("one")
    app.press("\x13")
    app.wait("a.txt を保存しました")
    assert c.read("a.txt") == "two\n", c.read("a.txt")
