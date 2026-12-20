"""Local Ollama benchmark. Uses installed models only and records raw measured values."""

import argparse
import ctypes
import json
import os
import statistics
import subprocess
import threading
import time
import urllib.request
from pathlib import Path


PROMPT = (
    "Write a complete minimal C++17 program that prints Hello, World!, then explain "
    "the include, main function, and output statement. Include a compilation command. "
    "Keep the explanation precise and give the code in a fenced block."
)
LONG_HISTORY = [
    message
    for i in range(10)
    for message in (
        {"role": "user", "content": f"Iteration {i + 1}: use portable C++17, UTF-8 source, no external libraries. "
         "Keep the existing console interface and explicitly report compiler errors."},
        {"role": "assistant", "content": "Agreed. The program remains a portable console application. "
         "The compiler command uses the selected language standard. The input and outputs are synthetic."},
    )
]


def memory():
    if os.name != "nt":
        return None

    class Memory(ctypes.Structure):
        _fields_ = [
            ("length", ctypes.c_uint32), ("load", ctypes.c_uint32),
            *[(name, ctypes.c_uint64) for name in
              ("total", "available", "page", "page_free", "virtual", "virtual_free", "extended")],
        ]

    state = Memory()
    state.length = ctypes.sizeof(state)
    if ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(state)):
        return {"total_bytes": state.total, "available_bytes": state.available}
    return None


def gpu():
    try:
        result = subprocess.run(
            ["nvidia-smi", "--query-gpu=index,name,driver_version,memory.total,memory.used,memory.free,utilization.gpu",
             "--format=csv,noheader,nounits"],
            capture_output=True, text=True, timeout=4, check=True,
            creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0,
        )
        return [
            dict(index=int(v[0]), name=v[1], driver=v[2], total_mib=int(v[3]),
                 used_mib=int(v[4]), free_mib=int(v[5]), utilization_percent=int(v[6]))
            for line in result.stdout.splitlines()
            if len(v := [x.strip() for x in line.split(",")]) == 7
        ]
    except (OSError, ValueError, subprocess.SubprocessError):
        return None


class Client:
    def __init__(self, base):
        self.base = base.rstrip("/")
        self.opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))

    def request(self, path, body=None, timeout=300):
        data = json.dumps(body).encode("utf-8") if body is not None else None
        return self.opener.open(
            urllib.request.Request(self.base + path, data=data,
                                   headers={"Content-Type": "application/json"}), timeout=timeout
        )

    def get(self, path):
        with self.request(path) as response:
            return json.load(response)

    def post(self, path, body):
        with self.request(path, body) as response:
            return json.load(response)


def run(client, model, phase, case, repetition, context, output, keep_alive):
    samples = []
    stop = threading.Event()

    def sample():
        while not stop.is_set():
            samples.append({"elapsed_s": time.monotonic() - started, "ram": memory(), "gpu": gpu()})
            stop.wait(0.35)

    resident_before = client.get("/api/ps")
    started = time.monotonic()
    thread = threading.Thread(target=sample, daemon=True)
    thread.start()
    messages = [{"role": "system", "content": "You are a precise programming assistant. Answer in English."}]
    if case == "long":
        messages.extend(LONG_HISTORY)
    messages.append({"role": "user", "content": PROMPT})
    first = None
    done = None
    characters = 0
    try:
        with client.request("/api/chat", {
            "model": model, "messages": messages, "stream": True, "think": False,
            "keep_alive": keep_alive, "options": {"num_ctx": context, "num_predict": output, "temperature": 0}
        }) as response:
            for line in response:
                frame = json.loads(line)
                text = frame.get("message", {}).get("content", "")
                if text:
                    if first is None:
                        first = time.monotonic() - started
                    characters += len(text)
                if frame.get("done"):
                    done = frame
                    break
    finally:
        ended = time.monotonic()
        stop.set()
        thread.join(timeout=5)
    if done is None:
        raise RuntimeError("No final Ollama frame")
    gpu_samples = [g for s in samples for g in (s.get("gpu") or [])]
    rams = [s["ram"]["available_bytes"] for s in samples if s.get("ram")]
    eval_duration = done.get("eval_duration")
    try:
        ps = subprocess.run(["ollama", "ps"], capture_output=True, text=True, timeout=5,
                            creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0).stdout
    except (OSError, subprocess.SubprocessError):
        ps = None
    report = {
        "phase": phase, "model": model, "case": case, "repetition": repetition,
        "context": context, "max_output": output, "temperature": 0, "keep_alive": keep_alive,
        "first_content_s": first, "wall_s": ended - started, "characters": characters,
        "done_reason": done.get("done_reason"),
        **{key: done.get(key) for key in ("total_duration", "load_duration", "prompt_eval_count",
            "prompt_eval_duration", "eval_count", "eval_duration")},
        "tokens_s": done["eval_count"] / (eval_duration / 1e9) if eval_duration and done.get("eval_count") else None,
        "resident_before": resident_before, "resident_after": client.get("/api/ps"), "ollama_ps": ps,
        "gpu_samples": len(gpu_samples),
        "gpu_peak_used_mib": max((g["used_mib"] for g in gpu_samples), default=None),
        "gpu_mean_utilization_percent": statistics.mean(g["utilization_percent"] for g in gpu_samples) if gpu_samples else None,
        "min_available_ram_bytes": min(rams, default=None),
    }
    print(json.dumps({key: report[key] for key in ("phase", "model", "case", "repetition",
        "first_content_s", "wall_s", "load_duration", "prompt_eval_duration", "eval_count", "tokens_s",
        "gpu_peak_used_mib", "gpu_mean_utilization_percent", "done_reason")}), flush=True)
    return report


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--phase", choices=("before", "after"), required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--endpoint", default="http://127.0.0.1:11434")
    parser.add_argument("--models", nargs="+", default=["qwen2.5:1.5b", "qwen3.5:9b"])
    parser.add_argument("--context", type=int, default=4096)
    parser.add_argument("--output", type=int, default=512)
    parser.add_argument("--cases", nargs="+", choices=("cold", "warm", "long"), default=["cold", "warm", "long"])
    args = parser.parse_args()
    if not args.endpoint.startswith(("http://127.0.0.1:", "http://localhost:")):
        raise ValueError("Local endpoint required")
    client = Client(args.endpoint)
    installed = {m["name"] for m in client.get("/api/tags")["models"]}
    if not all(model in installed for model in args.models):
        raise ValueError("Requested model is not already installed")
    initial = client.get("/api/ps")
    if initial.get("models"):
        raise RuntimeError("A model is already resident. Run when the provider is idle.")
    records = []
    result = {"phase": args.phase, "ollama": client.get("/api/version"), "gpu_initial": gpu(),
              "ram_initial": memory(), "resident_initial": initial, "runs": records}
    keep_alive = "2m" if args.phase == "before" else "5m"
    try:
        for model in args.models:
            for case, repetition in (("cold", 1), ("cold", 2), ("warm", 1), ("warm", 2), ("long", 1), ("long", 2)):
                if case not in args.cases:
                    continue
                if case == "cold" and repetition == 2:
                    client.post("/api/generate", {"model": model, "keep_alive": 0})
                records.append(run(client, model, args.phase, case, repetition, args.context, args.output, keep_alive))
                args.out.write_text(json.dumps(result, indent=2), encoding="utf-8")
            client.post("/api/generate", {"model": model, "keep_alive": 0})
    finally:
        # Release only models this benchmark requested.
        for model in args.models:
            if model in {m.get("name") for m in client.get("/api/ps").get("models", [])}:
                client.post("/api/generate", {"model": model, "keep_alive": 0})
        result["gpu_final"] = gpu()
        result["ram_final"] = memory()
        result["resident_final"] = client.get("/api/ps")
        args.out.write_text(json.dumps(result, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
