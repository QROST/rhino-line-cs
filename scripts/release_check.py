#!/usr/bin/env python3
"""Publication gate: fail if the tracked files are not ready for a public repository."""
import hashlib
import json
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parents[1]
REQUIRED = ("LICENSE", "NOTICE", "README.md", "README.zh-CN.md")
NEVER_TRACKED = (".bsp", ".wad", ".mdl", ".wav", ".mp3", ".dll", ".rhp", ".dylib", ".pdb", ".pfx", ".key", ".pem", ".env")
LOCAL_PATH = re.compile(rb"/(Users|home|Volumes)/[^/\s\"']+")
LINK = re.compile(r"\]\(([^)\s]+)\)")


def tracked():
    return [n for n in subprocess.check_output(["git", "ls-files", "-z"], cwd=ROOT).decode().split("\0") if n]


def inside(name, target):
    """A relative link target that stays inside the repository, else None."""
    if re.match(r"[a-z]+:", target):
        return None
    path = ((ROOT / name).parent / target.split("#")[0]).resolve()
    try:
        path.relative_to(ROOT.resolve())
    except ValueError:
        return None
    return path


def problems():
    names = tracked()
    for required in REQUIRED:
        if required not in names or not (ROOT / required).read_text().strip():
            yield "missing or empty " + required
    for name in names:
        path = ROOT / name
        if name.startswith((".local/", ".env")) or path.suffix.lower() in NEVER_TRACKED:
            yield "must not be tracked: " + name
        elif not path.is_file():
            continue
        elif path.suffix not in (".yak", ".png") and b"\0" not in path.read_bytes()[:8000]:
            found = LOCAL_PATH.search(path.read_bytes())
            if found:
                yield f"local absolute path in {name}: {found.group().decode()}"
    for name in filter(lambda n: n.endswith(".yak"), names):
        if name + ".json" not in names:
            yield "package without a tracked receipt: " + name
        elif hashlib.sha256((ROOT / name).read_bytes()).hexdigest() != json.loads((ROOT / (name + ".json")).read_text())["sha256"]:
            yield "package differs from its receipt: " + name
    for name in filter(lambda n: n.endswith(".md"), names):
        for target in LINK.findall((ROOT / name).read_text()):
            path = inside(name, target)
            if path is not None and not path.exists():
                yield f"broken link in {name}: {target}"


def main():
    found = sorted(set(problems()))
    for item in found:
        print("FAIL", item)
    print("publication gate", "passed" if not found else f"failed ({len(found)})")
    return 0 if not found else 1


if __name__ == "__main__":
    raise SystemExit(main())
