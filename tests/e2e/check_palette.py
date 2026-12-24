"""Command palette."""


def check_commands_run_from_the_palette(c):
    c.write("a.txt", "one\ntwo\n")
    app = c.start(".", "a.txt")
    app.wait("one")
    app.press("\x10")
    app.wait("コマンドパレット")
    app.type_japanese("palette")
    app.press("\x1b", "\x10", "deleteLine")
    app.wait("行を削除")
    app.press("\r")
    app.wait_gone("one")
    app.press("\x13")
    app.wait("保存しました")
    assert c.read("a.txt") == "two\n"
