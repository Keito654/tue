"""Stand-in for an agent CLI: hides the cursor, keeps repainting elsewhere, then parks the cursor at its caret."""
import os, select, sys, termios, time, tty, unicodedata
def width(s): return sum(2 if unicodedata.east_asian_width(c) in "WF" else 1 for c in s)
old = termios.tcgetattr(0); tty.setraw(0); text = ""; n = 0; pending = b""
out = lambda s: (os.write(1, s.encode()))
out("\x1b[2J\x1b[?25l")
try:
    while True:
        if select.select([0], [], [], 0.03)[0]:
            pending += os.read(0, 1024)
            try: text += pending.decode(); pending = b""
            except UnicodeDecodeError: pass
        n += 1
        # Several writes per frame, with the cursor far from the caret between them.
        out(f"\x1b[1;1H\x1b[33mspinner {n:06d}\x1b[0m"); out(f"\x1b[8;40Htokens {n*7:07d}"); out(f"\x1b[4;1HIME>{text}\x1b[K")
        out(f"\x1b[4;{5 + width(text)}H")
finally: termios.tcsetattr(0, termios.TCSADRAIN, old)
