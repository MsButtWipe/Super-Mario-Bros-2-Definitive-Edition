#!/bin/bash
# build.sh PRESET... : exports the game, signed with a key only for this test
cd godot; mkdir -p build/linux build/android build/macos build/ios
if [ "$(uname)" = Linux ]; then
  mkdir -p "$HOME/.config/godot"
  printf '[gd_resource type="EditorSettings" format=3]\n\n[resource]\nexport/android/java_sdk_path = "%s"\nexport/android/android_sdk_path = "%s"\n' "$JAVA_HOME" "$ANDROID_HOME" > "$HOME/.config/godot/editor_settings-4.6.tres"
  keytool -genkeypair -keystore /tmp/test.keystore -storepass android -keypass android -alias test -keyalg RSA -keysize 2048 -validity 30 -dname "CN=Test" 2> /dev/null
  export GODOT_ANDROID_KEYSTORE_RELEASE_PATH=/tmp/test.keystore GODOT_ANDROID_KEYSTORE_RELEASE_USER=test GODOT_ANDROID_KEYSTORE_RELEASE_PASSWORD=android
fi
"$GODOT_EXE" --headless --path . --import > ../results/import.log 2>&1
for p in "$@"; do "$GODOT_EXE" --headless --path . --export-release "$p" > "../results/build_$p.log" 2>&1; echo "$p: exit $?"; grep -E "^ERROR|error [A-Z]+[0-9]+|failed" "../results/build_$p.log" | grep -v "shutdown_adb" | head -20; done
find build -maxdepth 2 | xargs ls -lad; true
