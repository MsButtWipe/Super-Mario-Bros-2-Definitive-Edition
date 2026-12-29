"""Installs the game in a running Android emulator and uses it like a player:
chooses a ROM (our test program), taps through menus, leaves and comes back.
Waits for each screen instead of a fixed time, as emulators can be very slow.
"""
import re, subprocess, sys, time
from pathlib import Path

GAME = "com.msbuttwipe.smb2definitive"
OUT = Path("results/android")
OUT.mkdir(parents=True, exist_ok=True)
failed = []
count = 0


def adb(*args, data=False, seconds=60):
    try:
        out = subprocess.run(["adb", *args], capture_output=True, timeout=seconds).stdout
    except subprocess.TimeoutExpired:
        out = b""
    return out if data else out.decode(errors="replace").strip()


def screen(name=None):
    """The picture as (width, height, pixel function), and saved when it has a name."""
    global count
    if name:
        count += 1
        (OUT / f"{count:02}_{name}.png").write_bytes(adb("exec-out", "screencap", "-p", data=True))
    raw = adb("exec-out", "screencap", data=True)
    width, height = int.from_bytes(raw[:4], "little"), int.from_bytes(raw[4:8], "little")
    return width, height, lambda x, y: tuple(raw[16 + 4 * (int(y) * width + int(x)):][:3])


def red_curtain():
    """The curtain at the top of the ROM screen is red."""
    w, h, at = screen()
    r, g, b = at(w / 2 - h * 0.25, h * 0.1) if w > h else (0, 0, 0)
    return r > 150 and g < 60 and b < 60


def stripes():
    """What the test program draws, behind the menu"""
    w, h, at = screen()
    row = {at(w * 0.25 + i * w / 400, h * 0.95) for i in range(20)} if w > h else set()
    return any(b > 200 and r < 120 for r, g, b in row) and any(min(c) > 200 for c in row)


def words():
    adb("shell", "uiautomator", "dump", "/sdcard/ui.xml")
    return adb("shell", "cat", "/sdcard/ui.xml")


def find(text):
    m = re.search(r'text="' + re.escape(text) + r'"[^>]*bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"', words())
    return m and [int(v) for v in m.groups()]


def wait(name, check, seconds=90):
    end = time.time() + seconds
    while time.time() < end:
        if result := check():
            print(f"ok    {name}")
            screen(name)
            return result
        time.sleep(1)
    print(f"FAILS {name}")
    failed.append(name)
    screen(name)
    return None


def tap(x, y):
    adb("shell", "input", "tap", str(int(x)), str(int(y)))


def tap_text(text):
    if box := wait("see_" + re.sub(r"\W", "_", text), lambda: find(text)):
        tap((box[0] + box[2]) / 2, (box[1] + box[3]) / 2)


def running():
    return adb("shell", "pidof", GAME)


def loaded():
    """Whether the game that runs now has loaded a ROM, and not one that was closed."""
    pid = running()
    return bool(pid) and "Loading ROM" in adb("logcat", "-d", f"--pid={pid}")


def rom_screen():
    """The picture while loading has the same red, so the game also has to run already."""
    pid = running()
    return bool(pid) and "OnGodotMainLoopStarted" in adb("logcat", "-d", f"--pid={pid}") and red_curtain()


def start():
    adb("shell", "am", "start", "-n", f"{GAME}/com.godot.game.GodotAppLauncher")


print(adb("install", "-r", "godot/build/android/SMB2-Android.apk", seconds=180))
adb("shell", "settings", "put", "secure", "immersive_mode_confirmations", "confirmed")
adb("shell", "settings", "put", "global", "hide_error_dialogs", "1")
adb("push", "/tmp/test.nes", "/sdcard/Download/test.nes")

# During its own first setup, the phone installs its theme. Android then starts every open
# app again, which a real phone does not do while playing. So wait until that has happened.
end = time.time() + 150
while time.time() < end and "Config changes=80000000" not in adb("logcat", "-d", "-s", "ActivityTaskManager:I"):
    time.sleep(3)
print(f"The phone was ready with {end - time.time():.0f} seconds left")
time.sleep(15)
adb("logcat", "-c")

start()
shown = wait("rom_screen", rom_screen)
if shown:
    time.sleep(10)
    shown = rom_screen()
if not shown and "wm_relaunch_resume_activity" in adb("logcat", "-d", "-b", "events"):
    print("The phone installed its theme only now, and closed the game for it. Once more:")
    failed.clear()
    start()
    shown = wait("rom_screen", rom_screen)
if not shown:
    # Without the first screen, nothing after it can work: say why instead.
    print("Running:", running() or "no")
    log = adb("logcat", "-d", "-b", "all")
    (OUT / "logcat.txt").write_text(log, encoding="utf-8")
    print("\n".join(l[:260] for l in log.splitlines() if GAME in l or re.search(r" [EF] (godot|mono|DEBUG|AndroidRuntime|libc)|FATAL|lowmemory", l))[-9000:])
    sys.exit(1)
w, h, _ = screen()
tap(w / 2, h * 0.588)
if not wait("picker", lambda: "documentsui" in words()):
    tap(w / 2, h * 0.588)
if not find("test.nes"):
    tap_text("Download")
tap_text("test.nes")
wait("title", stripes)
first = running()

# The menu is drawn by the game, so Android can't read its words: see the pictures
# SETTINGS is the second of three big buttons on the right.
w, h, _ = screen()
tap(w * 0.3, h * 0.4)  # opens the menu, if it isn't yet
time.sleep(4)
tap(w - 0.45 * h, h * 0.545)
time.sleep(4)
screen("tapped_settings")
# Hold the D-pad down, and press A
adb("shell", "input", "swipe", *(str(int(v)) for v in (0.29 * h, 0.9 * h, 0.29 * h, 0.91 * h, 900)))
time.sleep(2)
screen("held_down")
adb("shell", "input", "keyevent", "KEYCODE_BACK")
time.sleep(4)
screen("back")
adb("shell", "input", "keyevent", "KEYCODE_HOME")
time.sleep(4)
start()
wait("came_back", stripes)
if running() != first:
    print("FAILS the game had to start again")
    failed.append("kept running")

adb("shell", "am", "force-stop", GAME)
adb("shell", "input", "keyevent", "KEYCODE_HOME")
time.sleep(5)
start()
# For a moment, Android can still show the picture of the closed game.
wait("remembers_the_rom", lambda: running() != first and loaded() and stripes(), 150)
print(adb("shell", "top", "-b", "-n", "1", "-m", "4"))
log = adb("logcat", "-d")
(OUT / "logcat.txt").write_text(log, encoding="utf-8")
print("\n".join(l[31:230] for l in log.splitlines() if re.search(r" [EF] (godot|mono)|FATAL|OpenGL API", l))[-3000:])
if "GDExtension dynamic library not found" in log or "webrtc_native.gdextension" in log:
    print("FAILS the library for online rooms is missing")
    failed.append("online library")
print("Failed:", failed or "nothing")
sys.exit(bool(failed))
