"""Colors as they reach the terminal."""
import json


def background(app, text):
    x, y = app.wait(text)
    return app.screen.buffer[y][x - 1].bg


def start(c, theme, depth, env):
    c.write("settings.json", json.dumps({"theme": theme, "appearance": {"colorDepth": depth}}))
    app = c.start("--config", c.path("settings.json"), "a.txt", "settings.json", env=env, wait_for="colorDepth")
    app.settle()
    return app


# 256 colors have none of the exact colors of the themes.
def check_the_number_of_colors_follows_the_terminal_and_the_settings(c):
    c.write("a.txt", "text\n")
    over_ssh, ghostty = {"COLORTERM": ""}, {"COLORTERM": "", "TERM": "xterm-ghostty"}
    exact = "282a36"
    for depth, env, is_exact in [("auto", {}, True), ("256", {}, False), ("auto", over_ssh, False), ("truecolor", over_ssh, True), ("auto", ghostty, True)]:
        found = background(start(c, "dracula", depth, env), "ファイル(F)")
        assert (found == exact) == is_exact, f"{depth} with {env}: {found}"


def check_a_theme_saved_in_the_settings_shows_at_once(c):
    c.write("a.txt", "text\n")
    app = start(c, "dracula", "auto", {})
    assert background(app, "ファイル(F)") == "282a36"
    app.press("\x01", "\x7f")
    app.send('{ "theme": "nord" }')
    app.wait('"nord" }')
    app.press("\x13")
    app.wait("保存しました")
    app.settle()
    assert background(app, "ファイル(F)") == "2e3440"
    assert background(app, "a.txt") == "2e3440"


def check_the_cursor_gets_its_own_shape_back_at_the_end(c):
    for style, shape, left in [("", None, None), ("underline", 3, 0)]:
        c.write("settings.json", json.dumps({"editor": {"cursorStyle": style}}))
        app = c.start("--config", c.path("settings.json"))
        assert app.shape == shape, f"{style!r}: {app.shape}"
        app.send("\x11")
        app.pump(10)
        assert not app.alive and app.shape == left, f"after {style!r}: {app.shape}"
