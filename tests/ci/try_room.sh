#!/bin/bash
# try_room.sh GAME FOLDER : two copies of the game meet in a room with a code.
# The game is the only file in its folder, as after an update. A Mac app comes with its folder.
G="$1"; R="$2"; python3 "$(dirname "$0")/../room_server.py" 26190 80 > /dev/null 2>&1 & sleep 1
ALL="--headless -- --rom /tmp/test.nes --room-server ws://127.0.0.1:26190 --room-code ABC234"
HOME="$(mktemp -d)" "$G" $ALL --frames 2100 --state 1800:0 --host-room 200 > "$R/room_host.log" 2>&1 & HOST=$!
HOME="$(mktemp -d)" "$G" $ALL --frames 1900 --state 1800:0 --join-room 600:ABC234 > "$R/room_guest.log" 2>&1
wait $HOST  # Its last lines are only written when it ends
grep -h STATE "$R"/room_*.log
grep -q "others=1" "$R/room_guest.log" && grep -q "others=1" "$R/room_host.log" && echo "room: they met" || { echo "ROOM FAILED"; tail -n 15 "$R"/room_*.log; exit 1; }
