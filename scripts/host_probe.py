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

from host_bootstrap import read_session_diagnostics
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
            "command-return": {"Contracts.dll", "GameCore.dll", "Navigation.dll", "Movement.dll"},
            "play": {"Contracts.dll", "GameCore.dll", "Navigation.dll", "Movement.dll"},
            "document-lifecycle": {"Contracts.dll", "GameCore.dll", "Navigation.dll", "Movement.dll"},
            "maps": set(expected["managedMvid"]),
            "iceworld": {"Contracts.dll", "GameCore.dll", "Navigation.dll", "Movement.dll", "MapPlay.dll", "MapCompiler.dll"},
        }
        if not needed.get("iceworld" if scene == "soak" else scene, set()).issubset(runtime):
            raise ValueError("scenario did not load all required modules")
    if loaded.get("nonce") != nonce or loaded.get("pid") != pid or not loaded.get("uiThread"):
        raise ValueError("receipt does not identify the requested host process, document and challenge")
    if loaded.get("documentModified") or loaded.get("documentObjectCount") != 0 or not loaded.get("viewport"):
        raise ValueError("dedicated viewport/document check failed")


def verify_command_return(receipt, viewport):
    required = {"playReturned", "stopReturned", "naturalProgress", "downMoved", "upStopped",
                "spectator", "roundReturned", "roundCountdown", "gameplayChanged", "wireframe",
                "modeRestored", "cameraRestored", "documentRestored", "playerViewport"}
    if not isinstance(receipt, dict) or receipt.get("passed") is not True or receipt.get("viewport") != viewport:
        raise ValueError("post-command viewport regression failed")
    checks = receipt.get("checks") or {}
    if any(checks.get(key) is not True for key in required):
        raise ValueError("missing or failed post-command condition")
    samples = receipt.get("samples") or []
    mode = receipt.get("expectedWireframe")
    if len(samples) < 8 or not mode or receipt.get("startingMode") == mode or receipt.get("restoredMode") != receipt.get("startingMode"):
        raise ValueError("missing timeline or incorrect display mode restoration")
    if any(s.get("Mode") != mode or s.get("Paused") is not False for s in samples):
        raise ValueError("sampled viewport was paused or outside Wireframe")
    if any(any(type(s.get(k)) is not int for k in ("Ms", "Tick", "Draws")) for s in samples):
        raise ValueError("sample missing numeric time, tick or draw count")
    if samples[-1]["Ms"] - samples[0]["Ms"] < 1700 or any(b["Ms"] <= a["Ms"] for a,b in zip(samples,samples[1:])):
        raise ValueError("invalid elapsed sample time")
    if any(b["Tick"] <= a["Tick"] or b["Draws"] <= a["Draws"] for a,b in zip(samples,samples[3:])):
        raise ValueError("ordinary Rhino event-loop samples stalled")


def verify_document_lifecycle(data, loaded):
    if not isinstance(data, dict) or data.get("error") or any(data.get(key) != loaded.get(key)
            for key in ("nonce", "pid", "mvid")):
        raise ValueError("document observer identity or completion failed")
    scratch = data.get("scratchSerial")
    original = data.get("originalSerial")
    if (type(scratch) is not int or type(original) is not int or scratch <= 0 or
            original != loaded["documentSerial"] or scratch == original):
        raise ValueError("incorrect document identity")
    model = data.get("model") or {}
    if not all(model.get(k) is True for k in ("readBack", "deleted", "gone")) or not uuid.UUID(model["id"]).int:
        raise ValueError("fixture point creation, readback or deletion failed")
    counts = [model.get(k) for k in ("liveBefore", "liveWithPoint", "liveAfter")]
    if (any(type(v) is not int for v in counts) or counts != [0, 1, 0] or
            type(model.get("eyeError")) not in (int, float) or not 0 <= model["eyeError"] < 1e-5):
        raise ValueError("active geometry or camera was not restored")
    commands = [item for item in data.get("commands",[]) if item[0] in ("LineCsPlay", "LineCsStop", "Save")]
    if commands != [[name, "Success"] for name in ("LineCsPlay","LineCsStop","Save","LineCsPlay")]:
        raise ValueError("normal fixture commands did not complete")
    if any(type(data.get(k)) is not int for k in ("beforeCloseCapture", "closeRequest", "afterCloseCapture", "originalObjects")):
        raise ValueError("incorrect close observation types")
    if (data.get("beforeCloseCapture") != 1 or data.get("closeRequest") != 1 or
            scratch not in data.get("closedSerials", []) or scratch in data.get("openAfter", []) or
            original not in data.get("openAfter", []) or data.get("sessionReleased") is not True or
            data.get("afterCloseCapture") != 0 or data.get("originalActive") is not True or
            data.get("originalObjects") != 0 or data.get("originalModified") is not False):
        raise ValueError("document close callback, game release or original document check failed")


def exit_outcome(requested, before_cleanup):
    if not requested:
        if before_cleanup is None:
            return "exit-not-requested"
        return "exited-without-request" if before_cleanup == 0 else "abnormal-exit-before-request"
    if before_cleanup is None:
        return "exit-timed-out"
    return "clean" if before_cleanup == 0 else "abnormal-exit"


def existing_rhinos(inventory, alongside):
    if inventory.stderr or inventory.returncode not in (0, 1):
        raise RuntimeError("cannot verify existing Rhino process inventory")
    lines = inventory.stdout.splitlines()
    if inventory.returncode == 1 and not lines:
        return []
    if inventory.returncode != 0 or not lines or any(not line.isdecimal() or int(line) <= 1 for line in lines):
        raise RuntimeError("invalid Rhino process inventory")
    if not alongside:
        raise RuntimeError("existing Rhino process; close it or explicitly select --alongside-open-rhino")
    return [int(line) for line in lines]


def map_inputs(scene, environment):
    keys = ("LINECS_ICEWORLD_BSP",) if scene in ("iceworld", "soak") else ()
    if scene == "maps":
        keys = ("LINECS_ICEWORLD_BSP", "LINECS_DUST2_BSP")
    paths, checks = {}, {}
    for key in keys:
        value = environment.get(key, "")
        if not value.strip():
            checks[key] = "not-configured"
            continue
        try:
            path = Path(value).resolve()
            exists = path.is_file()
        except (OSError, RuntimeError, ValueError):
            exists = False
        checks[key] = "ready" if exists else "not-a-file"
        if exists:
            paths[key] = str(path)
    return paths, checks


def probe(output, timeout, scene, artifact_dir=None, alongside=False):
    installed = os.environ.get("LINE_CS_TEST_INSTALLED") == "1"
    report = dict(schema=1, category="real-rhino-build-probe", scene=scene, result="failed",
                  loadMethod="installed-command-discovery" if installed else "explicit-plugin-path",
                  started=datetime.datetime.now(datetime.timezone.utc).isoformat())
    paths, checks = map_inputs(scene, os.environ)
    if checks:
        report["mapInputs"] = checks
    if len(paths) != len(checks):
        report.update(failureStage="map-preflight", scenarioResult="not-run", hostOccupancySeconds=0,
                      hostLaunched=False, error="Map files required for this scene are unavailable.",
                      applicationExitRequested=False, applicationExitOutcome="not-started")
        output.parent.mkdir(parents=True, exist_ok=True)
        output.write_text(json.dumps(report, indent=2) + "\n")
        print(output)
        return False
    # A bad map configuration must not queue behind a running desktop session.
    with (Path(tempfile.gettempdir()) / ("line-cs-host-%s.lock" % os.getuid())).open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        return run_host(output, timeout, scene, artifact_dir, alongside, paths, report)


def run_host(output, timeout, scene, artifact_dir, alongside, paths, report):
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
    report["expected"] = expected
    nonce = uuid.uuid4().hex
    # realpath on macOS resolves /var to /private/var as reported by Rhino.
    with tempfile.TemporaryDirectory(prefix="line-cs-runner-") as tmp:
        base = Path(tmp).resolve()
        request = base / nonce
        request.mkdir(mode=0o700)
        doc = request / "probe.3dm"
        shutil.copyfile(RESOURCES / "en.lproj/Template Files/Small Objects - Millimeters.3dm", doc)
        original = digest(doc)
        env = dict(os.environ, LINE_CS_PROBE_DIR=str(request), LINE_CS_PROBE_PLUGIN=str(plugin), **paths)
        # A host may have an Aholo panel installed that opens a first-run modal in all
        # new documents. Give this process a disposable empty state via its supported
        # override; other hosts can ignore this variable.
        panel_state = base / "isolated-panel"
        panel_state.mkdir()
        (panel_state / "first-run.json").write_text('{"Dismissed":true}')
        env["AHOLO3D_RHINO_STATE_DIR"] = str(panel_state)
        env["LINE_CS_PROBE_SCENE"] = scene
        env["LINE_CS_DOCUMENT_OBSERVER"] = str(ROOT / "scripts/host_document_lifecycle.py")
        if scene == "soak":
            env["METAL_PERFORMANCE_PER_FRAME_SIGNPOSTS"] = "1"
        if scene in ("play", "command-return", "document-lifecycle", "soak", "maps", "iceworld"):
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
            report["preexistingRhinoCount"] = len(existing_rhinos(running, alongside))
            report["alongsideOpenRhino"] = alongside
            with (request / "console.txt").open("w") as console:
                proc = subprocess.Popen([str(APP / "Contents/MacOS/Rhinoceros"), str(doc), "-nosplash", "-ApplePersistenceIgnoreState", "YES",
                                         "-runscript", '_-RunPythonScript "' + str(bootstrap) + '"'],
                                        env=env, stdout=console, stderr=console)
                (request / "owner.tmp").write_text(str(proc.pid))
                (request / "owner.tmp").replace(request / "owner.pid")
                subprocess.Popen(["/usr/bin/caffeinate", "-di", "-w", str(proc.pid)],
                                 stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                print("Dedicated Rhino PID", proc.pid, "scene", scene, flush=True)
                while time.monotonic() - start < timeout and proc.poll() is None:
                    if (request / "loaded.json").exists() or (request / "error.txt").exists():
                        break
                    time.sleep(0.25)
                if not (request / "loaded.json").exists():
                    if proc.poll() is not None and not (request / "stage.txt").exists():
                        report["failureStage"] = "host-startup"
                    raise RuntimeError("host did not write the build receipt before exit/timeout")
                loaded = json.loads((request / "loaded.json").read_text())
                report["loaded"] = loaded
                verify(expected, loaded, nonce, proc.pid, scene)
                if scene == "document-lifecycle":
                    report["documentLifecycle"] = json.loads((request / "document.json").read_text())
                    verify_document_lifecycle(report["documentLifecycle"], loaded)
                if scene == "command-return":
                    verify_command_return(loaded.get("commandReturn"), loaded["viewport"])
                if scene in ("soak", "maps", "iceworld") and not (loaded.get("maps") or {}).get("passed"):
                    raise ValueError("real-map match or document restoration failed")
                if scene == "play" and not (loaded.get("play") or {}).get("passed"):
                    raise ValueError("Rhino native gameplay/session check failed")
                if scene == "render" and not (loaded.get("render") or {}).get("passed"):
                    raise ValueError("Rhino occlusion/HUD pixel test failed")
            if digest(doc) != original:
                raise ValueError("scratch document file changed during probe")
            report["result"] = "passed"
        except Exception as exc:
            report["error"] = str(exc)
        finally:
            report["scenarioResult"] = report["result"]
            report["hostLaunched"] = proc is not None
            # Observe natural shutdown even if a scenario assertion failed.
            if proc is not None and (request / "loaded.json").exists() and proc.poll() is None:
                try:
                    proc.wait(timeout=12)
                except subprocess.TimeoutExpired:
                    pass
            # This Popen belongs to the runner. No signals or commands target a user process.
            report["runnerSentTerminate"] = report["runnerSentKill"] = False
            report["processExitBeforeCleanup"] = proc.poll() if proc is not None else None
            if proc is not None and proc.poll() is None:
                report["runnerSentTerminate"] = True
                proc.terminate()
                try:
                    proc.wait(timeout=8)
                except subprocess.TimeoutExpired:
                    report["runnerSentKill"] = True
                    proc.kill()
                    proc.wait()
            report["processExitCode"] = proc.returncode if proc is not None else None
            marker = request / "exit-requested.txt"
            requested = proc is not None and marker.exists() and marker.read_text() == str(proc.pid)
            report["applicationExitRequested"] = requested
            report["applicationExitOutcome"] = exit_outcome(requested, report["processExitBeforeCleanup"])
            if proc is not None and report["applicationExitOutcome"] != "clean":
                report["result"] = "failed"
                report.setdefault("error", "dedicated Rhino exit: " + report["applicationExitOutcome"])
            if (request / "document.json").exists() and "documentLifecycle" not in report:
                report["documentLifecycle"] = json.loads((request / "document.json").read_text())
            report.update(hostOccupancySeconds=round(time.monotonic() - start, 3),
                          fixtureSha256=original, fixtureFileUnchanged=digest(doc) == original)
            if not report["fixtureFileUnchanged"]:
                report.update(result="failed", error="scratch document changed on disk before host exit")
            # Preserve only runner/plugin messages; Rhino may log unrelated plug-in/user details.
            for name in ("bootstrap.txt", "error.txt", "stage.txt"):
                if (request / name).exists():
                    report[name] = (request / name).read_text()[-1800:]
            report["sessionDiagnostics"] = read_session_diagnostics(str(request / "session-markers.json"))
            output.parent.mkdir(parents=True, exist_ok=True)
            if (request / "render.png").exists():
                screenshot = output.with_suffix(".png")
                shutil.copyfile(request / "render.png", screenshot)
                report["capture"] = dict(file=screenshot.name, sha256=digest(screenshot))
            for key in ("fy_iceworld", "fy_iceworld-later", "fy_iceworld-shot", "de_dust2", "de_dust2-later"):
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
    parser.add_argument("--scene", choices=["load", "render", "play", "command-return", "document-lifecycle", "soak", "maps", "iceworld"], default="load")
    parser.add_argument("--timeout", type=float, default=95)
    parser.add_argument("--alongside-open-rhino", action="store_true",
                        help="Launch a separate, PID-bound scratch process when another Rhino is open")
    args = parser.parse_args()
    timeout = max(args.timeout, 1900) if args.scene == "soak" else args.timeout
    return 0 if probe(args.output.resolve(), timeout, args.scene, args.artifact_dir, args.alongside_open_rhino) else 1


if __name__ == "__main__":
    sys.exit(main())
