"""Makes index.html from Godot's own page: page.py GODOT_HTML FOLDER"""
import json, pathlib, sys

page, folder = pathlib.Path(sys.argv[1]).read_text(encoding="utf-8"), pathlib.Path(sys.argv[2])
config = {
    "args": [], "canvasResizePolicy": 2, "emscriptenPoolSize": 8, "ensureCrossOriginIsolationHeaders": False, "executable": "index",
    "experimentalVK": True, "fileSizes": {name: (folder / name).stat().st_size for name in ("index.pck", "index.wasm")},
    "focusCanvas": True, "gdextensionLibs": [], "godotPoolSize": 4, "serviceWorker": "",
}
for name, value in {
    "$GODOT_PROJECT_NAME": "Super Mario Bros. 2 Definitive Edition", "$GODOT_SPLASH_COLOR": "#000",
    "$GODOT_SPLASH_CLASSES": "show-image--true fullsize--false use-filter--false", "$GODOT_SPLASH": "index.png", "$GODOT_URL": "index.js",
    "$GODOT_HEAD_INCLUDE": '<link rel="icon" href="index.png"><style>#status-splash { width: 256px; image-rendering: pixelated; }</style>',
    "$GODOT_CONFIG": json.dumps(config), "$GODOT_THREADS_ENABLED": "false",
}.items():
    page = page.replace(name, value)
(folder / "index.html").write_text(page, encoding="utf-8", newline="\n")
