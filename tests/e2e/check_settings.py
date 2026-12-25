"""The settings screen, the theme list and the menus."""
import json

RIGHT, DOWN, F10, ESC, ENTER = "\x1b[C", "\x1b[B", "\x1b[21~", "\x1b", "\r"


def check_settings_are_saved_when_they_are_applied(t):
    t.write("settings.json", '{\n  // Mine\n  "editor": { "tabSize": 4 }\n}\n')
    t.write("a.txt", "本文\n")
    app = t.start("--config", t.path("settings.json"), "a.txt", wait_for="本文")
    app.press("\x0b", ",")
    app.wait("新しいファイルの文字コード")
    app.press(RIGHT)
    app.press(DOWN, "2")
    app.click("行番号")
    app.wait("適用していない変更: 2 件")
    assert "lineNumbers" not in t.read("settings.json")
    app.click(" 適用 ")
    app.wait("設定を適用しました")
    saved = t.read("settings.json")
    assert "// Mine" in saved and '"tabSize": 2' in saved and '"lineNumbers": false' in saved, saved
    app.click("キャンセル")
    app.wait("本文")


def check_themes_show_while_choosing(t):
    t.write("settings.json", "{ }")
    t.write("a.txt", "本文\n")
    app = t.start("--config", t.path("settings.json"), "a.txt", wait_for="本文")
    app.press("\x0b", "\x14")
    app.wait("テーマの選択")
    app.press("dracula")
    app.wait_gone("aurora")
    app.press(ESC)
    app.wait_gone("テーマの選択")
    assert t.read("settings.json") == "{ }"
    app.press("\x0b", "\x14")
    app.wait("テーマの選択")
    app.press("dracula", ENTER)
    app.wait_gone("テーマの選択")
    app.press("\x0b", ",")
    app.click("外観")
    app.wait("❯ dracula")
    assert json.loads(t.read("settings.json")) == {"theme": "dracula"}


def check_menus_open_with_f10_and_switch_settings(t):
    t.write("settings.json", "{ }")
    t.write("a.txt", "本文\n")
    app = t.start("--config", t.path("settings.json"), "a.txt", wait_for="本文")
    app.press(F10, "o")
    app.click("エディタ ")
    app.wait("✓ 行番号")
    app.click("✓ 行番号")
    app.wait_gone("✓ 行番号")
    assert json.loads(t.read("settings.json")) == {"editor": {"lineNumbers": False}}
