"""Contrôles structurels et cible exacte. La fidélité sémantique se relit séparément."""
import json
from pathlib import Path
import sys

root = Path(__file__).resolve().parents[1]
corpus = json.loads((root / "tests" / "correction-fr.json").read_text(encoding="utf-8-sig"))
for stage in sys.argv[1:] or ("avant", "apres", "final"):
    path = root / ".qualification" / (stage + ".jsonl")
    rows = [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines()]
    for case in corpus:
        matched = [r for r in rows if r["ui"]["messages"][-1]["content"] == case["text"]]
        assert len(matched) == 1, (stage, case["id"], "attendu une seule réponse")
        row = matched[0]
        ui = row["ui"]
        body = row["ollama_request"]
        assert ui["messages"] == [{"role": "user", "content": case["text"]}]
        assert ui["model"] == body["model"] == "qwen3.5:9b"
        assert body["think"] is False
        assert body["options"] == {"num_ctx": 4096, "num_predict": 512, "temperature": 0}
        assert body["messages"][-1] == ui["messages"][-1]
        answer = row["core"][0]
        exact = (answer == case["expected"] if "expected" in case else
                 answer.strip().rstrip(".").casefold() in case["acceptable"] if "acceptable" in case else None)
        print(json.dumps({"stage": stage, "case": case["id"], "exact": exact,
                          "same_as_direct": row["core"] == row["direct"], "result": answer},
                         ensure_ascii=True))
    for row in rows:
        ui = row["ui"]
        if ui["thinking"] == "on":
            print(json.dumps({"stage": stage, "thinking": True, "core_reflections": row["core"][1],
                              "direct_reflections": row["direct"][1], "core_final": row["core"][0],
                              "direct_final": row["direct"][0], "reason": row["core"][2]}, ensure_ascii=True))
