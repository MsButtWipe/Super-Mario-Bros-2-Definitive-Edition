// Serves godot/build/web for tests at http://127.0.0.1:8797/: node tools/web/server.mjs
// "?args=--report-speed --play 300" passes arguments to the game, see scripts/DevTools.cs.
import { createServer } from "node:http";
import { readFile } from "node:fs/promises";
import { extname, join, normalize } from "node:path";

const folder = join(import.meta.dirname, "../../godot/build/web");
const types = { ".html": "text/html", ".js": "text/javascript", ".wasm": "application/wasm", ".png": "image/png" };

createServer(async (request, answer) => {
	const url = new URL(request.url, "http://x"), args = url.searchParams.get("args");
	const file = normalize(decodeURIComponent(url.pathname)).replace(/^[\\/]+/, "") || "index.html";
	try {
		let data = await readFile(join(folder, file));
		if (args) data = String(data).replace('"args": []', '"args": ' + JSON.stringify(["--", ...args.split(" ")]));
		answer.writeHead(200, { "content-type": types[extname(file)] ?? "application/octet-stream", "cache-control": "no-store" });
		answer.end(data);
	} catch {
		answer.writeHead(404);
		answer.end();
	}
}).listen(process.env.PORT ?? 8797, "127.0.0.1");
