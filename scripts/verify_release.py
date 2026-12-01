#!/usr/bin/env python3
"""Run the two real maps using DLLs extracted from the supplied, fingerprinted Yak."""
import argparse
import datetime
import hashlib
import json
from pathlib import Path
import platform
import shutil
import subprocess
import tempfile
import time
import zipfile

ROOT = Path(__file__).resolve().parents[1]


def sha(data):
    return hashlib.sha256(data).hexdigest()


def run_cli(stage, app, args):
    started = time.monotonic()
    proc = subprocess.run(["dotnet", str(stage / (app + ".dll")), *map(str, args)],
                          cwd=stage, check=True, text=True, stdout=subprocess.PIPE)
    return {"seconds": round(time.monotonic() - started, 3), "data": json.loads(proc.stdout)}


def verify(yak, ice, dust, output):
    receipt = json.loads(yak.with_suffix(".yak.json").read_text())
    if sha(yak.read_bytes()) != receipt["sha256"]:
        raise ValueError("Package SHA-256 differs from its receipt")
    code = receipt["build"]["commit"]
    # Packages before 0.1.1 have no separate version field in the receipt.
    version = receipt["build"].get("version", "0.1.0-preview.g" + code[:12])
    with tempfile.TemporaryDirectory(prefix="linecs-packaged-check-") as folder:
        stage = Path(folder)
        for project, app in (("MapRun", "MapRun"), ("MapScenarios", "MapScenarioRunner")):
            subprocess.run(["dotnet", "build", str(ROOT / "tools" / project), "-c", "Release", "-m:1",
                            "--disable-build-servers", "-p:Version=" + version], cwd=ROOT, check=True)
            binaries = ROOT / "tools" / project / "bin/Release/net8.0"
            for extension in (".dll", ".runtimeconfig.json", ".deps.json"):
                shutil.copyfile(binaries / (app + extension), stage / (app + extension))
        with zipfile.ZipFile(yak) as package:
            for name, fingerprint in receipt["files"].items():
                if Path(name).name != name:
                    raise ValueError("Invalid packaged runtime filename")
                data = package.read(name)
                if sha(data) != fingerprint:
                    raise ValueError("Member SHA-256 mismatch: " + name)
                (stage / name).write_bytes(data)
        first = run_cli(stage, "MapRun", ["fy_iceworld", ice.resolve()])
        second = run_cli(stage, "MapRun", ["de_dust2", dust.resolve()])
        scenarios = run_cli(stage, "MapScenarioRunner", [dust.resolve(), 1, 2, 22])
        events = first["data"]["counts"]
        for key in ("pickup", "shot", "eliminated", "round-start"):
            if events.get(key, 0) == 0:
                raise ValueError("Missing Iceworld event: " + key)
        if second["data"]["objectiveResult"] not in ("Exploded", "Defused") or second["data"]["round"] < 2:
            raise ValueError("Dust2 objective did not finish and restart")
        suite = scenarios["data"]
        if not suite["ScenarioSuite"]["Passed"] or {m["Result"] for m in suite["OrdinaryMatches"]} != {"Defused","Exploded"}:
            raise ValueError("Missing a Dust2 boundary case or fuse outcome")
        result = {"scope": "headless execution of managed game DLLs extracted from this Yak",
                  "utc": datetime.datetime.now(datetime.timezone.utc).isoformat(), "code": code,
                  "os": platform.platform(), "sdk": subprocess.check_output(["dotnet","--version"],text=True).strip(),
                  "packageSha256": receipt["sha256"], "runtimeSha256": receipt["files"],
                  "iceworld": first, "dust2": second, "dust2Scenarios": scenarios, "passed": True}
        output.parent.mkdir(parents=True, exist_ok=True)
        output.write_text(json.dumps(result, indent=2) + "\n")
        print(output)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    for name in ("yak", "iceworld", "dust2"):
        cli.add_argument(name, type=Path)
    cli.add_argument("--output", type=Path, default=ROOT / ".local/packaged-headless.json")
    args = cli.parse_args()
    verify(args.yak, args.iceworld, args.dust2, args.output)
