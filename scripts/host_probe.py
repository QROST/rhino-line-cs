#!/usr/bin/env python3
"""Start one dedicated Rhino on a copy of a shipping empty template and verify its receipt."""
import argparse
import datetime
import fcntl
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time
import uuid

from host_build import APP, RESOURCES, ROOT, build, digest


def verify(expected, loaded, nonce, pid):
    for field in ("mvid", "artifactSha256", "buildId"):
        if loaded.get(field) != expected[field]:
            raise ValueError("stale or mismatched loaded artifact: " + field)
    if loaded.get("nonce") != nonce or loaded.get("pid") != pid or not loaded.get("uiThread"):
        raise ValueError("receipt does not identify the requested host process, document and challenge")
    if loaded.get("documentModified") or loaded.get("documentObjectCount") != 0 or not loaded.get("viewport"):
        raise ValueError("dedicated viewport/document check failed")


def probe(output, timeout, scene):
    plugin, expected = build()
    report = dict(schema=1, category="real-rhino-build-probe", expected=expected, result="failed",
                  started=datetime.datetime.now(datetime.timezone.utc).isoformat())
    nonce = uuid.uuid4().hex
    # realpath on macOS resolves /var to /private/var as reported by Rhino.
    with tempfile.TemporaryDirectory(prefix="line-cs-runner-") as tmp:
        base = Path(tmp).resolve()
        request = base / nonce
        request.mkdir(mode=0o700)
        doc = request / "probe.3dm"
        shutil.copyfile(RESOURCES / "en.lproj/Template Files/Small Objects - Millimeters.3dm", doc)
        original = digest(doc)
        env = dict(os.environ, LINE_CS_PROBE_DIR=str(request), LINE_CS_PROBE_PLUGIN=str(plugin))
        env["LINE_CS_PROBE_SCENE"] = scene
        bootstrap = ROOT / "scripts/host_bootstrap.py"
        start = time.monotonic()
        proc = None
        try:
            running = subprocess.run(["pgrep", "-x", "Rhinoceros"], capture_output=True, text=True)
            if running.returncode != 1 or running.stderr:
                raise RuntimeError("existing Rhino process or unavailable inventory; close your Rhino or retry when idle")
            with (request / "console.txt").open("w") as console:
                proc = subprocess.Popen([str(APP / "Contents/MacOS/Rhinoceros"), str(doc), "-nosplash",
                                         "-runscript", '_-RunPythonScript "' + str(bootstrap) + '"'],
                                        env=env, stdout=console, stderr=console)
                while time.monotonic() - start < timeout and proc.poll() is None:
                    if (request / "loaded.json").exists() or (request / "error.txt").exists():
                        break
                    time.sleep(0.25)
                if not (request / "loaded.json").exists():
                    raise RuntimeError("host did not write the build receipt before exit/timeout")
                loaded = json.loads((request / "loaded.json").read_text())
                report["loaded"] = loaded
                verify(expected, loaded, nonce, proc.pid)
                if scene == "render" and not (loaded.get("render") or {}).get("passed"):
                    raise ValueError("Rhino occlusion/HUD pixel test failed")
            if digest(doc) != original:
                raise ValueError("scratch document file changed during probe")
            report["result"] = "passed"
            try:
                proc.wait(timeout=9)
            except subprocess.TimeoutExpired:
                pass
        except Exception as exc:
            report["error"] = str(exc)
        finally:
            # This Popen belongs to the runner. No signals or commands target a user process.
            if proc is not None and proc.poll() is None:
                proc.terminate()
                try:
                    proc.wait(timeout=8)
                except subprocess.TimeoutExpired:
                    proc.kill()
                    proc.wait()
            report.update(hostOccupancySeconds=round(time.monotonic() - start, 3),
                          fixtureSha256=original, fixtureFileUnchanged=digest(doc) == original)
            # Preserve only runner/plugin messages; Rhino may log unrelated plug-in/user details.
            for name in ("bootstrap.txt", "error.txt"):
                if (request / name).exists():
                    report[name] = (request / name).read_text()[-1800:]
            output.parent.mkdir(parents=True, exist_ok=True)
            if (request / "render.png").exists():
                screenshot = output.with_suffix(".png")
                shutil.copyfile(request / "render.png", screenshot)
                report["capture"] = dict(file=screenshot.name, sha256=digest(screenshot))
            output.write_text(json.dumps(report, indent=2) + "\n")
    print(output)
    return report["result"] == "passed"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=ROOT / ".local/host/probe.json")
    parser.add_argument("--scene", choices=["load", "render"], default="load")
    parser.add_argument("--timeout", type=float, default=95)
    args = parser.parse_args()
    # Cross-worktree kernel lock; a dead process releases the lock automatically.
    with (Path(tempfile.gettempdir()) / ("line-cs-host-%s.lock" % os.getuid())).open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        return 0 if probe(args.output.resolve(), args.timeout, args.scene) else 1


if __name__ == "__main__":
    sys.exit(main())
