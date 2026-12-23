#!/bin/sh
# Installs @NAME@ @VERSION@ for the current person. No administrator needed.
#
#   sh "@FILE@"               installs it and adds it to the applications menu
#   ... --dir <folder>        installs into another folder
#   ... --portable            only unpacks: no menu entry and no uninstaller
#
# Saves are in ~/.local/share/godot/app_userdata/Super Mario Bros. 2 Definitive Edition and are never touched.
set -eu
NAME="@NAME@"; ID="@ID@"; SKIP=@LINES@; SUM=@SUM@
DATA="${XDG_DATA_HOME:-$HOME/.local/share}"
DIR="$DATA/$ID"; PORTABLE=0

say() { echo "$1"; if [ ! -t 1 ] && command -v notify-send >/dev/null 2>&1; then notify-send "$NAME" "$1" 2>/dev/null || :; fi; }
fail() { say "$1"; exit 1; }

while [ $# -gt 0 ]; do
  case "$1" in
    --dir) [ $# -gt 1 ] || fail "--dir needs a folder"; DIR="$2"; shift 2 ;;
    --portable) PORTABLE=1; shift ;;
    -h|--help) sed -n '2,8s/^# \{0,1\}//p' "$0"; exit 0 ;;
    *) fail "Unknown option: $1" ;;
  esac
done
case "$DIR" in /*) ;; *) DIR="$PWD/$DIR" ;; esac
[ "$(uname -m)" = x86_64 ] || fail "This game needs a 64-bit Intel or AMD computer."

mkdir -p "$DIR" || fail "Can't write to $DIR"
NEW="$DIR/.new"; rm -rf "$NEW"; mkdir "$NEW" || fail "Can't write to $DIR"
trap 'rm -rf "$NEW"' EXIT
tail -n +$((SKIP+1)) "$0" > "$NEW/files.tar.gz" || fail "Could not unpack. Is the disk full?"
[ "$(sha256sum < "$NEW/files.tar.gz" | cut -d' ' -f1)" = "$SUM" ] || fail "This installer is damaged. Download it again."
tar -xzf "$NEW/files.tar.gz" -C "$NEW" || fail "Could not unpack. Is the disk full?"
rm "$NEW/files.tar.gz"
# Nothing is replaced before everything has been unpacked.
for f in "$NEW"/*; do mv -f "$f" "$DIR/"; done
GAME="$DIR/$NAME.x86_64"
chmod +x "$GAME"

if [ $PORTABLE = 0 ]; then
  mkdir -p "$DATA/applications"
  ENTRY="$DATA/applications/$ID.desktop"
  # Inside quotes, a .desktop file needs these characters escaped.
  RUN=$(printf '%s' "$GAME" | sed 's/[\\"`$]/\\\\&/g; s/%/%%/g')
  cat > "$ENTRY" <<END
[Desktop Entry]
Type=Application
Name=@TITLE@
Exec="$RUN"
Path=$DIR
Icon=$DIR/icon.png
Categories=Game;
Terminal=false
END
  QUOTED=$(printf '%s' "$DIR" | sed "s/'/'\\\\''/g"); QENTRY=$(printf '%s' "$ENTRY" | sed "s/'/'\\\\''/g")
  { echo '#!/bin/sh'
    echo '# Removes the game. Saves in ~/.local/share/godot/app_userdata/Super Mario Bros. 2 Definitive Edition stay.'
    echo "cd '$QUOTED' || exit 1"
    printf 'rm -f --'
    printf " '%s'" @FILES@
    echo " '$QENTRY' '$NAME.x86_64.old' uninstall.sh"
    echo "cd / && rmdir '$QUOTED' 2>/dev/null"
    echo 'echo "Uninstalled. Your saves were kept."'
  } > "$DIR/uninstall.sh"
  chmod +x "$DIR/uninstall.sh"
  command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$DATA/applications" 2>/dev/null || :
  say "Installed. Find @TITLE@ in your applications menu, or run: $GAME"
else
  say "Unpacked to $DIR"
fi
trap - EXIT; rm -rf "$NEW"
exit 0
