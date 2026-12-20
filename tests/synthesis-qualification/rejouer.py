"""Rejoue le corpus fictif 004 avec un modèle Ollama local déjà installé."""

import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
from urllib.error import URLError
from urllib.request import ProxyHandler, Request, build_opener
from uuid import uuid4
from xml.sax.saxutils import quoteattr


FILES = ("Summary.cs", "SummaryNuance.cs", "SummaryFidelity.cs", "SummaryGrammar.cs", "SummaryDates.cs", "SummaryMeasures.cs")
HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
CORPUS = HERE / "corpus-004.json"


def insert(text, before, replacement):
    if text.count(before) != 1:
        raise ValueError(f"Ancre Studio introuvable ou non unique : {before}")
    return text.replace(before, replacement)


def between(text, first, last):
    start = text.index(first)
    return text[start:text.index(last, start)]


def sha256(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def local_model(model):
    client = build_opener(ProxyHandler({}))
    try:
        with client.open("http://127.0.0.1:11434/api/tags", timeout=5) as response:
            inventory = json.load(response)["models"]
        installed = next((entry for entry in inventory if entry.get("name") == model and entry.get("size", 0) > 0), None)
        if installed is None:
            raise SystemExit(f"Modèle absent de l’inventaire Ollama local : {model}.")
        request = Request("http://127.0.0.1:11434/api/show", data=json.dumps({"model": model}).encode(),
                          headers={"Content-Type": "application/json"})
        with client.open(request, timeout=5) as response:
            if "completion" not in json.load(response).get("capabilities", []):
                raise SystemExit(f"Capacité conversationnelle non confirmée pour {model}.")
        with client.open("http://127.0.0.1:11434/api/version", timeout=5) as response:
            version = json.load(response)["version"]
    except (URLError, TimeoutError, ValueError, KeyError) as error:
        raise SystemExit(f"Ollama local indisponible ou inventaire illisible : {error}") from error
    return {"modelDigest": installed.get("digest"), "ollamaVersion": version}


def prepare(work):
    studio = ROOT / "Studio"
    summary = (studio / "StudioSummary.cs").read_text(encoding="utf-8-sig")
    record = between(summary, "    private sealed record SummaryResult", "    private static string SummaryLabel")
    extract = between(summary, "            var end = Summary.CompletePrefix", "            if (!useModel)")
    write = between(summary, "    private async Task<SummaryResult> WriteSummary", "    private sealed record SummaryOption")
    write = insert(write, "                    var input = string.Join",
                   "                    Audit.Portion(count + 1, original, focused);\n                    var input = string.Join")
    write = insert(write, "            ReportResponse();", "            Audit.Request(mismatch, system, input);")
    write = insert(write, "                var item = frame.RootElement;",
                   "                var item = frame.RootElement;\n                Audit.Frame(item);")
    write = insert(write, "SummaryFidelity.Review(draft, original, token, out reviewed, language: language)",
                   "Audit.Review(draft, original, token, out reviewed, language: language)")
    write = insert(write, "        reviewed = null;\n        return SummaryMismatch.Relations;",
                   "        reviewed = null;\n        Audit.MissingRequired();\n        return SummaryMismatch.Relations;")
    shell = (HERE / "Moteur.cs.in").read_text(encoding="utf-8")
    for label, code in (
        ("EXTRACTION", extract),
        ("PARAMETRES", between(summary, "    private const int SummaryPortionLimit", "    private enum SummaryMode")),
        ("RESULTAT", record.replace("private sealed record", "internal sealed record")),
        ("REDACTION", write),
    ):
        shell = insert(shell, f"/* {label} */", code)
    (work / "Moteur.cs").write_text(shell, encoding="utf-8")
    (work / "Hote.cs").write_bytes((HERE / "Hote.cs.in").read_bytes())
    items = "\n".join(f"    <Compile Include={quoteattr((studio / name).as_posix())} />" for name in FILES)
    project = f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
{items}
  </ItemGroup>
</Project>
"""
    path = work / "Qualification.csproj"
    path.write_text(project, encoding="utf-8")
    return path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", required=True, help="nom exact dans l’inventaire Ollama")
    parser.add_argument("--machine", required=True, choices=("MSI", "HP-OMEN"))
    parser.add_argument("--release", type=Path, default=ROOT / "Release")
    parser.add_argument("--output", type=Path, help="nouveau fichier JSONL")
    args = parser.parse_args()
    release = args.release.resolve()
    studio_dll, core_dll = (release / f"OpenDarkAI.{name}.dll" for name in ("Studio", "Core"))
    if not studio_dll.is_file() or not core_dll.is_file():
        parser.error("compiler la Release Windows contenant les DLL Studio et Core")
    cases = json.loads(CORPUS.read_text(encoding="utf-8"))
    if len(cases) != 10 or len({case["id"] for case in cases}) != 10:
        parser.error("le corpus 004 doit contenir dix cas distincts")
    measured = datetime.now(timezone.utc)
    label = re.sub(r"[^a-zA-Z0-9._-]", "-", args.model)
    output = (args.output or ROOT / ".qualification-synthese-resultats" /
              f"{args.machine}-{label}-{measured:%Y%m%dT%H%M%SZ}.jsonl").resolve()
    metadata = output.with_suffix(".meta.json")
    if output.suffix != ".jsonl" or output.exists() or metadata.exists():
        parser.error("choisir un nouveau fichier .jsonl pour conserver les résultats précédents")
    model = local_model(args.model)
    workspace = ROOT / ".qualification-synthese-benchmark"
    if workspace.resolve() != workspace:
        parser.error("le dossier des intermédiaires ne doit pas rediriger hors du dépôt")
    workspace.mkdir(exist_ok=True)
    output.parent.mkdir(parents=True, exist_ok=True)
    work = workspace / f"rejeu-{uuid4().hex}"
    work.mkdir()
    try:
        env = os.environ | {"TEMP": str(work), "TMP": str(work)}
        project = prepare(work)
        staged = work / "resultats.jsonl"
        run = subprocess.run(["dotnet", "run", "--project", str(project), "--", str(release), str(CORPUS),
                              args.model, args.machine, str(staged)], cwd=ROOT, env=env, check=False)
        if not staged.is_file():
            raise SystemExit(run.returncode or 1)
        rows = [json.loads(line) for line in staged.read_text(encoding="utf-8").splitlines()]
        expected = [case["id"] for case in cases]
        observed = [row["id"] for row in rows]
        if observed != expected[:len(observed)]:
            raise SystemExit("La trace ne correspond pas au corpus fourni.")
        failed = sorted({row["id"] for row in rows if not row["portions"] or any(
            not part["attempts"] or any(not attempt.get("candidate") or attempt.get("stopReason") != "stop"
                                        or attempt.get("error") for attempt in part["attempts"])
            for part in row["portions"])})
        complete = run.returncode == 0 and observed == expected and not failed
        with output.open("xb") as target:
            target.write(staged.read_bytes())
    finally:
        if work.resolve() == work:
            shutil.rmtree(work)
    with metadata.open("x", encoding="utf-8") as target:
        json.dump({"machine": args.machine, "model": args.model, "dateUtc": measured.isoformat(),
                   "context": 4096, "corpusSha256": sha256(CORPUS), "studioSha256": sha256(studio_dll),
                   "coreSha256": sha256(core_dll), "complete": complete, "cases": len(observed),
                   "failedModelCases": failed, "missingCases": expected[len(observed):],
                   "exitCode": run.returncode, **model}, target, ensure_ascii=False, indent=2)
        target.write("\n")
    print(output)
    print(metadata)
    if not complete:
        raise SystemExit("Recette incomplète. Les résultats disponibles et leurs limites ont été conservés.")


if __name__ == "__main__":
    main()
