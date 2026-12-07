"""Targeted Core checks with a loopback LM Studio witness and optional real Ollama."""
import argparse
import contextlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import secrets
import socket
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.request
import uuid


ROOT = Path(__file__).resolve().parents[1]
TOKEN = secrets.token_hex(32)
OTHER = secrets.token_hex(32)
LM_TOKEN = secrets.token_hex(32)
OPEN = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def port():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


class Witness(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    mode = "normal"
    posts = []

    def log_message(self, *_):
        pass

    def send_json(self, status, data):
        body = json.dumps(data).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        with contextlib.suppress(OSError):
            self.wfile.write(body)

    def do_GET(self):
        if self.mode == "slow":
            time.sleep(10)
        if self.mode == "forbidden":
            return self.send_json(403, {})
        if self.mode == "malformed":
            return self.send_json(200, {"ok": True})
        if self.mode == "redirect":
            self.send_response(302)
            self.send_header("Location", "http://192.0.2.1/v1")
            self.send_header("Content-Length", "0")
            self.end_headers()
            return
        if self.headers.get("Authorization") != "Bearer " + LM_TOKEN:
            return self.send_json(401, {})
        if self.mode == "fallback":
            if self.path == "/api/v1/models":
                return self.send_json(404, {})
            return self.send_json(200, {"object": "list", "data": [{"id": "unverified"}]})
        if self.path == "/api/v1/models":
            models = [{"key": name, "type": kind, "size_bytes": 100, "loaded_instances": [], **extra}
                      for name, kind, extra in [
                          ("mock-chat", "llm", {"max_context_length": 32768, "quantization": {"name": "Q4_TEST"},
                                               "loaded_instances": [{"id": "mock-chat", "config": {"context_length": 8192}}]}),
                          ("mock-vector", "embedding", {"max_context_length": 2048}), ("other-vector", "embedding", {}),
                          ("mock-decision", "decision", {}), ("mock-remote", "llm", {"remote": True})]]
            return self.send_json(200, {"models": models})
        return self.send_json(404, {})

    def posted_json(self):
        if self.headers.get("Transfer-Encoding") == "chunked":
            parts = []
            while size := int(self.rfile.readline().strip(), 16):
                parts.append(self.rfile.read(size))
                self.rfile.readline()
            self.rfile.readline()
            return json.loads(b"".join(parts))
        return json.loads(self.rfile.read(int(self.headers["Content-Length"])))

    def do_POST(self):
        body = self.posted_json()
        self.posts.append((self.path, body))
        if self.headers.get("Authorization") != "Bearer " + LM_TOKEN:
            return self.send_json(401, {})
        if self.path == "/v1/embeddings":
            return self.send_json(200, {"data": [{"index": n, "embedding": [1, 0, 0]}
                                                  for n in reversed(range(len(body["input"]))) ]})
        if self.path != "/v1/chat/completions":
            return self.send_json(404, {})
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.send_header("Connection", "close")
        self.end_headers()
        self.close_connection = True
        text = '{"value":"local"}' if "response_format" in body else "Réponse témoin."
        try:
            for content, reason in [(text[:6], None), (text[6:], None), ("", "stop")]:
                self.wfile.write(("data: " + json.dumps({"choices": [{"delta": {"content": content},
                                           "finish_reason": reason}]}) + "\n\n").encode())
                self.wfile.flush()
                if self.mode == "stream-delay":
                    time.sleep(3)
            self.wfile.write(b"data: [DONE]\n\n")
        except OSError:
            pass


class OllamaWitness(Witness):
    mode = "normal"

    def do_GET(self):
        if self.path == "/api/version":
            return self.send_json(200, {"version": "0.0.1"})
        if self.path == "/api/tags":
            return self.send_json(200, {"models": [{"name": "fixture:1", "digest": "fixture", "size": 1}]})
        if self.path == "/api/ps":
            return self.send_json(200, {"models": [
                {"name": "fixture:1", "size": 1, "size_vram": 0, "context_length": 4096}]})
        return self.send_json(404, {})

    def do_POST(self):
        self.posted_json()
        if self.path == "/api/show":
            return self.send_json(200, {"capabilities": ["completion", "thinking"],
                                        "details": {"quantization_level": "Q4_TEST"}})
        if self.path != "/api/chat":
            return self.send_json(404, {})
        if self.mode == "memory":
            return self.send_json(500, {"error": "model requires more system memory"})
        if self.mode == "slow":
            time.sleep(3)
        frames = [
            {"message": {"thinking": "reflection"}, "done": False},
            {"message": {"content": " "}, "done": False},
            {"message": {"content": "Fiction."}, "done": False},
            {"done": True, "load_duration": 500_000, "eval_count": 8, "eval_duration": 200_000_000},
        ]
        content = "".join(json.dumps(frame) + "\n" for frame in frames).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/x-ndjson")
        self.send_header("Content-Length", str(len(content)))
        self.send_header("Connection", "close")
        self.end_headers()
        self.close_connection = True
        with contextlib.suppress(OSError):
            self.wfile.write(content)


class FixtureServer(ThreadingHTTPServer):
    def handle_error(self, request, client_address):
        if not isinstance(sys.exception(), (ConnectionResetError, ConnectionAbortedError)):
            super().handle_error(request, client_address)


@contextlib.contextmanager
def running_witness(handler):
    with FixtureServer(("127.0.0.1", 0), handler) as server:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        try:
            yield server
        finally:
            server.shutdown()


def run(core, real, rust):
    with FixtureServer(("127.0.0.1", 0), Witness) as witness:
        threading.Thread(target=witness.serve_forever, daemon=True).start()
        target = {"provider": "lm-studio", "endpoint": f"http://localhost:{witness.server_port}/v1", "apiToken": LM_TOKEN}
        core_port = port()
        env = dict(os.environ, ODAI_PORT=str(core_port), ODAI_CLIENTS=json.dumps({"me": TOKEN, "other": OTHER}),
                   ODAI_TOKEN=TOKEN, ODAI_CONCURRENCY="2")
        process = subprocess.Popen(["dotnet", str(core), "--stop-on-stdin"], env=env, stdin=subprocess.PIPE)

        def request(path, body=None, *, auth=TOKEN, method=None, request_id=None):
            headers = {"Authorization": f"Bearer {auth}", "Content-Type": "application/json"}
            if request_id:
                headers["X-Request-Id"] = request_id
            query = urllib.request.Request(f"http://127.0.0.1:{core_port}/v1/{path}",
                data=None if body is None else json.dumps(body).encode(), headers=headers, method=method)
            return OPEN.open(query, timeout=100)

        def read(path, body=None, **options):
            with request(path, body, **options) as response:
                return json.load(response)

        def fault(path, body, code, **options):
            try:
                read(path, body, **options)
            except urllib.error.HTTPError as error:
                with error:
                    actual = json.load(error)["code"]
                    assert actual == code, (actual, code)
            else:
                raise AssertionError(f"Expected {code}")

        def wait():
            for _ in range(80):
                try:
                    read("instance")
                    return
                except urllib.error.URLError:
                    time.sleep(.1)
            raise RuntimeError("Core did not start")

        def events(body):
            with request("chat", body) as response:
                return [json.loads(line) for line in response]

        def cancel_chat(body, expected):
            ident = str(uuid.uuid4())
            with request("chat", body, request_id=ident) as live:
                assert json.loads(live.readline())["type"] == "delta"
                with request(f"requests/{ident}", method="DELETE") as cancelled:
                    assert cancelled.status == 202
                assert any(json.loads(line).get("code") == expected for line in live)

        try:
            wait()
            probe = "local-ai/probe"
            models = read(probe, target)["models"]
            assert {m["model"]["name"] for m in models} == {"mock-chat", "mock-vector", "other-vector", "mock-decision"}
            assert next(m for m in models if m["model"]["name"] == "mock-decision")["options"]["capabilities"] == []
            assert next(m for m in models if m["model"]["name"] == "mock-chat")["loadedContext"] == 8192
            vector = next(m for m in models if m["model"]["name"] == "mock-vector")
            assert vector["context"] == 2048 and "loadedContext" not in vector
            assert not Witness.posts
            fault(probe, {**target, "apiToken": None}, "provider_authentication")
            fault(probe, {**target, "endpoint": "http://192.0.2.1/v1"}, "invalid_local_address")
            fault(probe, {**target, "endpoint": f"http://127.0.0.1:{port()}/v1"}, "provider_refused")
            for mode, code in [("forbidden", "provider_authentication"), ("malformed", "unexpected_provider"),
                               ("redirect", "unexpected_provider"), ("slow", "timeout")]:
                Witness.mode = mode
                fault(probe, target, code)
            Witness.mode = "fallback"
            assert not read(probe, target)["models"][0]["localVerified"]
            chat = {**target, "model": "mock-chat", "messages": [{"role": "user", "content": "Texte fictif."}]}
            fault("chat", {**chat, "model": "unverified"}, "capability_unknown")
            Witness.mode = "normal"
            fault("chat", {**chat, "model": "mock-decision"}, "model_capability")
            fault("chat", {**chat, "thinking": "on"}, "thinking_unsupported")
            frames = events(chat)
            assert [e["type"] for e in frames] == ["delta", "delta", "done"] and frames[-1]["provider"] == "lm-studio"
            assert all(value is None for value in (frames[-1]["metrics"] or {}).values())
            schema = {"type": "object", "properties": {"value": {"type": "string"}},
                      "required": ["value"], "additionalProperties": False}
            assert events({**chat, "schema": schema})[0]["value"] == {"value": "local"}
            assert read("embeddings", {**target, "model": "mock-vector", "input": ["un", "deux"]})["vectors"] == [[1, 0, 0]] * 2
            Witness.mode = "stream-delay"
            cancel_chat(chat, "cancelled")
            Witness.mode = "normal"
            assert events(chat)[-1]["type"] == "done"
            doc = "spaces/lot/documents/fiction"
            search = "spaces/lot/search"
            embedding = {**target, "model": "mock-vector"}
            replacement = {**target, "model": "other-vector"}
            data = {"title": "Moulin fictif", "text": "Le moulin fictif des Aulnes produit de la farine.", "version": "v1"}
            assert read(doc, {**data, **embedding}, method="PUT")["chunks"] == 1
            assert read(search, {"query": "farine", **embedding})["sources"][0]["version"] == "v1"
            fault(search, {"query": "farine", **replacement}, "reindex_required")
            fault(doc, {**data, **replacement, "version": "v2"}, "reindex_required", method="PUT")
            read(doc, {**data, **replacement, "version": "v2", "expectedVersion": "v1", "reindex": True}, method="PUT")
            assert read(search, {"query": "farine", **replacement})["sources"][0]["version"] == "v2"
            assert not read(search, {"query": "farine", **replacement}, auth=OTHER)["sources"]
            print("LM Studio witness: probe states, no generation during probe, streaming, JSON, cancel, embeddings, reindex and owner isolation OK")
            with running_witness(OllamaWitness) as ollama:
                local = {"provider": "ollama-local", "endpoint": f"http://127.0.0.1:{ollama.server_port}/"}
                assert "residents" not in read(probe, local)
                info = read(probe, {**local, "includeResidents": True})
                assert info["models"][0]["options"]["quantization"] == "Q4_TEST"
                assert info["residents"][0]["context"] == 4096
                test = {**local, "model": "fixture:1", "messages": chat["messages"], "thinking": "on", "maxTokens": 128}
                observed_frames = events(test)
                assert [e["type"] for e in observed_frames] == ["thinking", "delta", "delta", "done"]
                assert observed_frames[-1]["metrics"]["loadMs"] == .5
                assert observed_frames[-1]["metrics"]["tokensPerSecond"] == 40
                OllamaWitness.mode = "memory"
                fault("chat", test, "provider_memory")
                OllamaWitness.mode = "slow"
                fault("chat", {**test, "timeoutMs": 1000}, "timeout")
            print("Ollama witness: optional resident context, quantization, separate thinking, counters, memory error and timeout OK")
            if real:
                observed = read(probe, {})
                available = {m["model"]["name"] for m in observed["models"]}
                assert {"qwen3.5:9b", "qwen3-embedding:0.6b"} <= available
                actual_chat = {"model": "qwen3.5:9b", "messages": [{"role": "user",
                    "content": "Réponds seulement bonjour."}], "maxTokens": 64, "timeoutMs": 90000}
                frames = events(actual_chat)
                assert frames[-1]["provider"] == "ollama-local" and any(e["type"] == "delta" for e in frames)
                structured = events({**actual_chat, "schema": schema, "messages":
                    [{"role": "user", "content": "Retourne un objet. La valeur de value est bonjour."}]})
                assert structured[0]["value"]["value"]
                cancel_chat({**actual_chat, "maxTokens": 512, "messages": [
                    {"role": "user", "content": "Énumère 150 animaux, un par ligne."}]}, "cancelled")
                assert read("embeddings", {"input": ["Bibliothèque fictive."]})["vectors"][0]
                read("spaces/ollama/documents/d1", data, method="PUT")
                assert read("spaces/ollama/search", {"query": "farine"})["sources"]
                Witness.mode = "stream-delay"
                with request("chat", chat) as inflight:
                    assert json.loads(inflight.readline())["type"] == "delta"
                    assert not read("spaces/ollama/search", {"query": "farine"}, auth=OTHER)["sources"]
                    assert read("embeddings", {"input": ["Texte de la requête suivante."]})["vectors"]
                    assert [json.loads(line) for line in inflight][-1]["provider"] == "lm-studio"
                Witness.mode = "normal"
                assert all(LM_TOKEN not in json.dumps(body) for _, body in Witness.posts)
                print("Ollama", observed["version"], ":", ", ".join(sorted(available)), "| streaming, JSON, cancel and mixed provider routing OK")
                commands = [["dotnet", str(core), "demo", "models"]]
                if rust:
                    commands.append([str(rust), "models"])
                for command in commands:
                    subprocess.run(command, env=env, check=True, stdout=subprocess.DEVNULL)
                print("Client contracts:", "C# and Rust OK" if rust else "C# OK")
        finally:
            if process.poll() is None:
                process.communicate(b"stop\n", timeout=15)
            witness.shutdown()


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ollama", action="store_true")
    parser.add_argument("--studio-cancel", action="store_true")
    parser.add_argument("--core", type=Path, default=ROOT / "Release/OpenDarkAI.Core.dll")
    parser.add_argument("--rust", type=Path)
    args = parser.parse_args()
    if args.studio_cancel:
        with running_witness(OllamaWitness) as witness:
            OllamaWitness.mode = "slow"
            subprocess.run(["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
                            str(ROOT / "tests/studio-local-ai.ps1"), "-PcAdviceCancelPort", str(witness.server_port)],
                           cwd=ROOT, check=True)
    else:
        run(args.core.resolve(), args.ollama, args.rust.resolve() if args.rust else None)
