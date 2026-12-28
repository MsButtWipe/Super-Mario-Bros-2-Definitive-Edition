// Drives a Chrome without a window, started with
//   chrome --headless=new --remote-debugging-port=9444 --user-data-dir=AN_EMPTY_FOLDER about:blank
// node tools/web/do.mjs "go http://127.0.0.1:8797/" "wait 12" "click 503 328" "file C:/smb2.nes" "press Z" "hold ArrowRight 1.5" "shot title.jpg" "log Speed"
import { writeFileSync } from "node:fs";

const pages = await (await fetch(`http://127.0.0.1:${process.env.WEB_PORT ?? 9444}/json`)).json();
const socket = new WebSocket(pages.find(page => page.type === "page").webSocketDebuggerUrl);
await new Promise(done => socket.onopen = done);
const waiting = {}, log = [];
let count = 0, chooser = null;

socket.onmessage = event => {
	const { id, method, params, result } = JSON.parse(event.data);
	if (id) waiting[id](result);
	else if (method === "Runtime.consoleAPICalled") log.push(params.args.map(a => a.value ?? a.description).join(" "));
	else if (method === "Runtime.exceptionThrown") log.push("error: " + (params.exceptionDetails.exception?.description ?? params.exceptionDetails.text));
	else if (method === "Page.fileChooserOpened") chooser = params;
};

const send = (method, params = {}) => new Promise(done => { waiting[++count] = done; socket.send(JSON.stringify({ id: count, method, params })); });
const sleep = seconds => new Promise(done => setTimeout(done, seconds * 1000));
const codes = { ArrowLeft: 37, ArrowUp: 38, ArrowRight: 39, ArrowDown: 40, Enter: 13, Escape: 27, Backspace: 8 };
const key = (type, k) => send("Input.dispatchKeyEvent", {
	type, key: k.length === 1 ? k.toLowerCase() : k, windowsVirtualKeyCode: codes[k] ?? k.toUpperCase().charCodeAt(0),
	code: k.length > 1 ? k : /\d/.test(k) ? "Digit" + k : "Key" + k.toUpperCase(),
});

await send("Runtime.enable");
await send("Page.enable");
await send("Page.setInterceptFileChooserDialog", { enabled: true });

for (const step of process.argv.slice(2)) {
	const [what, ...rest] = step.split(" "), all = rest.join(" ");
	if (what === "go") await send("Page.navigate", { url: all });
	else if (what === "wait") await sleep(+rest[0]);
	else if (what === "press" || what === "hold") {
		await key("keyDown", rest[0]);
		await sleep(+rest[1] || 0.1);
		await key("keyUp", rest[0]);
		await sleep(0.25);
	} else if (what === "click") {
		for (const type of ["mouseMoved", "mousePressed", "mouseReleased"]) {
			await send("Input.dispatchMouseEvent", { type, x: +rest[0], y: +rest[1], button: type === "mouseMoved" ? "none" : "left", clickCount: 1 });
			await sleep(0.1);
		}
	} else if (what === "file") {
		for (let i = 0; i < 50 && !chooser; i++) await sleep(0.1);
		if (chooser) await send("DOM.setFileInputFiles", { files: [all], backendNodeId: chooser.backendNodeId });
		else console.log("No window for a file opened.");
		chooser = null;
	} else if (what === "shot") writeFileSync(all, Buffer.from((await send("Page.captureScreenshot", { format: "jpeg", quality: 80 })).data, "base64"));
	else if (what === "log") console.log(log.filter(line => line.includes(all)).join("\n"));
	else console.log("What is " + what + "?");
}

socket.close();
