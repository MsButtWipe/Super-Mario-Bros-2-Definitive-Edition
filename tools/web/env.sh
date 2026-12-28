# Where the tools for the browser version are, and nothing of the usual ones
export W="${WEB_TOOLS:-$(cd "$HERE/../.." && pwd)/web-tools}"
WW="$(cygpath -w "$W")"
export EMSDK="$WW\\emsdk" EM_CONFIG="$WW\\emsdk\\.emscripten" DOTNET_ROOT="$WW\\dotnet" NUGET_PACKAGES="$WW\\nuget_cache"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_MULTILEVEL_LOOKUP=0 MSBUILDDISABLENODEREUSE=1
for place in "$W"/emsdk/node/*/ "$W/emsdk/upstream/emscripten" "$W/emsdk" "$W/dotnet"; do [ -d "$place" ] && PATH="$place:$PATH"; done
for place in "$W"/emsdk/python/*/; do [ -d "$place" ] && export EMSDK_PYTHON="$(cygpath -w "$place")python.exe"; done
export PATH
