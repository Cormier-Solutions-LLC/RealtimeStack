
"""Exercise the installed SDK handshake against a loopback TLS fixture on Linux."""
import base64
import hashlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import ssl
import subprocess
import tempfile
from threading import Thread
from urllib.parse import parse_qs, urlsplit

ticket = "fixture-only-ticket"

class GatewayFixture(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    def log_message(self, *args):
        pass

    def do_GET(self):
        path = urlsplit(self.path)
        if path.path != "/fixture/ws" or parse_qs(path.query).get("ticket") != [ticket]:
            self.send_error(401)
            return
        key = self.headers.get("Sec-WebSocket-Key", "")
        assert key and self.headers.get("Sec-WebSocket-Protocol") == "realtimestack.v1"
        accept = hashlib.sha1((key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11").encode()).digest()
        self.send_response(101)
        self.send_header("Upgrade", "websocket")
        self.send_header("Connection", "Upgrade")
        self.send_header("Sec-WebSocket-Protocol", "realtimestack.v1")
        self.send_header("Sec-WebSocket-Accept", base64.b64encode(accept).decode())
        self.end_headers()
        self.connection.settimeout(4)
        try:
            if self.rfile.read(2):
                self.wfile.write(bytes.fromhex("880203e8"))
        except (OSError, TimeoutError):
            pass
        self.close_connection = True

with tempfile.TemporaryDirectory() as raw:
    directory = Path(raw)
    cert, key = directory / "cert.pem", directory / "key.pem"
    subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1", "-subj",
                    "/CN=localhost", "-addext", "subjectAltName=DNS:localhost", "-keyout", key, "-out", cert],
                   check=True, capture_output=True, timeout=15)
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    context.minimum_version = ssl.TLSVersion.TLSv1_2
    context.load_cert_chain(cert, key)
    with ThreadingHTTPServer(("127.0.0.1", 0), GatewayFixture) as server:
        server.socket = context.wrap_socket(server.socket, server_side=True)
        thread = Thread(target=server.serve_forever, daemon=True)
        thread.start()
        origin = f"wss://localhost:{server.server_port}/fixture/ws"

        def connect(credential, code):
            env = {**os.environ, "SSL_CERT_FILE": str(cert), "REALTIMESTACK_TICKET": credential}
            entry = ([os.environ["CLI_TOOL"]] if "CLI_TOOL" in os.environ else
                     [os.environ.get("DOTNET", "dotnet"), "bin/Release/net11.0/realtime.dll"])
            command = [*entry, "connect", origin, "--apply", "--json", "--non-interactive"]
            result = subprocess.run(command, env=env, capture_output=True, stdin=subprocess.DEVNULL, timeout=20)
            assert result.returncode == code, (result.returncode, result.stdout, result.stderr)
            assert credential.encode() not in result.stdout + result.stderr
            return json.loads(result.stdout)

        try:
            assert connect(ticket, 0)["result"] == {"connected": True, "disconnected": True}
            assert not connect("fixture-revoked-ticket", 3)["ok"]
        finally:
            server.shutdown()
            thread.join()
