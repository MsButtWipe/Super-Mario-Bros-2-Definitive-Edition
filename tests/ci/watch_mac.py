"""watch_mac.py NAME FOLDER SECONDS PROGRAM ARGS...

Runs the game with its output on a terminal of its own, so that nothing is lost
in a buffer. When it is still running after SECONDS, writes down where it hangs
and what the screen shows, and stops it.
"""
import os, pty, select, signal, subprocess, sys, time

name, folder, seconds, program = sys.argv[1], sys.argv[2], float(sys.argv[3]), sys.argv[4:]
ours, theirs = pty.openpty()
start = time.time()
game = subprocess.Popen(program, stdin=subprocess.DEVNULL, stdout=theirs, stderr=theirs)
os.close(theirs)
hangs = False

with open(f"{folder}/{name}.log", "wb") as log:
    while True:
        if select.select([ours], [], [], 0.5)[0]:
            try:
                data = os.read(ours, 65536)
            except OSError:
                data = b""
            log.write(data)
            log.flush()
            if not data and game.poll() is not None:
                break
        elif game.poll() is not None:
            break
        if not hangs and time.time() - start > seconds:
            hangs = True
            subprocess.run(["screencapture", "-x", f"{folder}/{name}.screen.png"])
            subprocess.run(["sample", str(game.pid), "2", "-file", f"{folder}/{name}.sample.txt"], capture_output=True)
            game.send_signal(signal.SIGKILL)

print(f"== {name}: {'HANGS' if hangs else f'exit {game.wait()}'} after {time.time() - start:.1f} s")
sys.exit(hangs or game.wait() != 0)
