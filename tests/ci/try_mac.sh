#!/bin/bash
# When the game hangs, `sample` writes down where, and the screen is kept too.
mkdir -p results/mac; R="$PWD/results/mac"; python3 tests/make_test_rom.py /tmp/test.nes; cd godot/build/macos; unzip -q SMB2-macOS.zip; APP="$PWD/Super Mario Bros. 2 Definitive Edition.app"; cd ../../..
codesign --verify --deep --strict "$APP" && echo "signature fine"; sw_vers; uname -m
run(){ N=$1; shift
  script -q "$R/$N.log" "$APP/Contents/MacOS/Super Mario Bros. 2 Definitive Edition" "$@" > /dev/null 2>&1 < /dev/null & P=$!
  for _ in $(seq 40); do sleep 1; kill -0 $P 2> /dev/null || break; done
  if kill -0 $P 2> /dev/null; then echo "$N: HANGS"; G=$(pgrep -f "Contents/MacOS/Super Mario" | tail -1); screencapture -x "$R/$N.screen.png"; sample "$G" 2 -file "$R/$N.sample.txt" > /dev/null 2>&1; kill -9 "$G" $P
  else wait $P; echo "$N: exit $?"; fi
  grep -v "has no" "$R/$N.log" | tail -12; }
run no_rom --verbose -- --turbo --no-rom --shots 60 --shot-dir "$R" --frames 62
run menu --verbose -- --rom /tmp/test.nes --set visuals/style=1 --key 60:Enter --key 90:Down --shots 120,300 --state 119:10 --state 419:10 --shot-dir "$R" --frames 420
run menu_no_sound --audio-driver Dummy --verbose -- --rom /tmp/test.nes --shots 130 --shot-dir "$R" --frames 200
run menu_no_window --headless --verbose -- --rom /tmp/test.nes --frames 200
! ls results/mac/*.sample.txt 2> /dev/null
