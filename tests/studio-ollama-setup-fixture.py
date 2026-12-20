"""Loopback Ollama witness. All transfers and model files are fictitious."""

import json
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer


MODELS = {
    "qwen2.5:1.5b": (986_061_892, ["completion"]),
    "qwen2.5:3b": (1_900_000_000, ["completion"]),
    "qwen3-embedding:0.6b": (639_150_858, ["embedding"]),
}


class Fixture(BaseHTTPRequestHandler):
    def log_message(self, *_):
        pass

    def reply(self, body, status=200):
        data = json.dumps(body).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        with self.server.lock:
            if self.path == "/api/version":
                self.reply({"version": "0.99.0"})
            elif self.path == "/api/tags":
                self.reply({"models": [
                    {"name": tag, "size": MODELS[tag][0], "digest": "1" * 64}
                    for tag in sorted(self.server.installed)
                ]})
            elif self.path == "/fixture/state":
                self.reply({"pulls": self.server.pulls, "chat": self.server.chat, "installed": sorted(self.server.installed)})
            else:
                self.reply({"error": "unknown fixture route"}, 404)

    def do_POST(self):
        if self.headers.get("Transfer-Encoding", "").lower() == "chunked":
            parts = []
            while size := int(self.rfile.readline().strip(), 16):
                parts.append(self.rfile.read(size))
                self.rfile.read(2)
            self.rfile.readline()
            payload = b"".join(parts)
        else:
            payload = self.rfile.read(int(self.headers.get("Content-Length", "0")))
        body = json.loads(payload)
        if self.path == "/fixture/mode":
            with self.server.lock:
                self.server.mode = body["mode"]
            return self.reply({"ok": True})
        tag = body["model"]
        if self.path == "/api/show":
            with self.server.lock:
                if tag in self.server.installed:
                    return self.reply({"capabilities": MODELS[tag][1], "details": {"quantization_level": "fixture"}})
            return self.reply({"error": "model not installed"}, 404)
        if self.path == "/api/chat":
            with self.server.lock:
                self.server.chat.append({"model": tag, "temperature": body["options"]["temperature"]})
            self.begin_stream()
            return self.frame({"message": {"content": "Réponse du témoin."}, "done": True, "done_reason": "stop"})
        if self.path != "/api/pull" or tag not in MODELS:
            return self.reply({"error": "unknown fixture model or route"}, 404)
        with self.server.lock:
            self.server.pulls.append(tag)
            mode = self.server.mode
        self.begin_stream()
        try:
            self.frame({"status": "pulling manifest"})
            time.sleep(0.35)
            self.frame({"status": "pulling fixture", "total": 100_000_000, "completed": 50_000_000})
            if mode == "cancel":
                time.sleep(4)
                return self.frame({"error": "unfinished fixture transfer"})
            time.sleep(0.4)
            if mode == "error":
                return self.frame({"error": "no space left on device"})
            if mode == "incomplete":
                return
            with self.server.lock:
                self.server.installed.add(tag)
            self.frame({"status": "success"})
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
            pass

    def begin_stream(self):
        self.send_response(200)
        self.send_header("Content-Type", "application/x-ndjson")
        self.end_headers()

    def frame(self, body):
        self.wfile.write((json.dumps(body) + "\n").encode())
        self.wfile.flush()


with ThreadingHTTPServer(("127.0.0.1", int(sys.argv[1])), Fixture) as server:
    server.installed = set()
    server.pulls = []
    server.chat = []
    server.mode = "success"
    server.lock = threading.Lock()
    server.serve_forever()
