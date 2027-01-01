"""The frame around everything, and the parts that open, close and move."""
import json

CTRL_B, CTRL_J, SPLIT = "\x02", "\x0a", "\x1c"


def configured(c, *files, **settings):
    c.write("settings.json", json.dumps(settings))
    return c.start("--config", c.path("settings.json"), *files, wait_for="検索")


def point(app, x, y, held=False): app.act(f"\x1b[<{32 if held else 35};{x + 1};{y + 1}M")


def wait_pointer(app, shape):
    if app.pointer != shape: app.pump(10, until=lambda a: a.pointer == shape)
    assert app.pointer == shape, app.pointer


def check_the_frame_stays_whole_next_to_japanese(c):
    c.write("a.txt", "日本語の文章が枠のすぐ隣まで続きます。" * 6 + "\n" + "a" + "日本語の文章が枠のすぐ隣まで続きます。" * 6 + "\n")
    app = c.start("a.txt")
    app.press(SPLIT, "あ", "x", "\x7f", "\x1b[B", "\x1b[F", "語", "\x1b[H", "\x1b[3~", CTRL_B, CTRL_B)
    app.settle()
    drawn = app.text()
    # A new size draws everything from the beginning.
    app.resize(40, 119)
    app.pump(10, until=lambda a: a.text().split("\n")[38].endswith("╯"))
    app.settle()
    app.resize(40, 120)
    app.pump(10, until=lambda a: a.text() == drawn)
    app.settle()
    assert app.text() == drawn, f"before a redraw:\n{drawn}"
    assert drawn.count("┬╯") == 1 and drawn.count("┴") == 2, drawn


def check_zen_shows_only_the_text(c):
    c.write("a.txt", "日本語\n")
    app = c.start("a.txt")
    app.wait("日本語")
    app.settle()
    before = app.text()
    app.press("\x0b", "z")
    app.wait("Esc を 2 回押すと戻ります")
    app.wait_gone("ファイル(F)")
    app.wait_gone("検索")
    app.type_japanese("the text", ("が",))
    app.press("\x1a", "\x1b", "\x1b")
    app.wait("ファイル(F)")
    app.wait_gone("Esc を 2 回押すと戻ります")
    app.settle()
    assert app.text() == before, f"{before}\n\n{app.text()}"


def check_a_divider_moves_with_the_mouse_and_the_pointer_shows_it(c):
    c.write("a.txt", "text\n")
    app = c.start("a.txt")
    point(app, 60, 10)
    wait_pointer(app, "text")
    point(app, 31, 10)
    wait_pointer(app, "ew-resize")
    app.act("\x1b[<0;32;11M")
    point(app, 45, 10, held=True)
    app.act("\x1b[<0;46;11m")
    app.pump(10, until=lambda a: a.screen.buffer[10][45].data == "│")
    assert app.screen.buffer[10][45].data == "│" and app.screen.buffer[3][45].data == "┼", app.text()


def check_the_shell_gets_its_own_pointer_back(c):
    app = c.start()
    x, y = app.wait("検索")
    point(app, x - 1, y)
    wait_pointer(app, "pointer")
    app.send("\x11")
    app.pump(10)
    assert not app.alive and app.pointer == "", app.pointer


def check_nothing_moves_by_itself_unless_animations_are_on(c):
    c.write("a.txt", "text\n")
    for is_on in (False, True):
        app = configured(c, "a.txt", appearance={"animations": is_on, "animationDuration": 1000})
        app.settle()
        before = app.frame_count()
        app.send(CTRL_B)
        app.pump(1.5 + 3 * app.lag)
        steps = app.frame_count() - before
        assert steps > 4 if is_on else steps <= 2, f"{steps} frames with animations {is_on}"
        app.wait_gone("検索")


def check_the_tabs_come_out_at_the_top_edge(c):
    c.write("a.txt", "text\n")
    app = configured(c, "a.txt", editor={"tabBarStyle": "auto-hide", "menuBar": False})
    app.wait_gone("a.txt ✕")
    app.wait_gone("ファイル(F)")
    point(app, 60, 0)
    app.wait("a.txt ✕")
    app.click("✕")
    app.wait("ようこそ")
    point(app, 60, 20)
    app.wait_gone("ようこそ")


def check_clicking_tab_close_works_on_the_first_click(c):
    c.write("a.txt", "first\n")
    c.write("b.txt", "second\n")
    c.write("c.txt", "third\n")
    app = c.start("a.txt", "b.txt", "c.txt")
    app.wait("c.txt ✕")
    ex, ey = app.wait("third")
    app.act(f"\x1b[<0;{ex};{ey + 1}M")
    cx, cy = app.wait("✕")
    app.act(f"\x1b[<0;{cx};{cy + 1}M\x1b[<0;{cx};{cy + 1}m")
    app.wait("b.txt ✕")
    app.wait_gone("c.txt ✕")
    cx, cy = app.wait("✕")
    app.act(f"\x1b[<0;{cx + 1};{cy + 1}M\x1b[<0;{cx + 1};{cy + 1}m")
    app.wait("a.txt ✕")
    app.wait_gone("b.txt ✕")
    ex, ey = app.wait("first")
    app.act(f"\x1b[<0;{ex};{ey + 1}M")
    cx, cy = app.wait("✕")
    point(app, cx - 2, cy)
    app.act(f"\x1b[<0;{cx - 1};{cy + 1}M\x1b[<0;{cx - 1};{cy + 1}m")
    app.wait("ようこそ")
    app.wait_gone("a.txt ✕")
