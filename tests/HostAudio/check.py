#!/usr/bin/env python3
"""Render Line CS effects to memory through the macOS Core Audio generic output."""
from pathlib import Path
import subprocess
import tempfile

with tempfile.TemporaryDirectory(prefix="linecs-offline-audio-") as directory:
    check = Path(directory) / "audio-check"
    source = Path(__file__).resolve().with_name("Offline.m")
    subprocess.run(["xcrun", "clang", "-O2", "-Wall", "-Wextra", "-Werror", "-framework",
                    "AudioToolbox", str(source), "-o", str(check)], check=True)
    subprocess.run([str(check)], check=True)
