#!/usr/bin/env python3
"""Build locally and record identity from the PE on disk, outside Rhino."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / ".local" / "host"
APP = Path(os.getenv("RHINO_APP", "/Applications/Rhino 8.app"))
RESOURCES = APP / "Contents/Frameworks/RhCore.framework/Resources"
PLUGIN = "LineCs.RhinoHost.rhp"


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def build():
    oid = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    project = ROOT / "src/RhinoHost/RhinoHost.csproj"
    base_version = ElementTree.parse(project).findtext("./PropertyGroup/Version")
    if not base_version:
        raise ValueError("Missing RhinoHost project version")
    version = base_version + "-preview.g" + oid[:12]
    sources = [ROOT / "Directory.Build.props", ROOT / "NuGet.Config"]
    sources += sorted(p for p in (ROOT / "src").rglob("*") if p.is_file()
                      and not {"bin", "obj"}.intersection(p.relative_to(ROOT).parts))
    fingerprint = hashlib.sha256()
    for source in sources:
        fingerprint.update(str(source.relative_to(ROOT)).encode() + b"\0" + bytes.fromhex(digest(source)))
    build_id = oid + "-" + fingerprint.hexdigest()[:20]
    archive = OUT / build_id
    archive.mkdir(parents=True, exist_ok=True)
    subprocess.run(["dotnet", "build", "src/RhinoHost/RhinoHost.csproj", "-c", "Release", "-o", str(archive),
                    "-p:LineCsBuildId=" + build_id, "-p:Version=" + version,
                    "-p:IncludeSourceRevisionInInformationalVersion=false", "-m:1", "-nr:false", "-p:UseSharedCompilation=false"], cwd=ROOT, check=True)
    inspector = ROOT / "tests/HostFingerprint/HostFingerprint.csproj"
    subprocess.run(["dotnet", "build", str(inspector), "-c", "Release", "-m:1", "-nr:false", "-p:UseSharedCompilation=false"], cwd=ROOT, check=True)
    pe = archive / PLUGIN
    managed = [pe, *sorted(archive.glob("*.dll"))]
    ids = subprocess.check_output(["dotnet", str(inspector.parent / "bin/Release/net8.0/HostFingerprint.dll"),
                                  *map(str, managed)], text=True).splitlines()
    module_ids = dict(zip((p.name for p in managed), ids))
    mvid = module_ids[pe.name]
    manifest = dict(commit=oid, version=version, buildId=build_id, mvid=mvid, managedMvid=module_ids, artifactSha256=digest(pe),
                    sdk=subprocess.check_output(["dotnet", "--version"], text=True).strip(),
                    rhinoCommonSha256=digest(RESOURCES / "RhinoCommon.dll"))
    manifest["runtimeSha256"] = {p.name: digest(p) for p in sorted(archive.iterdir())
                                 if p.suffix in (".dll", ".rhp", ".dylib") or p.name.endswith(".deps.json")}
    (archive / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n")
    return pe, manifest


if __name__ == "__main__":
    print(build()[0])
