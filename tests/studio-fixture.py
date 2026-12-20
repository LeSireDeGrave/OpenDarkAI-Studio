"""Service loopback de qualification négative, sans fournisseur ni données réelles."""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import re
import time
import uuid

token = os.environ["ODAI_TOKEN"]
instance = str(uuid.uuid4())

class Fixture(BaseHTTPRequestHandler):
    def log_message(self, fmt, *args):
        pass

    def send(self, status, data, kind="application/json"):
        body = (json.dumps(data) if kind == "application/json" else data).encode()
        self.send_response(status)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        try:
            self.wfile.write(body)
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
            pass

    def authorized(self):
        if self.headers.get("Authorization") == "Bearer " + token:
            return True
        self.send(401, {"code": "unauthorized"})
        return False

    def do_GET(self):
        if not self.authorized():
            return
        if self.path == "/v1/instance":
            self.send(200, {"studioProtocol": 1, "instanceId": instance})
        elif self.path == "/v1/health":
            self.send(200, {"version": "fixture-local"})
        elif self.path == "/v1/models":
            profile = os.environ.get("ODAI_STUDIO_QUALIFICATION")
            empty = profile and (Path(profile) / "empty-models").exists()
            self.send(200, [] if empty else [{"name": "qwen3.5:9b"}, {"name": "qwen2.5:1.5b"}, {"name": "qwen3-embedding:0.6b"}])
        elif self.path.startswith("/v1/model-capabilities?model="):
            if "embedding" in self.path:
                self.send(200, {"capabilities": ["embedding"], "canDisableThinking": True})
            elif "qwen2.5" in self.path:
                self.send(200, {"capabilities": ["completion"], "canDisableThinking": True})
            else:
                self.send(200, {"capabilities": ["completion", "thinking"], "canDisableThinking": True})
        else:
            self.send(404, {"code": "missing"})

    def do_POST(self):
        if not self.authorized():
            return
        if self.headers.get("Transfer-Encoding", "").lower() == "chunked":
            parts = []
            while size := int(self.rfile.readline().strip(), 16):
                parts.append(self.rfile.read(size))
                self.rfile.read(2)
            self.rfile.readline()
            payload = b"".join(parts)
        else:
            payload = self.rfile.read(int(self.headers["Content-Length"]))
        body = json.loads(payload)
        if self.path == "/v1/extract":
            source = body["text"]
            match = re.search(r"\S.*?(?:\.(?=\s|$)|$)", source)
            self.send(200, {"excerpts": [{
                "start": len(source[:match.start()].encode("utf-16-le")) // 2,
                "length": len(match.group().encode("utf-16-le")) // 2,
                "text": match.group(),
            }] if match else []})
            return
        if self.path == "/v1/local-ai/probe":
            models = [
                {"model": {"name": name, "digest": "fixture-" + name, "size": 1},
                 "options": {"capabilities": capabilities, "canDisableThinking": True, "capabilitiesKnown": True},
                 "localVerified": True, "context": 4096}
                for name, capabilities in (
                    ("qwen3.5:9b", ["completion", "thinking"]),
                    ("qwen2.5:1.5b", ["completion"]),
                    ("qwen3-embedding:0.6b", ["embedding"]),
                )
            ] if body.get("inventory", True) else []
            self.send(200, {"provider": body["provider"], "version": "fixture-local", "models": models, "residents": []})
            return
        text = body["messages"][-1]["content"]
        if "schema" in body:
            if "Erreur de synthèse" in text:
                self.send(429, {"code": "queue_full"})
                return
            if "Annulation synthèse" in text:
                time.sleep(6)
            if "Synthèse incohérente" in text:
                draft = "La médiathèque de Valmont a accueilli 88 000 visiteurs."
            elif "Relecture syntaxique" in text:
                retry = "un verbe conjugué" in body["system"] and "persistante" not in text
                condition = "Si une pièce manque" if retry else "Si une pièce manquante"
                draft = (f"{condition}, le dossier ne sera examiné que si l'association la fournit "
                         "dans un délai de 10 jours. En 2027, le dossier est remis au guichet.")
            elif "48 000 visiteurs" in text and "420 000 €" in text and "2027" in text:
                draft = ("La médiathèque de Valmont a reçu 48 000 visiteurs (+20 %), avec un budget de 420 000 €. "
                         "Six salariés et huit bénévoles assurent le fonctionnement. "
                         "Les projets prévus pour 2027 restent conditionnés à l’obtention d’une subvention.")
            else:
                draft = text
            frames = [
                {"type": "structured", "value": {"summary": draft}},
                {"type": "done", "reason": "stop"},
            ]
            self.send(200, "".join(json.dumps(f) + "\n" for f in frames), "application/x-ndjson")
            return
        errors = {
            "Saturation fictive": (429, "queue_full"),
            "Délai fictif": (504, "timeout"),
            "Ollama fictif indisponible": (503, "provider_unavailable"),
        }
        if body["model"] == "qwen2.5:1.5b":
            self.send(404, {"code": "model_missing"})
        elif text in errors:
            status, code = errors[text]
            self.send(status, {"code": code})
        elif text == "Flux fictif":
            first = b'{"type":"delta","text":"Premier fragment."}\n'
            last = b'{"type":"delta","text":" Dernier fragment."}\n{"type":"done","reason":"stop"}\n'
            time.sleep(1)
            self.send_response(200)
            self.send_header("Content-Type", "application/x-ndjson")
            self.send_header("Content-Length", str(len(first) + len(last)))
            self.end_headers()
            try:
                self.wfile.write(first)
                self.wfile.flush()
                time.sleep(3)
                self.wfile.write(last)
            except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
                pass
        elif text == "Réponse vide fictive":
            self.send(200, '{"type":"done","reason":"stop"}\n', "application/x-ndjson")
        elif text.startswith("Préparez les points à vérifier pour la réunion fictive du projet Atlas."):
            reply = "# Projet Atlas\n\nLa réunion est prévue le **12 décembre** à 14 h 30.\n\n- Vérifier le budget.\n- Préparer les remarques.\n\n```text\nbudget = 2500\n```"
            frames = [{"type": "delta", "text": reply}, {"type": "done", "reason": "stop"}]
            self.send(200, "".join(json.dumps(f) + "\n" for f in frames), "application/x-ndjson")
        elif text.startswith("Texte long fictif"):
            reply = ("Paragraphe de réponse fictive.\n\n" * 50) + "Dernière ligne de réponse."
            frames = [{"type": "delta", "text": reply}, {"type": "done", "reason": "stop"}]
            self.send(200, "".join(json.dumps(f) + "\n" for f in frames), "application/x-ndjson")
        elif text == "Réponds uniquement : test local réussi.":
            frames = [
                {"type": "delta", "text": "Test local simulé."},
                {"type": "done", "reason": "stop", "metrics": {"loadMs": 12, "tokensPerSecond": 24}},
            ]
            self.send(200, "".join(json.dumps(f) + "\n" for f in frames), "application/x-ndjson")
        elif text == "Annulation fictive":
            time.sleep(4)
            self.send(200, '{"type":"done","reason":"stop"}\n', "application/x-ndjson")
        else:
            expected = "on" if text == "Thinking visible" else "off"
            if body["thinking"] != expected or body["context"] != 4096 or body["temperature"] != 0:
                self.send(400, {"code": "incorrect_settings"})
                return
            frames = [
                {"type": "thinking", "text": "Trace de réflexion fictive."},
                {"type": "delta", "text": "Réponse de qualification."},
                {"type": "done", "reason": "stop"},
            ]
            self.send(200, "".join(json.dumps(f) + "\n" for f in frames), "application/x-ndjson")

    def do_DELETE(self):
        if self.authorized():
            self.send(200, {"cancelled": True})

    def do_PUT(self):
        if self.authorized():
            self.send(200, {"indexed": True})

with ThreadingHTTPServer(("127.0.0.1", int(os.environ["ODAI_PORT"])), Fixture) as server:
    server.serve_forever()
