#!/usr/bin/env python3
"""Build and run each headless check; save real exit codes, assertions and timings."""
import argparse
import datetime
import hashlib
import json
import os
from pathlib import Path
import platform
import subprocess
import sys
import time

ROOT = Path(__file__).resolve().parents[1]


def execute(args):
    start = time.monotonic()
    proc = subprocess.run(args, cwd=ROOT, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                          env=dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1"))
    print(proc.stdout, end="", flush=True)
    return dict(exitCode=proc.returncode, seconds=round(time.monotonic()-start, 3), log=proc.stdout.splitlines())


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--output", type=Path, default=ROOT / ".local/headless.json")
    cli.add_argument("--iceworld-bsp", type=Path, help="Also check the compiled classic Iceworld spawn layout and two-round replays")
    args = cli.parse_args()
    projects = sorted(p for p in (ROOT / "tests").glob("*/*.csproj") if p.stem not in {"HostFingerprint", "MapCompilerFieldCheck"})
    if not projects:
        raise RuntimeError("No headless checks discovered")
    result = dict(category="headless", commit=subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip(),
                  utc=datetime.datetime.now(datetime.timezone.utc).isoformat(), os=platform.platform(), arch=platform.machine(),
                  sdk=subprocess.check_output(["dotnet", "--version"], cwd=ROOT, text=True).strip(), checks=[])
    for p in projects:
        if p.stem == "MapPlay.IceworldChecks" and args.iceworld_bsp is None:
            result["iceworldOpening"] = "not run; pass --iceworld-bsp with the pinned classic file"
            continue
        relative = str(p.relative_to(ROOT))
        print(relative, flush=True)
        build = execute(["dotnet", "build", relative, "-c", "Release", "--disable-build-servers", "-m:1",
                         "-p:BuildInParallel=false", "--nologo"])
        check = dict(project=relative, build=build, run=None, assemblySha256=None)
        if build["exitCode"] == 0:
            dll = p.parent / "bin/Release/net8.0" / (p.stem + ".dll")
            argv = ["dotnet", str(dll)]
            if p.stem == "MapPlay.IceworldChecks":
                argv.append(str(args.iceworld_bsp.resolve()))
            check.update(assemblySha256=hashlib.sha256(dll.read_bytes()).hexdigest(), run=execute(argv))
        result["checks"].append(check)
    verifier = execute([sys.executable, "-m", "unittest", "discover", "-s", "tests/HostVerifier"])
    result["hostVerifierUnitTests"] = verifier
    result["passed"] = verifier["exitCode"] == 0 and all(c["run"] and c["run"]["exitCode"] == 0 for c in result["checks"])
    args.output.parent.mkdir(parents=True, exist_ok=True)
    temp = args.output.with_suffix(".tmp")
    temp.write_text(json.dumps(result, indent=2) + "\n")
    temp.replace(args.output)
    return 0 if result["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
