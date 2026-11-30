#!/usr/bin/env python3
"""Build a Mac Yak locally and verify every runtime file in its archive."""
import hashlib
import json
from pathlib import Path
import platform
import shutil
import subprocess
import tempfile
import zipfile

from host_build import APP, ROOT, build, digest


def main():
    if platform.machine() != "arm64" or platform.system() != "Darwin":
        raise SystemExit("This package has only been built for macOS arm64.")
    plugin, manifest = build()
    deps = plugin.with_suffix(".deps.json")
    spec = json.loads(deps.read_text())
    resolved = spec["targets"][spec["runtimeTarget"]["name"]]
    payload = {deps.name, "liblinecsinput.dylib"}
    for identity, node in resolved.items():
        if spec["libraries"][identity]["type"] == "project":
            payload.update(node.get("runtime", {}))
    payload.update(p.name for p in plugin.parent.glob("*.deps.json"))
    if plugin.name not in payload:
        raise RuntimeError("The compiled plugin is absent from its runtime manifest")
    version = "0.1.0-preview.g" + manifest["commit"][:12]
    out = ROOT / ".local/packages"
    out.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=out) as temp:
        stage = Path(temp)
        for name in sorted(payload):
            if Path(name).name != name:
                raise ValueError("Runtime file must be relative to the package root")
            shutil.copyfile(plugin.parent / name, stage / name)
        (stage / "manifest.yml").write_text(
            "name: line-cs\nversion: " + version + "\nauthors:\n  - Line CS contributors\n"
            "description: Offline wireframe arena preview for Rhino 8 on Apple Silicon.\n")
        subprocess.run([str(APP / "Contents/Resources/bin/yak"), "build", "--platform", "mac"], cwd=stage, check=True)
        yak, = stage.glob("*.yak")
        # Yak stamps ZIP headers with the current time. Preserve its manifest and
        # file bytes while making the package envelope repeatable between checkouts.
        normalized = stage / "normalized.zip"
        with zipfile.ZipFile(yak) as source, zipfile.ZipFile(normalized, "w") as target:
            for name in sorted(source.namelist()):
                info = zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0))
                info.create_system = 3
                info.external_attr = (0o100755 if name.endswith(".dylib") else 0o100644) << 16
                target.writestr(info, source.read(name), compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
        normalized.replace(yak)
        payload_hashes = {name: digest(stage / name) for name in sorted(payload)}
        with zipfile.ZipFile(yak) as archive:
            if archive.testzip() or set(archive.namelist()) != payload | {"manifest.yml"}:
                raise RuntimeError("Unexpected package contents")
            for name, expected in payload_hashes.items():
                if hashlib.sha256(archive.read(name)).hexdigest() != expected:
                    raise RuntimeError("Packaged bytes differ: " + name)
        receipt = dict(build=manifest, package=yak.name, bytes=yak.stat().st_size, sha256=digest(yak),
                       files=payload_hashes, platform="mac-arm64", scope="offline two-map preview; maps supplied separately")
        # Load tests use files read back from the package, together with the independent build manifest.
        extracted = out / yak.stem
        extracted.mkdir(exist_ok=True)
        with zipfile.ZipFile(yak) as archive:
            for name in sorted(payload):
                (extracted / name).write_bytes(archive.read(name))
        if manifest.get("runtimeSha256", payload_hashes) != payload_hashes:
            raise RuntimeError("The build manifest and packaged runtime file list differ.")
        (extracted / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n")
        ready = out / yak.name
        yak.replace(ready)
        (out / (ready.name + ".json")).write_text(json.dumps(receipt, indent=2)+"\n")
        print(ready)


if __name__ == "__main__":
    main()
