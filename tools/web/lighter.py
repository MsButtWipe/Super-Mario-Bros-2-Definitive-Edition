"""Makes the page lighter for phones and consoles, as in Super Mario Bros. Definitive Edition. usage: lighter.py <folder of the page>
Every change must fit exactly once, so another engine version can't be changed wrongly without anyone noticing."""
import sys, pathlib

page = pathlib.Path(sys.argv[1])
FIRST = """// The engine asks for these two in every frame. Asking makes the page wait for the graphics chip, so they are remembered here.
(() => {
	const all = globalThis.WebGL2RenderingContext?.prototype; if (!all) return;
	const { getParameter, enable, disable, bindFramebuffer, deleteFramebuffer } = all; let scissor = false, frame = null;
	all.enable = function (what) { if (what === 3089) scissor = true; enable.call(this, what); };
	all.disable = function (what) { if (what === 3089) scissor = false; disable.call(this, what); };
	all.bindFramebuffer = function (target, buffer) { if (target !== 36008) frame = buffer; bindFramebuffer.call(this, target, buffer); };
	all.deleteFramebuffer = function (buffer) { if (buffer && buffer === frame) frame = null; deleteFramebuffer.call(this, buffer); };
	// The engine marks the end of each part of a frame, about 17 times. Every mark makes the browser hand everything over at once,
	// so all marks of one frame share a single one, set when the frame is done.
	const { fenceSync, getSyncParameter, deleteSync, clientWaitSync, waitSync } = all; let shared = null;
	all.fenceSync = function (condition, flags) {
		if (!shared) {
			const mine = shared = { mark: null, uses: 0 };
			queueMicrotask(() => { shared = null; if (mine.uses > 0) mine.mark = fenceSync.call(this, condition, flags); });
		}
		shared.uses++; return { shared };
	};
	all.getSyncParameter = function (sync, what) { const mark = sync.shared.mark; return mark ? getSyncParameter.call(this, mark, what) : what === 0x9114 ? 0x9118 : null; };
	all.deleteSync = function (sync) { if (sync && --sync.shared.uses === 0 && sync.shared.mark) deleteSync.call(this, sync.shared.mark); };
	all.clientWaitSync = function (sync, flags, time) { const mark = sync.shared.mark; return mark ? clientWaitSync.call(this, mark, flags, time) : 0x911B; };
	all.waitSync = function (sync, flags, time) { if (sync.shared.mark) waitSync.call(this, sync.shared.mark, flags, time); };
	all.getParameter = function (what) { return what === 3089 ? scissor : what === 36006 ? frame : getParameter.call(this, what); };
})();
"""
CHANGES = {
    "_framework/dotnet.native.js": [
        # Each frame is copied to the page as a whole, so the browser needn't keep the last one as well.
        ("webGLContextAttributes['preserveDrawingBuffer'] = true;", "webGLContextAttributes['preserveDrawingBuffer'] = false;"),
        ("webGLContextAttributes.preserveDrawingBuffer = true;", "webGLContextAttributes.preserveDrawingBuffer = false;"),
        # The game file is large, so it is not copied once more.
        ("FS.writeFile(path, new Uint8Array(buffer));", "FS.writeFile(path, new Uint8Array(buffer), { canOwn: true });"),
    ],
    "index.js": [],
}
for name, changes in CHANGES.items():
    text = (page / name).read_text(encoding="utf8")
    for old, new in changes:
        if text.count(old) != 1:
            sys.exit(f"lighter.py: found {text.count(old)} times instead of once: {old[:70]}")
        text = text.replace(old, new)
    (page / name).write_text((FIRST if name == "index.js" else "") + text, encoding="utf8", newline="\n")
