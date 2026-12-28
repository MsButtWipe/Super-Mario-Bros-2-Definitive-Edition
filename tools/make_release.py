"""Makes everything a release needs from the finished builds: make_release.py [windows] [linux] [mac] [phones] [web]

It goes into godot/build/release/ and is not published. A build that has the
ROM in it stops everything. The Mac app has to come from the workflow "build
and try", which signs it and makes the .dmg.
"""
import concurrent.futures, io, os, pathlib, random, re, shutil, subprocess, sys, tarfile, zipfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
BUILD, HERE = ROOT / "godot/build", ROOT / "tools/installer"
OUT = BUILD / "release"
NAME = "Super Mario Bros 2 Definitive Edition"
VERSION = re.search(r'Version = "([\d.]+)"', (ROOT / "godot/scripts/Updater.cs").read_text(encoding="utf-8"))[1]
START = f"SMB2-Definitive-Edition-{VERSION}-"
LICENSE = BUILD / "LICENSE.txt"
LICENSES = [ROOT / "godot/scripts/nes/LICENSE.nescafe.txt", ROOT / "godot/portal/LICENSE.txt", *sorted((ROOT / "godot/addons/webrtc_native").glob("LICENSE*"))]
ISCC = pathlib.Path(os.environ.get("LOCALAPPDATA", ""), "Programs/Inno Setup 7/ISCC.exe")

NOTE = """Super Mario Bros. 2 Definitive Edition - portable

Unpack this folder anywhere, such as on a USB stick, and open the game from it.
Saves and settings go in the "config" folder next to it. That only works while
portable.txt is there, and in a folder that you may write to.
You need your own Super Mario Bros. 2 (USA) NES ROM.
"""
MAC_NOTE = """
On a Mac: the app isn't notarized by Apple. Until it is allowed, macOS runs a
hidden copy of it elsewhere, and then it can't find this folder. So before the
first start, open Terminal, type the line below with a space at the end, drag
this folder into the window and press Return:

xattr -dr com.apple.quarantine 
"""


def rom_pieces():
    """Pieces of the player's ROM, to look for in the builds."""
    for rom in (BUILD / "smb2.nes", ROOT / "smb2-xkeeper/bin/smb2.nes"):
        if rom.exists():
            data = rom.read_bytes()
            places = random.Random(1).sample(range(16, len(data) - 32), 4000)
            return [p for p in (data[o:o + 32] for o in places) if len(set(p)) > 12][:60]
    sys.exit("STOP: there is no ROM to compare the builds with")


def check(path, pieces):
    def look(name, data):
        if name.lower().endswith((".nes", ".sfc", ".gba")) or any(p in data for p in pieces):
            sys.exit(f"STOP: {path.name} has a ROM in it ({name})")

    look(path.name, path.read_bytes())
    if zipfile.is_zipfile(path) and path.suffix in (".zip", ".apk", ".ipa"):
        with zipfile.ZipFile(path) as z:
            for entry in z.infolist():
                if entry.file_size > 2000 or entry.filename.lower().endswith(".nes"):
                    look(entry.filename, z.read(entry))


def extras(mac=False):
    text = NOTE + (MAC_NOTE if mac else "")
    return {"portable.txt": b"", "READ ME.txt": (text if mac else text.replace("\n", "\r\n")).encode(), "LICENSE.txt": LICENSE.read_bytes()}


def put(z, name, data, mode=0o644):
    entry = zipfile.ZipInfo(f"{NAME}/{name}", (2026, 1, 1, 0, 0, 0))
    entry.create_system, entry.compress_type, entry.external_attr = 3, zipfile.ZIP_DEFLATED, (0o100000 | mode) << 16
    z.writestr(entry, data)


def windows_setup():
    subprocess.run([str(ISCC), "/Q", f"/DVersion={VERSION}", f"/DGame={BUILD / 'Smb2Godot.exe'}", f"/DLicense={LICENSE}",
                    f"/DIcon={ROOT / 'godot/icons/windows.ico'}", f"/DOutDir={OUT}", f"/DOutName={START}Windows-Setup", str(HERE / "setup.iss")], check=True)


def windows_files():
    shutil.copyfile(BUILD / "Smb2Godot.exe", OUT / (START + "Windows.exe"))  # what the in-game updater takes
    with zipfile.ZipFile(OUT / (START + "Windows-Portable.zip"), "w", compresslevel=6) as z:
        for name, data in {NAME + ".exe": (BUILD / "Smb2Godot.exe").read_bytes(), **extras()}.items():
            put(z, name, data)


def linux_setup():
    subprocess.run([sys.executable, str(HERE / "linux.py"), str(BUILD / "linux/SMB2-Linux.x86_64"), str(OUT / (START + "Linux.run")),
                    VERSION, str(ROOT / "godot/icon.png"), str(LICENSE)], check=True)


def linux_files():
    game = BUILD / "linux/SMB2-Linux.x86_64"
    shutil.copyfile(game, OUT / (START + "Linux.x86_64"))
    with tarfile.open(OUT / (START + "Linux-Portable.tar.gz"), "w:gz", compresslevel=6) as t:
        for name, data in {NAME + ".x86_64": game.read_bytes(), **extras()}.items():
            entry = tarfile.TarInfo(f"{NAME}/{name}")
            entry.size, entry.mode, entry.mtime = len(data), 0o755 if name.endswith(".x86_64") else 0o644, 1767225600
            t.addfile(entry, io.BytesIO(data))


def mac_files():
    app = BUILD / "macos/SMB2-macOS.zip"
    shutil.copyfile(app, OUT / (START + "macOS.zip"))
    shutil.copyfile(BUILD / "macos/SMB2-macOS.dmg", OUT / (START + "macOS.dmg"))
    with zipfile.ZipFile(app) as a, zipfile.ZipFile(OUT / (START + "macOS-Portable.zip"), "w", compresslevel=6) as z:
        assert any(n.endswith("_CodeSignature/CodeResources") for n in a.namelist()), "the Mac app is not signed"
        for entry in a.infolist():
            if not entry.is_dir() and not entry.filename.startswith("__MACOSX/"):
                kind = entry.external_attr >> 16
                assert kind & 0o170000 != 0o120000, "a link would become a file"
                put(z, entry.filename, a.read(entry), kind & 0o777)
        for name, data in extras(True).items():
            put(z, name, data)


def phones():
    shutil.copyfile(BUILD / "android/SMB2-Android.apk", OUT / (START + "Android.apk"))
    shutil.copyfile(BUILD / "ios/SMB2-iOS.ipa", OUT / (START + "iOS.ipa"))


def web_files():
    page = BUILD / "web"
    with zipfile.ZipFile(OUT / (START + "Browser.zip"), "w", compresslevel=6) as z:
        for file in sorted(page.rglob("*")):
            if file.is_file():
                put(z, file.relative_to(page).as_posix(), file.read_bytes())
        put(z, "LICENSE.txt", LICENSE.read_bytes())


JOBS = {
    "windows": ([BUILD / "Smb2Godot.exe"], [windows_setup, windows_files]),
    "linux": ([BUILD / "linux/SMB2-Linux.x86_64"], [linux_setup, linux_files]),
    "mac": ([BUILD / "macos/SMB2-macOS.zip"], [mac_files]),
    "phones": ([BUILD / "android/SMB2-Android.apk", BUILD / "ios/SMB2-iOS.ipa"], [phones]),
    "web": ([BUILD / "web/index.pck", BUILD / "web/index.wasm"], [web_files]),
}

if __name__ == "__main__":
    chosen = [JOBS[name] for name in (sys.argv[1:] or JOBS)]
    pieces = rom_pieces()
    for builds, _ in chosen:
        for build in builds:
            check(build, pieces)
    OUT.mkdir(parents=True, exist_ok=True)
    LICENSE.write_text(("\n\n" + "=" * 78 + "\n\n").join(
        f"{file.name.removeprefix('LICENSE.').removesuffix('.txt') if file.parent.name != 'portal' else 'mari0'}\n\n{file.read_text(encoding='utf-8')}" for file in LICENSES), encoding="utf-8")
    with concurrent.futures.ThreadPoolExecutor(4) as pool:
        for job in [pool.submit(j) for _, jobs in chosen for j in jobs]:
            job.result()
    for file in sorted(OUT.glob(START + "*")):
        print(f"{file.stat().st_size / 1e6:8.1f} MB  {file.name}")
