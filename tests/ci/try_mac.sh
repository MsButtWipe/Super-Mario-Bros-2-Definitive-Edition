#!/bin/bash
mkdir -p results/mac; python3 tests/make_test_rom.py /tmp/test.nes; cd godot/build/macos; unzip -q SMB2-macOS.zip; cp SMB2-macOS.zip ../../../results/; APP="$PWD/Super Mario Bros. 2 Definitive Edition.app"; cd ../../..
codesign --verify --deep --strict --verbose=2 "$APP"; file "$APP/Contents/MacOS/"*
run(){ "$APP/Contents/MacOS/Super Mario Bros. 2 Definitive Edition" -- "$@" & P=$!; ( sleep 80; kill -9 $P 2> /dev/null ) & wait $P; echo "exit $?"; }
echo "== without a ROM"; run --turbo --no-rom --shots 60 --shot-dir "$PWD"/results/mac --frames 62 2>&1 | tee results/mac/no_rom.log | tail -5
echo "== with the test program"; run --rom /tmp/test.nes --set visuals/style=1 --key 60:Enter --key 90:Down --shots 120,300 --state 119:10 --state 419:10 --shot-dir "$PWD"/results/mac --frames 420 2>&1 | tee results/mac/run.log | tail -6
! grep -hE "ERROR|Exception" results/mac/*.log | grep -vi "audio"
