#!/bin/bash
# Builds the browser version into godot/build/web/: tools/web/build.sh [quick]
# tools/web/prepare.sh has to run once before. "quick" leaves out the last
# optimization, which takes the longest, for trying something out.
set -e
HERE="$(cd "$(dirname "$0")" && pwd)"; ROOT="$HERE/../.."; . "$HERE/env.sh"
# .NET brings its own version of these tools, and C# code made with another one crashes right away.
unset EMSDK EM_CONFIG EMSDK_PYTHON
PATH="$(tr : '\n' <<< "$PATH" | grep -v "/emsdk" | paste -sd:)"
GODOT="${GODOT:-$HOME/Desktop/Programs/Godot/Godot_v4.6.2-stable_mono_win64_console.exe}"
PAGE="$ROOT/godot/build/web"; mkdir -p "$PAGE"

# The game's own files. Godot doesn't always end by itself after an export, so it is stopped once they are there.
rm -f "$PAGE/index.pck"
"$GODOT" --headless --path "$ROOT/godot" --export-pack "Browser files" build/web/index.pck > "$W/pack.log" 2>&1 & export=$!
size=0
for ((i = 0; i < 100; i++)); do
    sleep 2; now=$(stat -c %s "$PAGE/index.pck" 2>/dev/null || echo 0)
    if ! kill -0 $export 2>/dev/null || { [ "$now" != 0 ] && [ "$now" = "$size" ]; }; then break; fi
    size=$now
done
kill $export 2>/dev/null || true
[ -s "$PAGE/index.pck" ] || { cat "$W/pack.log"; exit 1; }

# The C# code, in a copy, because the packages for the web have the same names as the usual ones
mkdir -p "$W/game"; cd "$W/game"; rm -rf scripts
cp -r "$ROOT/godot/scripts" "$ROOT/godot/Smb2Godot.csproj" "$ROOT/godot/project.godot" .
cat > nuget.config <<X
<configuration><packageSources><clear/><add key="web" value="$(cygpath -w "$W/nupkgs")"/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources></configuration>
X
rm -rf "$W/out"
dotnet publish Smb2Godot.csproj -c ExportRelease -r browser-wasm --self-contained true -o "$(cygpath -w "$W/out")" -p:GodotTargetPlatform=web \
    "-p:BaseLibGodotPath=$(cygpath -w "$W/lib/libgodot")" -p:WasmEnableThreads=false -p:RunAOTCompilation=true -p:WasmEmitSymbolMap=false \
    -p:EmccLinkOptimizationFlag=$([ "$1" = quick ] && echo -O1 || echo -O2) > "$W/publish.log" 2>&1 || { grep error "$W/publish.log" | sort -u | head; exit 1; }

rm -rf "$PAGE/_framework"; cp -r "$W/out/AppBundle/_framework" "$PAGE/"; rm -f "$PAGE"/_framework/*.map "$PAGE"/_framework/*.symbols
mv "$PAGE/_framework/dotnet.native.wasm" "$PAGE/index.wasm"
cp "$W/lib/godot.js" "$PAGE/index.js"
for part in audio.worklet audio.position.worklet; do cp "$W/lib/godot.$part.js" "$PAGE/index.$part.js"; done
cp "$ROOT/godot/icon.png" "$PAGE/index.png"
cp "$HERE/Play in Browser.cmd" "$PAGE/"
touch "$PAGE/.nojekyll" # GitHub Pages leaves out folders that begin with _ otherwise
python "$HERE/lighter.py" "$PAGE"
python "$HERE/page.py" "$W/lib/godot.html" "$PAGE"
echo "Done: godot/build/web, $(du -sm "$PAGE" | cut -f1) MB"
