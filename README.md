# Rhino Line CS

English | [简体中文](README.zh-CN.md)

**0.2.0 preview · macOS on Apple Silicon · CuriousArc / qrost.**

Rhino Line CS is an offline wireframe arena game that runs inside the Rhino 8 model viewport. It plays classic Counter-Strike 1.6-style rounds — picking weapons up from the ground, nine bots, plant-and-defuse objectives — and draws them as white wall lines, green team-mates and red opponents. Everything runs on one machine: the game makes no network requests, and the plug-in switches the active viewport to Rhino's built-in Wireframe display and restores it afterwards.

It is an independent project, not an official McNeel or Valve product.

![Rhino Line CS paused in the Perspective viewport of Rhino 8: white wall lines on a black background and a red opponent with a health bar](assets/rhino-line-cs-viewport.png)

## Play

### Requirements

- A Mac with Apple Silicon. The preview package is built and tested for macOS arm64 only.
- Rhino 8, activated. The recorded host runs Rhino 8.37.26307.15002 on macOS 27.3.
- Only to build from source: the .NET 8 SDK, Python 3 and the Xcode command line tools (`xcrun clang` with the macOS SDK).

### Install the preview package

1. Take [`releases/line-cs-0.2.0-preview.g7865886aeec8-rh8_32-mac.yak`](releases/line-cs-0.2.0-preview.g7865886aeec8-rh8_32-mac.yak). The [adjacent receipt](releases/line-cs-0.2.0-preview.g7865886aeec8-rh8_32-mac.yak.json) records the SHA-256 of the whole package and of every file inside it.
2. Install it with the Yak CLI that ships with Rhino, then restart Rhino:

   ```sh
   "/Applications/Rhino 8.app/Contents/Resources/bin/yak" install "/path/to/line-cs-0.2.0-preview.g7865886aeec8-rh8_32-mac.yak"
   ```

To load it without installing, unpack the package into one folder and pick `LineCs.RhinoHost.rhp` in PlugInManager. Keep the DLLs and the dylib next to it. Either way, `LineCsHostProbe` prints the identity of the build that actually loaded.

### Commands and controls

| Rhino command | Result |
|---|---|
| `LineCsPlay` | Start a Grid Yard synthetic practice match at once |
| `LineCsIceworld` | Choose `fy_iceworld.bsp`; start 5 vs 5 ground-pickup rounds |
| `LineCsDust2` | Choose `de_dust2.bsp`; start 5 vs 5 demolition rounds |
| `LineCsResume` | After a focus loss or a menu pause, recapture input in the original document and viewport |
| `LineCsStop` or `Esc` | Stop the game and restore the viewport and pointer |

WASD moves, the mouse turns, the left button fires, Space jumps, C crouches, and holding E plants or defuses until you release it. Losing focus or opening a menu releases the mouse and clears held keys.

At the start of a round the plug-in switches the current model viewport to Wireframe: a black background, white wall lines, green team-mates, red enemies and a short health bar above each actor. Walls hide actors and their bars. `Esc` or `LineCsStop` restores the previous display mode, background and camera. When you are eliminated the view follows a surviving actor, preferring a team-mate, and `Next round in …` counts down to the restart. If you see `Paused`, return to the game's viewport and run `LineCsResume`.

Footsteps follow the distance each actor has actually walked, and each shot plays a short sound. Both fade with distance: footsteps are silent beyond 500 map units and shots beyond 1,800. Both sounds are synthesised by the plug-in.

## Maps are not included

No map file ships in this repository or in any package. The importer reads BSP files that you already have, read-only, and refuses a file whose SHA-256 differs from the recorded fingerprint.

- `LineCsPlay` needs no map. Grid Yard is a synthetic practice arena.
- For the two classic maps, `python3 scripts/fetch_maps.py` downloads the two pinned public files into the ignored `.local/maps/` folder after checking size and SHA-256. Those mirrors are not affiliated with this project, and whether you may download or use a map is between you and its rights-holder. You can also point the commands at your own copies if their fingerprints match.

| Map | Used by | Bytes | SHA-256 |
|---|---|---|---|
| `fy_iceworld.bsp` | `LineCsIceworld` | 124,792 | `d36fe2c8cb774a08c0ab25af403204162596d5729a74d22dd68946d382a69481` |
| `de_dust2.bsp` | `LineCsDust2` | 2,057,288 | `15945389528d113562ede0a2c80647ebfa799079ed1c05a25379bcf84e4e9286` |

The headless checks need no map either, except `MapPlay.IceworldChecks`.

## What is verified, and what is not

Automated checks, real-Rhino host results and player evidence are recorded separately here, and one is never presented as another. The full receipts are in [STATUS.md](STATUS.md) and [`evidence/`](evidence/). State of the 0.2.0 preview, built from source `7865886`:

**Passed**

- Headless, without Rhino: 12 check projects, of which 11 run with no map, and 13 runner unit tests.
- The installed package in real Rhino 8.37: an Iceworld round with 10 pickups, 26 shots and 7 eliminations, won by the T side; round 2 started, and the camera and document were restored on exit.
- A synthetic scene in real Rhino: team colours, black background, half-health bar, hit feedback and depth occlusion, with no tracer pixel behind the occluder.
- The package's own assemblies pass the hit, occlusion and replay checks on Rhino's bundled .NET 10. The same rules pass the headless checks on .NET 8.

**Not yet verified**

- For this package: 20 enter/exit cycles with modelling recovery, the 30-minute continuous run, real presented-frame intervals, GPU cost, and the 60 / 120 fps targets.
- How the synthesised gunshot and footstep sound through speakers. Only offline amplitudes were measured.
- The Dust2 session in the map-switch test paused or closed before the round ended, and the probe did not record why.
- Any human play. There is no player data.

## Build and check

```sh
# Once, on a machine whose NuGet cache does not yet hold the pinned RhinoCommon SDK.
# NuGet.Config lists no package source on purpose.
dotnet restore src/RhinoHost/RhinoHost.csproj --source https://api.nuget.org/v3/index.json

python3 scripts/check.py          # build and run the headless checks
python3 scripts/host_build.py     # build the plug-in and record its identity; needs Rhino 8 installed
python3 scripts/package.py        # build the Mac Yak package into .local/packages/
python3 scripts/release_check.py  # publication gate for this repository
```

`host_build.py` reads `RhinoCommon.dll` from `Rhino 8.app` to fingerprint it; set `RHINO_APP` if Rhino is installed elsewhere. `host_probe.py` drives a dedicated Rhino process for the real-host gates; see [docs/host-runner.md](docs/host-runner.md). A GitHub Actions workflow, [`.github/workflows/ci.yml`](.github/workflows/ci.yml), runs the steps that need neither Rhino nor a map.

## Repository layout

| Path | Contents |
|---|---|
| `src/Contracts` | Shared record types: ticks, shapes, collision and scene geometry |
| `src/Movement` | Character controller and the synthetic collision world |
| `src/MapCompiler` | Read-only GoldSrc BSP v30 importer: geometry, collision, navigation and trigger volumes |
| `src/Navigation` | Route verification over the compiled navigation graph |
| `src/GameCore` | Fixed-tick simulation, teams, bots, replay tape, the training arena and arena rules |
| `src/Objective` | Demolition rules: plant, defuse, fuse and round results |
| `src/MapPlay` | The two selected map profiles and their pinned fingerprints |
| `src/MapScenarios` | Dust2 boundary scenarios |
| `src/RhinoRenderer` | Display conduit, HUD, depth handling and viewport pixel capture |
| `src/RhinoHost` | Rhino plug-in: commands, play session, Mac input and audio natives, probes |
| `tests/` | Headless check projects and the runner unit tests |
| `tools/` | Replay and scenario command-line tools |
| `scripts/` | Build, packaging, verification, host-runner and map-fetch scripts |
| `docs/` | Build and play, fixed-tick core, maps, objective rules and the host runner (Chinese) |
| `evidence/` | Receipts and screenshots |
| `releases/` | Yak preview packages, each beside its receipt |

## Architecture and package boundaries

The simulation runs at a fixed 60 Hz. It reads held buttons and accumulated mouse turning, and publishes immutable snapshots that the Rhino UI thread draws. Characters are centred on their origin, with a standing half-size of (16, 16, 36), a crouching half-size of (16, 16, 18) and a step height of 18. One BSP unit maps to one Rhino model unit, and map origin and axes are kept as authored. Map manifests bind source, version note, byte count and SHA-256; rule profiles stay separate from geometry.

| Package | Depends on | Owner and write scope | Acceptance gate |
|---|---|---|---|
| P01 | Environment inventory | Integrator: contracts, agreements, evidence ledger | One compilable interface set; build, host and player results recorded separately |
| P02 | P01 | Host owner: RhinoHost, runner | Repeatable build; a dedicated test document reads back the loaded DLL's build ID, fingerprint and challenge |
| P03 | P01 | Core owner: GameCore | Fixed tick, immutable snapshots, reviewable by input replay |
| P04 | P02, P03 | Display owner: RhinoRenderer | Designated-viewport occlusion, batched line drawing, HUD, depth-state restore, host evidence |
| P05 | P02, P03 | Input owner: RhinoHost | Simultaneous keys, continuous turning, pause and key release on focus loss, camera / mouse / document restore |
| P06 | P01 | Movement owner: Movement | Volume sweeps, ground snapping, steps, slopes, wall adherence, stand and crouch clearance, overlapping-floor fixtures |
| P07 | P01 | Map owner: MapCompiler | The 15 lumps of BSP v30, source fingerprint, structure lines, occlusion, collision and navigation; triggers listed separately |
| P08 | P03, P06, P07 | Game owner: GameCore | Pickup, engagement, team result and restart inside the real Iceworld map |
| P09 | P03, P06, P07 | AI owner: Navigation, GameCore | Paths, line of sight, attack and unsticking; the real controller walks each navigation edge |
| P10 | P04–P09 | The sole desktop runner | A complete Iceworld match and restart inside real Rhino, keeping the loaded identity and map SHA |
| P11 | P03, P06, P07; real-map integration after P10 | Rules owner: Objective; map and host owners | Dust2 height transitions, and A / B carry, drop, pickup, progress, result, same-tick and reset |
| P12 | P10, P11 | Integrator and an independent reviewer | Local installer, map switch, 30 minutes, 20 enter/exit cycles, focus loss, menus, closing documents, exceptions, normal modelling and reproduction |

Format and API references: [Valve's BSP definition](https://github.com/ValveSoftware/halflife/blob/master/utils/common/bspfile.h), [McNeel's DisplayConduit guide](https://developer.rhino3d.com/en/guides/rhinocommon/display-conduits/) and [DisplayPipeline API](https://developer.rhino3d.com/api/rhinocommon/type/rhino.display.displaypipeline/). [ReGameDLL_CS](https://github.com/rehlds/ReGameDLL_CS) served as a community behaviour reference; the game code is independently implemented.

## Evidence

Every receipt under `evidence/` records what actually ran: build identity, map fingerprint, scene, inputs, exit codes and timings. Receipts written before this repository was published contain `$HOME` and `$CHECKOUT` in place of local absolute paths; nothing else in them was changed. Each package in `releases/` sits beside its receipt so that a verification can be reproduced:

```sh
python3 scripts/verify_release.py "/path/to/line-cs.yak" "/path/to/fy_iceworld.bsp" "/path/to/de_dust2.bsp"
```

This unpacks the package into a temporary folder and plays both maps with the DLLs taken from it.

## License and notices

The source code is licensed under the Apache License, Version 2.0. See [LICENSE](LICENSE). [NOTICE](NOTICE) lists the third-party materials this project depends on or refers to, and their owners.

"Rhino" in the project name describes where the plug-in runs. Rhino® and Rhinoceros® are registered trademarks of Robert McNeel & Associates. Counter-Strike is a trademark of Valve Corporation.

## Contributing and reporting problems

See [CONTRIBUTING.md](CONTRIBUTING.md) and [SECURITY.md](SECURITY.md).
