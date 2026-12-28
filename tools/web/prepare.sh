#!/bin/bash
# Makes the tools for the browser version, once: tools/web/prepare.sh
# Godot can't export C# games for browsers yet. This builds Godot 4.6.2 from
# its source with godot-4.6.2-web.patch, which is the unfinished work of
# https://github.com/godotengine/godot/pull/118976, fitted to 4.6.2.
# It takes about half an hour and 12 GB in web-tools/ (or $WEB_TOOLS).
# Needs git, Python and Godot 4.6.2 .NET (set GODOT when it is somewhere else).
set -e
HERE="$(cd "$(dirname "$0")" && pwd)"; . "$HERE/env.sh"
GODOT="${GODOT:-$HOME/Desktop/Programs/Godot/Godot_v4.6.2-stable_mono_win64_console.exe}"
mkdir -p "$W"; cd "$W"

[ -d emsdk ] || git clone -q https://github.com/emscripten-core/emsdk
(cd emsdk && ./emsdk install 3.1.56 && ./emsdk activate 3.1.56)
if [ ! -d dotnet ]; then
    curl -sSLo dotnet-install.ps1 https://dot.net/v1/dotnet-install.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File dotnet-install.ps1 -Version 10.0.405 -InstallDir "$(cygpath -w "$W/dotnet")" -NoPath
fi
. "$HERE/env.sh"
dotnet workload install wasm-tools

[ -d venv ] || python -m venv venv
venv/Scripts/python -m pip -q install scons
[ -d godot ] || { git clone -q --depth 1 --branch 4.6.2-stable https://github.com/godotengine/godot; git -C godot apply --whitespace=nowarn "$HERE/godot-4.6.2-web.patch"; }

# The C# side: its packages have the same version as the official ones, so they stay in a cache of their own.
mkdir -p nupkgs appdata
cd godot
APPDATA="$(cygpath -w "$W/appdata")" "$GODOT" --headless --generate-mono-glue modules/mono/glue
../venv/Scripts/python "$HERE/csharp.py" "$(cygpath -w "$W/nupkgs")"

../venv/Scripts/scons platform=web target=template_release library_type=static_library module_mono_enabled=yes \
    lto=none disable_crash_handler=yes threads=no scu_build=yes -j"${JOBS:-$(nproc)}"
cd ..; rm -rf lib; mkdir lib
unzip -qo godot/bin/godot.web.template_release.wasm32.nothreads.mono.zip -d lib
echo "Ready. Now: tools/web/build.sh"
