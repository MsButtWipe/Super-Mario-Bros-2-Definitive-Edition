#!/bin/bash
# Puts godot/build/web on the game's public page, as the only commit of the branch gh-pages:
#   bash tools/web/publish.sh          makes the page in godot/build/pages, to try it
#   bash tools/web/publish.sh push     also puts it online
set -e
cd "$(dirname "$0")/../.."
page=godot/build/pages
rm -rf "$page"
mkdir -p "$page"
cp -r godot/build/web/. "$page/"
rm -f "$page"/*.cmd "$page"/*.import

# Other games of the same account share the address, and with it the place for saves.
# This one gets its own, or two games that are open at once would undo each other's saves.
python - "$page/index.html" <<'PY'
import sys
path = sys.argv[1]
text = open(path, encoding="utf-8", newline="").read()
before = 'GODOT_CONFIG = {"args": [],'
assert text.count(before) == 1
text = text.replace(before, before + ' "persistentPaths": ["/userfs/godot/app_userdata/SMB2 Godot"],')
open(path, "w", encoding="utf-8", newline="").write(text)
PY
touch "$page/.nojekyll"
[ "$1" = push ] || exit 0

name=$(git config user.name) mail=$(git config user.email) origin=$(git remote get-url origin)
cd "$page"
git init -q -b gh-pages
git config user.name "$name"
git config user.email "$mail"
git config core.autocrlf false
git add -A
git commit -qm "Super Mario Bros. 2 Definitive Edition in the browser"
git ${GIT_LOGIN:+-c credential.helper= -c credential.helper="$GIT_LOGIN"} push -qf "$origin" gh-pages
