"""Loopback qualification relay. Records actual Studio and Ollama requests for synthetic inputs."""

from contextlib import ExitStack
from http.client import HTTPConnection
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import threading


root = Path(__file__).resolve().parents[1]
scratch = Path(sys.argv[1])
studio_port, provider_port = map(int, sys.argv[2:4])
simulate = len(sys.argv) > 4 and sys.argv[4] == "simulate"
token = os.environ["ODAI_TOKEN"]
with socket.socket() as reservation:
    reservation.bind(("127.0.0.1", 0))
    core_port = reservation.getsockname()[1]


def record(name, payload):
    with (scratch / (name + ".jsonl")).open("a", encoding="utf-8") as file:
        print(json.dumps(payload, ensure_ascii=False), file=file)


class Relay(BaseHTTPRequestHandler):
    def log_message(self, *_):
        pass

    def read_payload(self):
        if self.headers.get("Transfer-Encoding", "").lower() == "chunked":
            parts = []
            while size := int(self.rfile.readline().strip(), 16):
                parts.append(self.rfile.read(size))
                self.rfile.read(2)
            self.rfile.readline()
            return b"".join(parts)
        return self.rfile.read(int(self.headers.get("Content-Length", "0")))

    def serve(self):
        body = self.read_payload() if self.command == "POST" else None
        is_studio = self.server.server_port == studio_port
        headers = {"Content-Type": "application/json"}
        if is_studio:
            if self.headers.get("Authorization") != "Bearer " + token:
                return self.send_error(401)
            if self.path not in ("/v1/instance", "/v1/local-ai/probe", "/v1/chat"):
                return self.send_error(404)
            headers["Authorization"] = "Bearer " + token
            if request_id := self.headers.get("X-Request-Id"):
                headers["X-Request-Id"] = request_id
        elif self.path not in ("/api/version", "/api/tags", "/api/show", "/api/chat"):
            return self.send_error(404)

        chat = self.path in ("/v1/chat", "/api/chat")
        if chat:
            request = json.loads(body)
            if is_studio:
                request = {key: request.get(key) for key in
                           ("model", "language", "system", "messages", "thinking", "context", "temperature", "provider", "endpoint")}
            record("studio" if is_studio else "ollama", request)

        if not is_studio and simulate:
            return self.fixture()
        connection = HTTPConnection("127.0.0.1", core_port if is_studio else 11434, timeout=100)
        try:
            connection.request(self.command, self.path, body, headers)
            response = connection.getresponse()
            content_type = response.getheader("Content-Type", "application/json")
            self.send_response(response.status)
            self.send_header("Content-Type", content_type)
            self.end_headers()
            if not chat or response.status != 200:
                return self.wfile.write(response.read())
            text = []
            for line in response:
                frame = json.loads(line)
                if is_studio and frame.get("type") == "delta":
                    text.append(frame["text"])
                elif not is_studio:
                    text.append(frame.get("message", {}).get("content", ""))
                if is_studio and frame.get("type") == "done":
                    record("core-result", {"text": "".join(text), "reason": frame["reason"]})
                elif not is_studio and frame.get("done"):
                    record("ollama-result", {"text": "".join(text), "reason": frame["done_reason"]})
                self.wfile.write(line)
                self.wfile.flush()
        except (BrokenPipeError, ConnectionResetError):
            pass
        finally:
            connection.close()

    def fixture(self):
        model = "qwen2.5:1.5b"
        fixture = {
            "/api/version": {"version": "0.0.1"},
            "/api/tags": {"models": [{"name": model, "size": 986061892, "digest": "1" * 64}]},
            "/api/show": {"capabilities": ["completion"]},
            "/api/chat": {"message": {"content": "Sortie neutre du témoin."}, "done": True, "done_reason": "stop"},
        }
        data = (json.dumps(fixture[self.path]) + "\n").encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/x-ndjson" if self.path == "/api/chat" else "application/json")
        self.end_headers()
        if self.path == "/api/chat":
            record("ollama-result", {"text": fixture[self.path]["message"]["content"], "reason": "stop"})
        self.wfile.write(data)

    do_GET = do_POST = serve


env = dict(os.environ, ODAI_PORT=str(core_port), ODAI_CLIENTS=json.dumps({"translation-qualification": token}))
core = subprocess.Popen([str(root / "Release" / "OpenDarkAI.Core.exe"), "--stop-on-stdin"],
                        env=env, stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, text=True)
try:
    with ExitStack() as stack:
        provider = stack.enter_context(ThreadingHTTPServer(("127.0.0.1", provider_port), Relay))
        server = stack.enter_context(ThreadingHTTPServer(("127.0.0.1", studio_port), Relay))
        thread = threading.Thread(target=provider.serve_forever, daemon=True)
        thread.start()
        try:
            server.timeout = 0.3
            while core.poll() is None and not (scratch / "stop").exists():
                server.handle_request()
        finally:
            provider.shutdown()
finally:
    if core.poll() is None:
        core.communicate("stop\n", timeout=10)
