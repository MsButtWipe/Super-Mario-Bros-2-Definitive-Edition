#!/bin/bash
A=com.msbuttwipe.smb2definitive; R=results/android; mkdir -p $R; python3 tests/make_test_rom.py /tmp/test.nes
shot(){ adb exec-out screencap -p > $R/$1.png; }
running(){ adb shell pidof $A > /dev/null && echo "$1: running" || echo "$1: NOT RUNNING"; }
tap_text(){ adb shell uiautomator dump /sdcard/ui.xml > /dev/null 2>&1; adb pull /sdcard/ui.xml $R/ui_$2.xml > /dev/null 2>&1
  read -r x y < <(python3 - "$1" $R/ui_$2.xml <<'P'
import re,sys
s=open(sys.argv[2],encoding='utf-8').read()
m=re.search(r'(?:text|content-desc)="[^"]*'+re.escape(sys.argv[1])+r'[^"]*"[^>]*bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"',s)
if m: a=list(map(int,m.groups())); print((a[0]+a[2])//2,(a[1]+a[3])//2)
P
); echo "tap '$1' at $x $y"; [ -n "$x" ] && adb shell input tap $x $y; }
adb root; sleep 3; adb wait-for-device; adb install -r godot/build/android/SMB2-Android.apk; adb logcat -c
adb shell settings put secure immersive_mode_confirmations confirmed
adb push /tmp/test.nes /sdcard/Download/test.nes
adb shell monkey -p $A -c android.intent.category.LAUNCHER 1 > /dev/null 2>&1; sleep 20; running start; shot 1_start
SIZE=$(python3 -c "import struct;print(*struct.unpack('>II',open('$R/1_start.png','rb').read()[16:24]))"); set -- $SIZE; W=$1; H=$2; echo "screen $W x $H"
adb shell input tap $((W/2)) $((H*59/100)); sleep 6; shot 2_picker; tap_text test.nes picker; sleep 12; running chosen; shot 3_title
adb shell am force-stop $A; adb shell "cat /data/data/$A/files/settings.cfg" > $R/settings.cfg; adb shell ls -la /data/data/$A/files
adb shell am start -n $A/com.godot.game.GodotApp > /dev/null; sleep 12; running again; shot 4_again
adb shell input tap $((W/2)) $((H*45/100)); sleep 3; shot 5_menu; adb shell input keyevent KEYCODE_BACK; sleep 2; shot 6_back; running back
adb shell input keyevent KEYCODE_HOME; sleep 3; adb shell am start -n $A/com.godot.game.GodotApp > /dev/null; sleep 4; shot 7_resumed; running resumed
adb shell top -b -n 1 -m 5 | head -12; adb logcat -d > $R/logcat.txt; grep -E "godot|FATAL|AndroidRuntime|mono" $R/logcat.txt | tail -40 | cut -c1-220
grep -E "OpenGL API|Vulkan API|Program linking" $R/logcat.txt | cut -c32-250 | sort | uniq -c
