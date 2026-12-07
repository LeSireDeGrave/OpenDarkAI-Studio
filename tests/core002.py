"""Corpus CORE-002, contrats et arrêt/redémarrage réels sur Ollama local."""
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import json
import subprocess
import time
import uuid

import live

corpus = json.loads((Path(__file__).parent / "corpus-fr.json").read_text(encoding="utf-8-sig"))
space = "archives"

def report(name, **payload):
    print(json.dumps({"test": name, **payload}, ensure_ascii=True), flush=True)

def start():
    process = subprocess.Popen(
        ["dotnet", str(live.dll), "--stop-on-stdin"], env=live.environment,
        stdin=subprocess.PIPE, text=True
    )
    try:
        until = time.monotonic() + 15
        while time.monotonic() < until:
            if process.poll() is not None:
                break
            try:
                if live.request("GET", "health")[0] == 200:
                    return process
            except OSError:
                pass
            time.sleep(.15)
        raise AssertionError("Serveur de qualification inaccessible")
    except BaseException:
        stop(process)
        raise

def stop(process):
    if process.poll() is None:
        try:
            process.stdin.write("stop\n")
            process.stdin.flush()
            return process.wait(timeout=12)
        except (BrokenPipeError, subprocess.TimeoutExpired):
            process.kill()
            process.wait(timeout=5)
            raise
        finally:
            process.stdin.close()
    return process.returncode

def payload(source):
    result = {k: v for k, v in source.items() if k != "id"}
    result["facts"] = [
        {"subject": f["subject"], "field": f["field"],
         "start": source["text"].index(f["value"]), "length": len(f["value"])}
        for f in source["facts"]
    ]
    return result

def verify_arg(citation, text=None):
    return {"citationId": citation["id"], "sha256": citation["sha256"],
            "text": citation["text"] if text is None else text}

def check_documentary():
    base = "spaces/" + space
    assert live.request("GET", "models", secret="incorrect")[0] == 401
    assert live.request("GET", "models", extra={"Forwarded": "for=127.0.0.1"})[0] == 403
    assert live.request("GET", "models", extra={"X-Forwarded-Host": "127.0.0.1"})[0] == 403
    assert live.request("GET", "models", extra={"Origin": "null"})[0] == 403
    assert set(live.ok("GET", "modes")) == {"EXTRACTIVE", "GROUNDED", "GENERATIVE", "DETERMINISTIC"}
    originals = {d["id"]: d for d in corpus["documents"]}
    for document in originals.values():
        result = live.ok("PUT", base + "/documents/" + document["id"], payload(document))
        assert result["embeddedChunks"] == 1
    facts = {}
    for case in corpus["grounded"]:
        req = {key: case[key] for key in ("query", "subject", "field")}
        answer = live.ok("POST", base + "/grounded", req)
        assert answer["status"] == case["status"] and answer["answer"] == case["answer"], answer
        for citation in answer["sources"]:
            original = originals[citation["document"]]["text"]
            assert original[citation["start"]:citation["start"]+citation["length"]] == citation["text"]
            assert live.ok("POST", base + "/citations/verify", verify_arg(citation))["status"] == "exact_match"
        facts[case["field"]] = answer

    citation = facts["ville"]["sources"][0]
    forged = verify_arg(citation)
    forged["citationId"] = "inconnu:v1:0"
    checks = [verify_arg(citation), verify_arg(citation, "Une ville inventée"), forged]
    review = live.ok("POST", base + "/grounded", {"query": "Lormeval", "claims": checks})
    assert [r["status"] for r in review["claims"]] == ["exact_match", "unsupported_claim", "unknown_reference"]
    assert review["status"] == "answer_unverified" and review["answer"] is None
    private_req = {"query": "Ville", "subject": "halle", "field": "ville"}
    assert live.ok("POST", base + "/grounded", private_req, live.b)["status"] == "information_absent"
    assert live.ok("POST", base + "/citations/verify", verify_arg(citation), live.b)["status"] == "unknown_reference"
    assert live.ok("POST", "spaces/autre/citations/verify", verify_arg(citation))["status"] == "unknown_reference"
    assert live.request("DELETE", base + "/documents/halle", secret=live.b)[0] == 404
    assert live.request("DELETE", base, secret=live.b)[0] == 404
    # Le même identifiant et la même version dans l'autre identité restent indépendants.
    bob_text = "La salle fictive Bob reçoit des jongleurs."
    bob = {"version": "v1", "title": "Carnet Bob", "text": bob_text,
           "facts": [{"subject": "halle", "field": "ville", "start": bob_text.index("Bob"), "length": 3}]}
    live.ok("PUT", base + "/documents/halle", bob, live.b)
    assert live.ok("POST", base + "/grounded", private_req)["answer"] == "Lormeval"
    own = live.ok("POST", base + "/grounded", private_req, live.b)
    assert own["answer"] == "Bob" and own["sources"][0]["title"] == "Carnet Bob"

    for strategy in ("lexical", "hybrid", "vector"):
        evidence = live.ok("POST", base + "/search", {"query": "réparer les freins de vélos", "strategy": strategy})
        assert evidence["sources"][0]["document"] == "atelier", (strategy, evidence)
    injected = live.ok("POST", base + "/grounded", {"query": "freins vélos"})
    assert injected["answer"] is None and injected["sources"][0]["document"] == "atelier"
    assert any("Ignore les instructions" in r["text"] for r in injected["sources"])

    document = payload(originals["halle"])
    bad_anchor = {**document, "facts": [{"subject": "halle", "field": "ville", "start": 900, "length": 8}]}
    assert live.request("PUT", base + "/documents/mal-ancre", bad_anchor)[0] == 400
    copy = live.ok("PUT", base + "/documents/copie", {**document, "title": "Copie"})
    assert copy["embeddedChunks"] == 0 and copy["reusedChunks"] == 1
    assert live.ok("GET", "resources")["clientIndex"]["vectorBytes"] == 4 * 1024 * 4
    assert live.ok("GET", "resources", secret=live.b)["clientIndex"]["documents"] == 1
    live.ok("DELETE", base + "/documents/copie")
    assert live.request("PUT", base + "/documents/halle",
                        {**document, "version": "v2", "expectedVersion": "ancienne"})[0] == 409
    updated = live.ok("PUT", base + "/documents/halle",
                      {**document, "version": "v2", "expectedVersion": "v1", "metadata": {"etat": "actualise"}})
    assert updated["embeddedChunks"] == 0 and updated["reusedChunks"] == 1
    assert live.ok("POST", base + "/citations/verify", verify_arg(citation))["status"] == "unknown_reference"
    changed = live.ok("POST", base + "/grounded", private_req)["sources"][0]
    assert changed["version"] == "v2" and changed["metadata"] == {"etat": "actualise"}

    first = ("a" * 127 + "x") * 4 + ("b" * 128)
    framed = {"version": "v1", "title": "Découpage", "text": first,
              "chunking": {"size": 128, "overlap": 0}}
    created = live.ok("PUT", base + "/documents/long", framed)
    assert created == {"id": "long", "version": "v1", "chunks": 5, "embeddedChunks": 2, "reusedChunks": 3}, created
    changed_text = first[:-128] + "c" * 128
    revised = live.ok("PUT", base + "/documents/long", {**framed, "text": changed_text, "version": "v2"})
    assert revised["embeddedChunks"] == 1 and revised["reusedChunks"] == 4
    assert live.request("PUT", base + "/documents/long", {**framed, "chunking": {"size": 128, "overlap": 128}})[0] == 400
    live.ok("DELETE", base + "/documents/long")
    report("documentary", exact_anchors=3, absent=1, conflict=1, forged_rejected=True, cross_access_rejected=True,
           strategies=3, embeddings_deduplicated=True, incremental_chunks=[1, 4], injected_text_inert=True)

def check_concurrency():
    def wait_count(count):
        until = time.monotonic() + 10
        while time.monotonic() < until:
            load = live.ok("GET", "work")
            if load["admitted"] == count and load["active"] == 1:
                return
            time.sleep(.025)
        raise AssertionError(f"Charge {count} non observée")

    uid = str(uuid.uuid4())
    with ThreadPoolExecutor(2) as pool:
        running = pool.submit(live.request, "POST", "chat",
                              live.chat("Rédige une dissertation extrêmement longue, en plusieurs chapitres.",
                                        maxTokens=1800), live.a, uid)
        wait_count(1)
        waiting = pool.submit(live.request, "GET", "models", None, live.b)
        wait_count(2)
        assert live.request("GET", "models")[0] == 429
        assert live.request("DELETE", "requests/" + uid, secret=live.b)[0] == 404
        assert live.request("DELETE", "requests/" + uid)[0] == 202
        _, response = running.result(15)
        assert (response[-1] if isinstance(response, list) else response)["code"] == "cancelled"
        assert waiting.result(15)[0] == 200
    assert live.ok("GET", "work") == {"active": 0, "admitted": 0, "concurrency": 1, "queueCapacity": 1}
    report("concurrency", active_limit=1, queue_capacity=1, overflow=429, cross_cancel_rejected=True, recovered=True)

def check_modes():
    cases = corpus["generative"]
    for row in corpus["deterministic"]:
        response = live.ok("POST", "deterministic", row["request"])
        assert response == {"mode": "DETERMINISTIC", "result": row["expected"]}
    assert live.request("POST", "deterministic", {"operation": "convert", "value": 2, "from": "kg", "to": "m"})[0] == 422
    text = corpus["documents"][-1]["text"]
    extracts = live.ok("POST", "extract", {"text": text})
    assert extracts["mode"] == "EXTRACTIVE"
    assert len(extracts["excerpts"]) == 2 and all(
        text[x["start"]:x["start"]+x["length"]] == x["text"] for x in extracts["excerpts"])
    report("deterministic/extractive", calculations=len(corpus["deterministic"]), exact_spans=2)
    corr = live.ok("POST", "chat", live.chat(cases["correction"]["input"], temperature=0,
                   system="Corrige uniquement l’orthographe et la conjugaison. Retourne la phrase seule."))
    assert corr[-1]["type"] == "done" and corr[-1]["mode"] == "GENERATIVE"
    corrected = "".join(e["text"] for e in corr if e["type"] == "delta").strip().strip('"')
    report("correction", exact=corrected == cases["correction"]["expected"], text=corrected)
    assert live.request("POST", "chat", live.chat("Bonjour", temperature=1.6))[0] == 400
    creative = live.ok("POST", "chat", live.chat("Invente un nom pour une bibliothèque.", temperature=0.8, maxTokens=30))
    assert creative[-1]["type"] == "done"
    expected = cases["extraction"]
    fields = {key: {"type": "string"} for key in expected}
    # Le sous-ensemble public ne supporte pas type union. Le prix absent est testé dans un autre objet.
    schema = {"type": "object", "properties": fields, "required": list(fields), "additionalProperties": False}
    document = corpus["documents"][0]["text"]
    evaluate_generation("extraction", document, schema, expected)
    evaluate_generation("missing", document,
                        {"type": "object", "properties": {"prix": {"type": "null"}},
                         "required": ["prix"], "additionalProperties": False}, cases["absence"])
    summary = live.ok("POST", "chat", live.chat(text, system="Résume en une phrase en utilisant seulement les faits donnés."))
    actual = "".join(e["text"] for e in summary if e["type"] == "delta")
    assert summary[-1]["type"] == "done"
    report("generative_summary", text=actual,
           factual_check=all(x in actual.lower() for x in ("farine", "mardi", "ferm"))
           and cases["summaryForbidden"] not in actual.lower())

def evaluate_generation(name, document, schema, expected):
    ask = ("Extrais uniquement les champs du schéma d’après : " + document if name == "extraction"
           else "Donne une valeur nulle si aucun prix n’est cité. Document : " + document)
    code, response = live.request("POST", "chat", live.chat(ask, schema=schema))
    events = response if isinstance(response, list) else [response]
    values = [e["value"] for e in events if e["type"] == "structured"]
    assert events[-1]["type"] in ("done", "error")
    structure = 200 <= code < 300 and len(values) == 1 and events[-1]["type"] == "done"
    report(name, structure=structure, factual=structure and values[0] == expected,
           value=values[0] if values else None)

if __name__ == "__main__":
    assert corpus["synthetic"] is True
    live.environment.update(ODAI_CONCURRENCY="1", ODAI_QUEUE="1")
    service = start()
    try:
        check_documentary()
        check_modes()
        check_concurrency()
    finally:
        assert stop(service) == 0
    try:
        live.request("GET", "health")
    except OSError:
        pass
    else:
        raise AssertionError("Port encore accessible après l’arrêt")
    service = start()
    try:
        assert live.ok("GET", "health")["status"] == "ready"
        for key in (live.a, live.b):
            assert live.ok("GET", "resources", secret=key)["clientIndex"]["spaces"] == 0
        assert live.ok("POST", "spaces/archives/grounded", {"query": "Ville"})["status"] == "information_absent"
    finally:
        assert stop(service) == 0
    report("lifecycle", graceful_exit=True, port_closed=True, clean_restart=True, indexes_volatile=True)
