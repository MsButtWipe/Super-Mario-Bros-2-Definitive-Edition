"""A stand-in for the server that brings players with the same room code together, so that tests stay on this computer.
usage: room_server.py [port] [seconds until it ends]   then start the game with --room-server ws://127.0.0.1:26190
Passes every broadcast on to the others in the same channel, like Supabase Realtime."""
import asyncio, base64, hashlib, json, struct, sys

PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 26190
SECONDS = int(sys.argv[2]) if len(sys.argv) > 2 else None
lines = {}

async def read_frame(reader):
    text = b""
    while True:
        first, second = await reader.readexactly(2)
        size = second & 127
        if size == 126: size = struct.unpack(">H", await reader.readexactly(2))[0]
        elif size == 127: size = struct.unpack(">Q", await reader.readexactly(8))[0]
        mask = await reader.readexactly(4) if second & 128 else b"\0" * 4
        data = await reader.readexactly(size)
        data = bytes(b ^ mask[i % 4] for i, b in enumerate(data))
        if first & 15 == 8: raise ConnectionError
        if first & 15 in (9, 10): continue
        text += data
        if first & 128: return text.decode()

def send(writer, message):
    data = json.dumps(message).encode()
    size = bytes([len(data)]) if len(data) < 126 else b"\x7e" + struct.pack(">H", len(data)) if len(data) < 65536 else b"\x7f" + struct.pack(">Q", len(data))
    writer.write(b"\x81" + size + data)

async def talk(reader, writer):
    try:
        head = (await reader.readuntil(b"\r\n\r\n")).decode()
        key = next(l.split(":", 1)[1].strip() for l in head.split("\r\n") if l.lower().startswith("sec-websocket-key"))
        accept = base64.b64encode(hashlib.sha1((key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11").encode()).digest()).decode()
        writer.write(f"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n".encode())
        while True:
            joined, ref, topic, event, payload = json.loads(await read_frame(reader))
            if event == "phx_join":
                lines[writer] = topic
                send(writer, [joined, ref, topic, "phx_reply", {"status": "ok", "response": {}}])
            elif event == "broadcast":
                print(topic, payload["payload"].get("k"), flush=True)
                for other in [w for w, t in lines.items() if t == topic and w is not writer]:
                    send(other, [None, None, topic, "broadcast", payload])
    except (ConnectionError, asyncio.IncompleteReadError):
        pass
    finally:
        lines.pop(writer, None)
        writer.close()

async def main():
    async with await asyncio.start_server(talk, "127.0.0.1", PORT) as server:
        await asyncio.sleep(SECONDS or 1 << 30)

asyncio.run(main())
