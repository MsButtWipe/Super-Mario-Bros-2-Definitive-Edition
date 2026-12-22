#!/bin/bash
mkdir -p results/mac; R="$PWD/results/mac"; CI="$PWD/tests/ci"; python3 tests/make_test_rom.py /tmp/test.nes; cd godot/build/macos; unzip -q SMB2-macOS.zip; APP="$PWD/Super Mario Bros. 2 Definitive Edition.app"; EXE="$APP/Contents/MacOS/Super Mario Bros. 2 Definitive Edition"
echo "== signed by Godot"; codesign -dvvv --entitlements - "$APP" 2>&1 | head -40; "$EXE" --headless --version; echo "exit $?"
sleep 2; log show --last 1m --style compact --predicate 'process == "amfid" OR process == "taskgated-helper" OR process == "taskgated" OR (process == "kernel" AND (eventMessage CONTAINS "AMFI" OR eventMessage CONTAINS "CODE SIGNING"))' 2> /dev/null | tail -25
echo "== signed by Apple's tool"; bash "$CI/sign_mac.sh" "$APP"; "$EXE" --headless --version; echo "exit $?"
ditto -c -k --keepParent "$APP" "$R/../SMB2-macOS.zip"
run(){ python3 "$CI/watch_mac.py" "$1" "$R" 30 "${@:2}"; grep -v "has no" "$R/$1.log" | tail -8; }
run no_window "$EXE" --headless --verbose -- --rom /tmp/test.nes --frames 200
run no_rom "$EXE" --verbose -- --turbo --no-rom --shots 60 --shot-dir "$R" --frames 62
run menu "$EXE" --verbose -- --rom /tmp/test.nes --set visuals/style=1 --key 60:Enter --key 90:Down --shots 120,300 --state 119:10 --state 419:10 --shot-dir "$R" --frames 420
run menu_no_sound "$EXE" --audio-driver Dummy --verbose -- --rom /tmp/test.nes --shots 130 --shot-dir "$R" --frames 200
echo "== opened like a player would"; open "$APP"; sleep 12; pgrep -fl "Contents/MacOS/Super Mario" || echo "NOT RUNNING"; screencapture -x "$R/opened.screen.png"; P=$(pgrep -f "Contents/MacOS/Super Mario" | head -1); [ -n "$P" ] && sample "$P" 2 -file "$R/opened.sample.txt" > /dev/null 2>&1; pkill -f "Contents/MacOS/Super Mario"
ls ~/Library/Logs/DiagnosticReports 2> /dev/null; cp ~/Library/Logs/DiagnosticReports/*Super* "$R" 2> /dev/null
! ls "$R" | grep -E "^(no|menu).*sample"
