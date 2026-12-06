# Contributing

Thank you for helping improve Rhino Line CS.

For a bug, include the Rhino command you ran, the Rhino and plug-in versions, the map name with its SHA-256, and whether you used an installed package or a local build. Add the output of `LineCsHostProbe` and a sanitized receipt when you have one. Never attach map files, credentials or private documents.

For code changes:

1. Discuss material rule, map-format or compatibility changes in an issue first.
2. Keep a pull request focused and describe the player-visible result.
3. Run `python3 scripts/check.py`. It needs neither a Rhino installation nor a map.
4. Add regression coverage for changed behaviour. Rules, physics, map and replay changes need the version bump that [docs/core.md](docs/core.md) requires.
5. State which real-Rhino checks you actually performed. Automated, real-host and player results are recorded separately; do not describe one as another.
6. Run `python3 scripts/release_check.py` before asking for a review.

Do not commit map files, textures, sounds or other third-party game content. Keep the game offline: no telemetry, remote calls or bundled network APIs. Synthetic scenes and fixtures keep their own names.

The detailed design and runner notes under [docs/](docs/) are written in Chinese.

Contributions are made under the project's [Apache-2.0 license](LICENSE). Retain third-party notices and identify adapted code.
