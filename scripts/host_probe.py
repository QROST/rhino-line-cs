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


def verify(expected, loaded, nonce, pid, scene="load"):
    if not isinstance(loaded, dict) or loaded.get("uiThread") is not True or loaded.get("documentModified") is not False:
        raise ValueError("missing or invalid UI/document flags")
    if type(loaded.get("pid")) is not int or type(loaded.get("documentObjectCount")) is not int:
        raise ValueError("missing or invalid process/document counts")
    if type(loaded.get("documentSerial")) is not int or loaded["documentSerial"] <= 0:
        raise ValueError("invalid document serial")
    if not isinstance(loaded.get("viewport"), str) or not uuid.UUID(loaded["viewport"]).int:
        raise ValueError("invalid viewport identity")
    for field in ("mvid", "artifactSha256", "buildId"):
        if loaded.get(field) != expected[field]:
            raise ValueError("stale or mismatched loaded artifact: " + field)
    if "managedMvid" in expected:
        runtime = loaded.get("runtime")
        if not isinstance(runtime, dict) or "LineCs.RhinoHost.rhp" not in runtime:
            raise ValueError("missing in-process module fingerprints")
        for name, identity in runtime.items():
            if name not in expected["managedMvid"] or identity.get("mvid") != expected["managedMvid"][name] or identity.get("sha256") != expected["runtimeSha256"][name]:
                raise ValueError("loaded dependency differs: " + name)
        needed = {
            "render": {"Contracts.dll"},
            "play": {"Contracts.dll", "GameCore.dll", "Navigation.dll", "Movement.dll"},
            "maps": set(expected["managedMvid"]),
            "iceworld": {"Contracts.dll", "GameCore.dll", "Navigation.dll", "Movement.dll", "MapPlay.dll", "MapCompiler.dll"},
        }
        if not needed.get("iceworld" if scene == "soak" else scene, set()).issubset(runtime):
            raise ValueError("scenario did not load all required modules")
    if loaded.get("nonce") != nonce or loaded.get("pid") != pid or not loaded.get("uiThread"):
        raise ValueError("receipt does not identify the requested host process, document and challenge")
    if loaded.get("documentModified") or loaded.get("documentObjectCount") != 0 or not loaded.get("viewport"):
        raise ValueError("dedicated viewport/document check failed")


def probe(output, timeout, scene, artifact_dir=None):
    if artifact_dir:
        archive = artifact_dir.resolve()
        plugin = archive / "LineCs.RhinoHost.rhp"
        expected = json.loads((archive / "manifest.json").read_text())
        if digest(plugin) != expected["artifactSha256"]:
            raise ValueError("provided RHP differs from the build manifest")
        for name, expected_hash in expected.get("runtimeSha256", {}).items():
            if Path(name).name != name or digest(archive / name) != expected_hash:
                raise ValueError("provided runtime file differs: " + name)
    else:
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
        # On this host the installed Aholo panel opens a first-run modal in all new
        # documents. Give this process a disposable empty state via its supported override.
        panel_state = base / "isolated-panel"
        panel_state.mkdir()
        (panel_state / "first-run.json").write_text('{"Dismissed":true}')
        env["AHOLO3D_RHINO_STATE_DIR"] = str(panel_state)
        env["LINE_CS_PROBE_SCENE"] = scene
        if scene == "soak":
            env["METAL_PERFORMANCE_PER_FRAME_SIGNPOSTS"] = "1"
        if scene in ("play", "soak", "maps", "iceworld"):
            subprocess.run(["xcrun", "clang", "-fobjc-arc", "-dynamiclib", "-framework", "AppKit",
                            "-framework", "CoreGraphics", "-o", str(request / "liblinecstestevents.dylib"),
                            str(ROOT / "tests/HostScenario/LocalEvents.m")], check=True)
        bootstrap = ROOT / "scripts/host_bootstrap.py"
        start = time.monotonic()
        proc = None
        try:
            inventory = subprocess.check_output(["/usr/sbin/ioreg", "-n", "Root", "-d1"], text=True)
            if '"CGSSessionScreenIsLocked"=Yes' in inventory:
                raise RuntimeError("macOS desktop is locked; unlock to run the interactive Rhino probe")
            running = subprocess.run(["pgrep", "-x", "Rhinoceros"], capture_output=True, text=True)
            if running.returncode != 1 or running.stderr:
                raise RuntimeError("existing Rhino process or unavailable inventory; close your Rhino or retry when idle")
            with (request / "console.txt").open("w") as console:
                proc = subprocess.Popen([str(APP / "Contents/MacOS/Rhinoceros"), str(doc), "-nosplash", "-ApplePersistenceIgnoreState", "YES",
                                         "-runscript", '_-RunPythonScript "' + str(bootstrap) + '"'],
                                        env=env, stdout=console, stderr=console)
                subprocess.Popen(["/usr/bin/caffeinate", "-di", "-w", str(proc.pid)],
                                 stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                print("Dedicated Rhino PID", proc.pid, "scene", scene, flush=True)
                while time.monotonic() - start < timeout and proc.poll() is None:
                    if (request / "loaded.json").exists() or (request / "error.txt").exists():
                        break
                    time.sleep(0.25)
                if not (request / "loaded.json").exists():
                    raise RuntimeError("host did not write the build receipt before exit/timeout")
                loaded = json.loads((request / "loaded.json").read_text())
                report["loaded"] = loaded
                verify(expected, loaded, nonce, proc.pid, scene)
                if scene in ("soak", "maps", "iceworld") and not (loaded.get("maps") or {}).get("passed"):
                    raise ValueError("real-map match or document restoration failed")
                if scene == "play" and not (loaded.get("play") or {}).get("passed"):
                    raise ValueError("Rhino native gameplay/session check failed")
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
            if not report["fixtureFileUnchanged"]:
                report.update(result="failed", error="scratch document changed on disk before host exit")
            # Preserve only runner/plugin messages; Rhino may log unrelated plug-in/user details.
            for name in ("bootstrap.txt", "error.txt", "stage.txt"):
                if (request / name).exists():
                    report[name] = (request / name).read_text()[-1800:]
            output.parent.mkdir(parents=True, exist_ok=True)
            if (request / "render.png").exists():
                screenshot = output.with_suffix(".png")
                shutil.copyfile(request / "render.png", screenshot)
                report["capture"] = dict(file=screenshot.name, sha256=digest(screenshot))
            for key in ("fy_iceworld", "fy_iceworld-later", "de_dust2", "de_dust2-later"):
                capture = request / (key + ".png")
                if capture.exists():
                    target = output.with_name(output.stem + "-" + key + ".png")
                    shutil.copyfile(capture, target)
                    report.setdefault("mapCaptures", {})[key] = dict(file=target.name, sha256=digest(target))
            output.write_text(json.dumps(report, indent=2) + "\n")
    print(output)
    return report["result"] == "passed"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--artifact-dir", type=Path, help="Prebuilt or unpacked package with adjacent build manifest")
    parser.add_argument("--output", type=Path, default=ROOT / ".local/host/probe.json")
    parser.add_argument("--scene", choices=["load", "render", "play", "soak", "maps", "iceworld"], default="load")
    parser.add_argument("--timeout", type=float, default=95)
    args = parser.parse_args()
    # Cross-worktree kernel lock; a dead process releases the lock automatically.
    with (Path(tempfile.gettempdir()) / ("line-cs-host-%s.lock" % os.getuid())).open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        return 0 if probe(args.output.resolve(), max(args.timeout, 1900) if args.scene == "soak" else args.timeout, args.scene, args.artifact_dir) else 1


if __name__ == "__main__":
    sys.exit(main())
