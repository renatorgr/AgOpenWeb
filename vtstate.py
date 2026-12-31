# What the page's link says of the terminal: the app's own log lines, asked over its web socket.
import base64, os, socket, struct, sys, time, re
s = socket.create_connection(("127.0.0.1", 5599), 5); s.settimeout(3)
k = base64.b64encode(os.urandom(16)).decode()
for path in ("/ws",):
    s.sendall(f"GET {path} HTTP/1.1\r\nHost: 127.0.0.1:5599\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: {k}\r\nSec-WebSocket-Version: 13\r\n\r\n".encode())
buf = b""; end = time.time() + 6
while time.time() < end:
    try: d = s.recv(65536)
    except Exception: break
    if not d: break
    buf += d
found = re.findall(rb'\{"type":"link".*?\}', buf)
print("RESULT", sys.argv[1], "card:", re.findall(rb'"adapter":"[^"]*"|"gateway":"[^"]*"|"state":"[^"]*"|"why":"[^"]*"', found[-1]) if found else f"no link message in {len(buf)} bytes, {buf[:40]!r}")
