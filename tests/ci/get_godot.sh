#!/bin/bash
# get_godot.sh linux_x86_64|macos.universal : the editor and export templates
set -e
mkdir -p "$RUNNER_TEMP/godot" results; cd "$RUNNER_TEMP/godot"
FROM="https://github.com/godotengine/godot/releases/download/$GODOT"
curl -sSfLO "$FROM/Godot_v${GODOT}_mono_$1.zip" & curl -sSfLO "$FROM/Godot_v${GODOT}_mono_export_templates.tpz" & curl -sSfLO "$FROM/SHA512-SUMS.txt" & wait
if command -v sha512sum > /dev/null; then sha512sum -c --ignore-missing SHA512-SUMS.txt; else grep "mono_$1.zip\|mono_export_templates.tpz" SHA512-SUMS.txt | shasum -a 512 -c; fi
unzip -q "Godot_v${GODOT}_mono_$1.zip"
if [ "$1" = linux_x86_64 ]; then
  HOME_OF_TEMPLATES="$HOME/.local/share/godot/export_templates"; EXE=$(ls "$PWD"/Godot_v*/Godot_v*.x86_64)
else
  HOME_OF_TEMPLATES="$HOME/Library/Application Support/Godot/export_templates"; EXE="$PWD/Godot_mono.app/Contents/MacOS/Godot"
fi
mkdir -p "$HOME_OF_TEMPLATES"; unzip -q "Godot_v${GODOT}_mono_export_templates.tpz"; mv templates "$HOME_OF_TEMPLATES/$VERSION_FOLDER"
rm -f ./*.zip ./*.tpz; echo "GODOT_EXE=$EXE" >> "$GITHUB_ENV"; "$EXE" --version
