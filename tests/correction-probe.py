"""Sonde de recette : Studio -> relais local -> Core réel, puis rejeu Ollama local."""
from http.client import HTTPConnection
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import secrets
import socket
import subprocess
import sys
import time

root = Path(__file__).resolve().parents[1]
stage = sys.argv[1]
port = int(os.environ["ODAI_PORT"])
token = os.environ["ODAI_TOKEN"]
out = root / ".qualification" / (stage + ".jsonl")
global_system = (
    "Langue de réponse : {language}. N’invente ni fait ni source. "
    "Pour une transformation de texte, conserve le sens et ne déduis aucun fait absent du texte."
)
with socket.socket() as reservation:
    reservation.bind(("127.0.0.1", 0))
    core_port = reservation.getsockname()[1]
env = dict(os.environ, ODAI_PORT=str(core_port), ODAI_CLIENTS=json.dumps({"studio-test": token}))

def request(port_number, path, body=None, headers=None, method=None):
    connection = HTTPConnection("127.0.0.1", port_number, timeout=100)
    connection.request(method or ("POST" if body is not None else "GET"), path, body, headers or {})
    return connection, connection.getresponse()

def parse_frames(lines, direct=False):
    parsed = [json.loads(line) for line in lines if line.strip()]
    if direct:
        return ("".join(e.get("message", {}).get("content", "") for e in parsed),
                sum(bool(e.get("message", {}).get("thinking")) for e in parsed),
                next((e.get("done_reason") for e in parsed if e.get("done")), None))
    return ("".join(e["text"] for e in parsed if e.get("type") == "delta"),
            sum(e.get("type") == "thinking" for e in parsed),
            next((e.get("reason") for e in parsed if e.get("type") == "done"), None))

class Proxy(BaseHTTPRequestHandler):
    def log_message(self, fmt, *args):
        pass

    def payload(self):
        if self.headers.get("Transfer-Encoding", "").lower() == "chunked":
            parts = []
            while size := int(self.rfile.readline().strip(), 16):
                parts.append(self.rfile.read(size))
                self.rfile.read(2)
            self.rfile.readline()
            return b"".join(parts)
        return self.rfile.read(int(self.headers.get("Content-Length", "0")))

    def serve(self):
        if self.headers.get("Authorization") != "Bearer " + token:
            self.send_error(401)
            return
        body = self.payload() if self.command == "POST" else None
        if self.path == "/v1/chat" and body is not None:
            with (out.parent / (stage + "-requests.jsonl")).open("a", encoding="utf-8") as file:
                print(json.dumps({"input": json.loads(body)["messages"][-1]["content"]}, ensure_ascii=False), file=file)
        headers = {"Authorization": "Bearer " + token, "Content-Type": "application/json"}
        if self.headers.get("X-Request-Id"):
            headers["X-Request-Id"] = self.headers["X-Request-Id"]
        conn, resp = request(core_port, self.path, body, headers, self.command)
        try:
            self.send_response(resp.status)
            ctype = resp.getheader("Content-Type", "application/json")
            self.send_header("Content-Type", ctype)
            self.end_headers()
            if "ndjson" not in ctype:
                self.wfile.write(resp.read())
                return
            lines = []
            for line in resp:
                lines.append(line)
                frame = json.loads(line)
                if frame["type"] == "done" and self.path == "/v1/chat":
                    self.compare(json.loads(body), lines, frame)
                # Coupe volontairement les écritures indépendamment des trames NDJSON.
                cut = len(line) // 2
                self.wfile.write(line[:cut])
                self.wfile.flush()
                self.wfile.write(line[cut:])
                self.wfile.flush()
        except (BrokenPipeError, ConnectionResetError):
            return
        finally:
            conn.close()

    def compare(self, ui, lines, done):
        thinking = ui.get("thinking", "off")
        temp = ui.get("temperature", 0)
        context = ui.get("context", 4096)
        model = ui["model"]
        messages = [{"role": "system", "content": global_system.format(language=ui.get("language", "fr"))
                    + "\n" + (ui.get("system") or "")}, *ui["messages"]]
        provider = {"model": model, "messages": messages, "stream": True, "think": thinking != "off",
                    "keep_alive": "2m", "options": {"num_ctx": context, "num_predict": ui.get("maxTokens", 512),
                    "temperature": temp}}
        ollama, response = request(11434, "/api/chat", json.dumps(provider, ensure_ascii=False).encode(),
                                   {"Content-Type": "application/json"})
        try:
            direct = parse_frames(response, True)
        finally:
            ollama.close()
        core = parse_frames(lines)
        assert done["model"] == model
        with out.open("a", encoding="utf-8") as file:
            print(json.dumps({"ui": ui, "ollama_request": provider, "core": core, "direct": direct},
                             ensure_ascii=False), file=file)

    do_GET = do_POST = do_DELETE = serve

core = subprocess.Popen([str(root/"Release"/"OpenDarkAI.Core.exe"), "--stop-on-stdin"],
                        env=env, stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, text=True)
try:
    with ThreadingHTTPServer(("127.0.0.1", port), Proxy) as server:
        server.timeout = .3
        while core.poll() is None and not (root/".qualification"/(stage+".stop")).exists():
            server.handle_request()
finally:
    if core.poll() is None:
        core.stdin.write("stop\n")
        core.stdin.flush()
        core.wait(timeout=10)
