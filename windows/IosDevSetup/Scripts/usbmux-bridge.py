#!/usr/bin/env python3
"""Serves the usbmuxd socket in WSL and carries every client connection over this process's
stdin/stdout to iOSDevSetup.exe on Windows, which connects each one to Apple Mobile Device
Service (127.0.0.1:27015). Embedded in iOSDevSetup.exe; run as root. Exits when stdin closes.

Why: passing the device into WSL with usbipd stalls its USB link during app installs
(xtool issue #19), so Windows keeps the device and WSL talks to Apple's service instead.

Frames, both directions: kind (1 byte) + connection id (4 bytes) + payload length (4 bytes),
big endian, then the payload. Kinds: O = opened (to Windows), D = data, C = closed.
"""
import asyncio
import os
import struct
import subprocess
import sys

SOCKET = "/var/run/usbmuxd"
HEADER = struct.Struct(">cII")


async def main() -> None:
    loop = asyncio.get_running_loop()
    stdin = asyncio.StreamReader(limit=1 << 22)
    await loop.connect_read_pipe(lambda: asyncio.StreamReaderProtocol(stdin), sys.stdin.buffer)
    transport, protocol = await loop.connect_write_pipe(asyncio.streams.FlowControlMixin, sys.stdout.buffer)
    stdout = asyncio.StreamWriter(transport, protocol, None, loop)
    out_lock = asyncio.Lock()
    clients: dict[int, asyncio.StreamWriter] = {}
    next_id = 0

    async def send(kind: bytes, cid: int, payload: bytes = b"") -> None:
        async with out_lock:
            stdout.write(HEADER.pack(kind, cid, len(payload)) + payload)
            await stdout.drain()

    async def serve(reader: asyncio.StreamReader, writer: asyncio.StreamWriter) -> None:
        nonlocal next_id
        next_id += 1
        cid = next_id
        clients[cid] = writer
        try:
            await send(b"O", cid)
            while data := await reader.read(65536):
                await send(b"D", cid, data)
        except (ConnectionError, OSError):
            pass
        finally:
            # Still known: the client hung up first, so tell Windows. Otherwise Windows closed it.
            if clients.pop(cid, None) is not None:
                try:
                    await send(b"C", cid)
                except (ConnectionError, OSError):
                    pass
            writer.close()

    # The device no longer comes into WSL, so a local usbmuxd would only hold the socket.
    subprocess.run(["pkill", "-x", "usbmuxd"], check=False)
    try:
        os.unlink(SOCKET)
    except FileNotFoundError:
        pass
    server = await asyncio.start_unix_server(serve, SOCKET)
    os.chmod(SOCKET, 0o666)
    ours = os.stat(SOCKET).st_ino
    print("usbmux bridge ready", file=sys.stderr, flush=True)

    try:
        while True:
            try:
                kind, cid, size = HEADER.unpack(await stdin.readexactly(HEADER.size))
                payload = await stdin.readexactly(size) if size else b""
            except asyncio.IncompleteReadError:
                return  # the app closed
            writer = clients.get(cid)
            if writer is None:
                continue
            if kind == b"D":
                writer.write(payload)
                try:
                    await writer.drain()
                except (ConnectionError, OSError):
                    pass
            elif kind == b"C":
                clients.pop(cid, None)
                writer.close()
    finally:
        server.close()
        try:
            if os.stat(SOCKET).st_ino == ours:  # don't remove a newer bridge's socket
                os.unlink(SOCKET)
        except OSError:
            pass


if __name__ == "__main__":
    try:
        asyncio.run(main())
    except KeyboardInterrupt:
        pass
