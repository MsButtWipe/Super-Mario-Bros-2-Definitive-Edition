#!/bin/bash
sudo apt-get install -y xvfb libgl1-mesa-dri libglx-mesa0 libegl1 > /dev/null
python3 tests/make_test_rom.py /tmp/test.nes; mkdir -p results/linux; G="$PWD/godot/build/linux/SMB2-Linux.x86_64"
echo "== without a ROM"; xvfb-run -a -s "-screen 0 1280x800x24" timeout 60 "$G" -- --turbo --no-rom --shots 60 --shot-dir "$PWD"/results/linux --frames 62 > results/linux/no_rom.log 2>&1; echo "exit $?"
echo "== with the test program"; xvfb-run -a -s "-screen 0 1280x800x24" timeout 90 "$G" -- --rom /tmp/test.nes --set visuals/style=1 --key 60:Z --key 90:Down --shots 120,300 --state 119:10 --state 419:10 --shot-dir "$PWD"/results/linux --frames 420 > results/linux/run.log 2>&1; echo "exit $?"; tail -5 results/linux/run.log
echo "== installer"; N="Super Mario Bros 2 Definitive Edition"; export HOME="$(mktemp -d)"; unset XDG_DATA_HOME XDG_CONFIG_HOME; D="$HOME/.local/share/smb2-definitive-edition"
python3 tools/installer/linux.py "$G" /tmp/setup.run 1.0.0 godot/icon.png godot/scripts/nes/LICENSE.nescafe.txt && sh /tmp/setup.run || exit 1
cat "$HOME"/.local/share/applications/*.desktop; desktop-file-validate "$HOME"/.local/share/applications/*.desktop 2> /dev/null
timeout 60 "$D/$N.x86_64" --headless -- --rom /tmp/test.nes --frames 200 > results/linux/installed.log 2>&1; echo "exit $?"; [ -d "$HOME/.local/share/godot/app_userdata/Super Mario Bros. 2 Definitive Edition/resource_packs" ] && echo "installed: runs" || { echo "INSTALLED COPY FAILED"; find "$HOME" -maxdepth 6 | head -30; exit 1; }
sh "$D/uninstall.sh"; [ ! -e "$D" ] && [ -z "$(ls "$HOME/.local/share/applications")" ] && [ -d "$HOME/.local/share/godot/app_userdata/Super Mario Bros. 2 Definitive Edition/resource_packs" ] && echo "uninstalled: only the saves are left" || { echo "UNINSTALL FAILED"; ls -AR "$D"; exit 1; }
echo "== portable"; P="$(mktemp -d)"; cp "$G" "$P/game"; touch "$P/portable.txt"; rm -rf "$HOME/.local/share/godot"
timeout 60 "$P/game" --headless -- --rom /tmp/test.nes --frames 200 > results/linux/portable.log 2>&1; [ -d "$P/config/resource_packs" ] && [ ! -e "$HOME/.local/share/godot/app_userdata/Super Mario Bros. 2 Definitive Edition/resource_packs" ] && echo "portable: keeps its data beside it" || { echo "PORTABLE FAILED"; exit 1; }
echo "== room"; rm "$P/portable.txt"; bash tests/ci/try_room.sh "$P/game" "$PWD/results/linux" || exit 1
# A copy without the library beside it says so when it starts, and brings its own later
! grep -hE "ERROR|Exception" results/linux/*.log | grep -vE "status < 0|dynamic library|exists\(path\)|webrtc_native.gdextension"
