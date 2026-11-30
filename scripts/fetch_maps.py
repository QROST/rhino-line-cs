#!/usr/bin/env python3
"""Download the selected public map files and validate their bytes before publication."""
import argparse
import hashlib
import os
from pathlib import Path
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
FILES = (
    ("iceworld/halflifefr/fy_iceworld.bsp", "https://www.csboost.eu/downloads/maps/fy_iceworld.bsp",
     124792, "d36fe2c8cb774a08c0ab25af403204162596d5729a74d22dd68946d382a69481"),
    ("dust2/de_dust2.bsp", "https://fastdlcf.gamesphere.rs/cstrike/maps/de_dust2.bsp",
     2057288, "15945389528d113562ede0a2c80647ebfa799079ed1c05a25379bcf84e4e9286"),
)


def matches(path, size, sha):
    return path.stat().st_size == size and hashlib.sha256(path.read_bytes()).hexdigest() == sha


def fetch(folder, relative, url, size, sha):
    dest = folder / relative
    dest.parent.mkdir(parents=True, exist_ok=True)
    if dest.exists():
        if not matches(dest, size, sha):
            raise ValueError(f"Existing file differs from selected map: {dest}")
        return dest
    with tempfile.NamedTemporaryFile(dir=dest.parent, prefix=".map-") as temp:
        subprocess.run(["curl", "--silent", "--show-error", "--fail", "--location",
                        "--proto", "=https", "--proto-redir", "=https", "--max-time", "100",
                        "--max-filesize", str(size), "--output", temp.name, url], check=True)
        if not matches(Path(temp.name), size, sha):
            raise ValueError(f"Downloaded map differs from the pinned file: {url}")
        # A concurrent invocation may win; never overwrite a different local variant.
        try:
            os.link(temp.name, dest)
        except FileExistsError:
            if not matches(dest, size, sha):
                raise ValueError(f"Different map appeared during download: {dest}")
    return dest


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--directory", type=Path, default=ROOT / ".local/maps")
    target = parser.parse_args().directory
    for spec in FILES:
        print(fetch(target, *spec))
