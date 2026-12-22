#!/bin/bash
sudo apt-get install -y xvfb libgl1-mesa-dri libglx-mesa0 libegl1 > /dev/null
python3 tests/make_test_rom.py /tmp/test.nes; mkdir -p results/linux; G="$PWD/godot/build/linux/SMB2-Linux.x86_64"
echo "== without a ROM"; xvfb-run -a -s "-screen 0 1280x800x24" timeout 60 "$G" -- --turbo --no-rom --shots 60 --shot-dir "$PWD"/results/linux --frames 62 > results/linux/no_rom.log 2>&1; echo "exit $?"
echo "== with the test program"; xvfb-run -a -s "-screen 0 1280x800x24" timeout 90 "$G" -- --rom /tmp/test.nes --set visuals/style=1 --key 60:Enter --key 90:Down --shots 120,300 --state 119:10 --state 419:10 --shot-dir "$PWD"/results/linux --frames 420 > results/linux/run.log 2>&1; echo "exit $?"; tail -5 results/linux/run.log
! grep -hE "ERROR|Exception" results/linux/*.log | grep -v "status < 0"
