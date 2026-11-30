#!/usr/bin/env python3
"""Collect a bounded Metal performance stream from the dedicated Rhino runner."""
import argparse
import datetime
import hashlib
import json
import os
from pathlib import Path
import re
import signal
import subprocess
import tempfile
import time
import uuid


ROOT = Path(__file__).resolve().parents[1]


def capture(pid, seconds, map_sha, build_id, viewport):
    command = subprocess.run(["ps", "-p", str(pid), "-o", "comm="], text=True, capture_output=True)
    rhino = command.stdout.strip()
    if pid <= 1 or command.returncode != 0 or Path(rhino).name != "Rhinoceros":
        raise ValueError("PID must identify the current dedicated Rhinoceros process.")
    if not 1 <= seconds <= 1800 or not re.fullmatch(r"[0-9a-fA-F]{64}", map_sha):
        raise ValueError("Expected duration of 1–1800 seconds and a SHA-256 map identity.")
    if not build_id or uuid.UUID(viewport).int == 0:
        raise ValueError("A build ID and active model viewport UUID are required.")
    parent = ROOT / ".local" / "perf"
    parent.mkdir(parents=True, exist_ok=True)
    base = Path(tempfile.mkdtemp(dir=parent, prefix=f"metal-{pid}-"))
    raw = base / "layer.ndjson"
    args = ["/usr/bin/metalperftrace", "listen", "--json", "--interval", "1", "--pid", str(pid)]
    started = datetime.datetime.now(datetime.timezone.utc).isoformat()
    begin = time.monotonic()
    with raw.open("xb") as output, (base/"listener.stderr").open("xb") as errors:
        child = subprocess.Popen(args, stdout=output, stderr=errors)
        try:
            while time.monotonic()-begin < seconds and child.poll() is None:
                try:
                    os.kill(pid, 0)
                except ProcessLookupError:
                    break
                time.sleep(min(.25, max(0, seconds-(time.monotonic()-begin))))
        finally:
            if child.poll() is None:
                child.send_signal(signal.SIGINT)
                try:
                    child.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    child.terminate()
                    child.wait(timeout=5)
    duration = time.monotonic()-begin
    updates = 0
    with raw.open("rb") as data:
        for line in data:
            try:
                row = json.loads(line)
            except ValueError:
                continue
            if isinstance(row, dict):
                updates += 1
    report = dict(schema=1, collector="metalperftrace listen", pid=pid, startUtc=started,
                  elapsedSeconds=round(duration, 3), listenerExit=child.returncode, jsonUpdates=updates,
                  hostBuildId=build_id, mapSha256=map_sha.lower(), declaredViewport=viewport,
                  rawBytes=raw.stat().st_size, rawSha256=hashlib.sha256(raw.read_bytes()).hexdigest(),
                  viewportAttribution="awaiting layer verification", presentedFrameIntervals=None,
                  gpuExecutionTime=None)
    (base/"capture.json").write_text(json.dumps(report, indent=2)+"\n")
    print(base/"capture.json")
    return 0 if updates else 1


if __name__ == "__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--pid", required=True, type=int)
    parser.add_argument("--seconds", default=20, type=int)
    parser.add_argument("--map-sha256", required=True)
    parser.add_argument("--build-id", required=True)
    parser.add_argument("--viewport", required=True)
    args=parser.parse_args()
    try:
        raise SystemExit(capture(args.pid,args.seconds,args.map_sha256,args.build_id,args.viewport))
    except (OSError, ValueError, subprocess.SubprocessError) as exc:
        parser.exit(2, f"{exc}\n")
