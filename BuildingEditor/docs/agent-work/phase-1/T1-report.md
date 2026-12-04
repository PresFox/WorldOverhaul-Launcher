# T1 report — Building Editor skeleton, model formats, store, geometry, camera, self-tests

## 1. STATUS

**ready_for_review.** The four review corrections (C1 to C4) are applied and verified: both projects
build with zero warnings and zero errors, the self-test is 12/12 with 0 failed and 0 skipped, the
612 native files and all 12 samples parse, and the publish step now produces exactly one file. The
`models=` line is not mine to report — Fable has it. D3 (the window) was again not launched, per the
brief; its content is covered by the store and summary-line checks.

## 2. Task and workspace

* Task: T1, phase 1 (one building on screen). This is the second round: C1 to C4.
* Workspace: `C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor`
* Nothing outside the workspace was created or changed. `build.ps1`, the published exe and the
  windowed app were not run.
* `docs\reference\` (added outside this task, OpenGL/Avalonia reference material for phase 2) was
  not read beyond its README and not touched.
* `.NET SDK 8.0.319`; Avalonia `11.3.21` only, restored from the machine's package cache.

## 3. Corrections made this round

### C1 — the published exe is one file beside the launcher

* `App\WorldOverhaul.BuildingEditor.App.csproj`: added `<PublishSingleFile>true</PublishSingleFile>`,
  `<IncludeNativeLibrariesForSelfExtract>true</IncludeNativeLibrariesForSelfExtract>`,
  `<SatelliteResourceLanguages>en</SatelliteResourceLanguages>` and replaced `DebugType=portable`
  with `DebugType=embedded`.
* `Editor\WorldOverhaul.BuildingEditor.csproj`: `DebugType=embedded`, so the library's symbols are
  inside its assembly and never land beside the exe.
* `build.ps1`: publishes into the launcher's own folder `<game root>\WorldOverhaul` as
  `buildingEditor.exe`; keeps the `SOVIET64.exe` assertion on the game root; throws before
  publishing when `buildingEditor.exe` is running; throws on a non-zero publish exit code; throws if
  any of `buildingEditor.pdb`, `buildingEditor.dll`, `WorldOverhaul.BuildingEditor.dll`,
  `WorldOverhaul.BuildingEditor.pdb` is left beside the exe; then runs the published exe's
  `--self-test` and throws on failure; `-Run` starts the editor afterwards.
* `README.md`: the new location, the single file, the first-start extraction of the runtime and
  native Avalonia libraries to the user's temp folder, and the log path
  (`<game root>\WorldOverhaul\logs\building_editor.log`, next to the launcher's own log). Discovery
  needs no argument: the exe sits one level below the folder holding `SOVIET64.exe`.
* Verification: `dotnet publish App\WorldOverhaul.BuildingEditor.App.csproj -c Debug -r win-x64
  --self-contained true -o artifacts\publish-check` left **exactly one file**:

  | Name | Size |
  | --- | --- |
  | `buildingEditor.exe` | 92,210,106 bytes (87.9 MiB) |

  `artifacts\publish-check` was then deleted, and `artifacts` no longer exists.

### C2 — camera feel (ViewportCamera.cs + camera check)

* Orbit: `_pitch += dy * OrbitRadiansPerPixel`, clamped; dragging the pointer down now raises the
  camera (Blender/three.js convention).
* Pan: `_target += right * (-dx * scale) + up * (dy * scale)` — the world follows the pointer, so
  dragging right moves the target along -right and dragging down moves it along +up.
* Move: `forward` is the view direction flattened onto the ground plane (y = 0) and normalised,
  falling back to +Z when the camera looks straight down; `right = cross(forward, +Y)`; `up` is
  world +Y. Walking forward no longer changes the target's height.
* The ground rules (eye ≥ 0.3, target ≥ 0) and the near/far rules are untouched.
* Two read-only accessors were added for the viewport and the tests: `Forward` (view direction) and
  `Right` (the axis Pan slides along).
* The camera check now asserts, in addition to what it had: `Orbit(0, 10000)` reaches `MaxPitch` and
  `Orbit(0, -10000)` reaches `MinPitch`; after `Pan(10, 0)` the target's dot product with the
  camera's right axis decreased and panning does not turn the camera; after `Pan(0, 10)` the
  target's Y increased; `Move(1, 0, 0, 1)` keeps the target's Y unchanged, moves it exactly
  `distance * 0.6` metres and along the horizontal view direction; `Move(0, 0, 1, 1)` raises the
  target by `distance * 0.6`; `Move(0, 1, 0, 1)` follows `cross(forward, +Y)`.

### C3 — a declared MTL that is missing is visible

* `BuildingStore.LoadCore` now writes
  `"{renderPath}: MATERIAL {declared} not found at {materialPath}; no materials loaded"` when
  `renderconfig.ini` names a MATERIAL that is not on disk, and continues to load the model with no
  materials and no textures.
* `store.load` gained a temp folder holding `building.ini`, one copied NMF and a `renderconfig.ini`
  naming `missing.mtl`; it asserts the load succeeds with 4 meshes, 0 materials and 0 textures,
  captures `EditorLog.Sink` to assert the log line names `missing.mtl`, and restores the previous
  sink in a `finally` block.

### C4 — report accuracy

The `models=` line is Fable's to report. The verification table below lists only what I ran, with
the publish check of C1 and the resulting file listing.

## 4. Verification

| Command (working directory = the workspace) | Result |
| --- | --- |
| `dotnet build Editor\WorldOverhaul.BuildingEditor.csproj` | exit 0 — `Build succeeded. 0 Warning(s) 0 Error(s)` |
| `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj` | exit 0 — `Build succeeded. 0 Warning(s) 0 Error(s)` |
| `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test` | exit 0 — 12 PASS, 0 FAIL, 0 SKIP |
| `dotnet publish App\WorldOverhaul.BuildingEditor.App.csproj -c Debug -r win-x64 --self-contained true -o artifacts\publish-check` | exit 0 — one file, `buildingEditor.exe`, 92,210,106 bytes; folder listed and deleted |
| `dotnet build Editor` / `dotnet build App` / `dotnet run --project App -- --self-test` (project-folder form) | same three results, exit 0 |

Full self-test output:

```
PASS nmf.synthetic
PASS nmf.fixture
NOTE nmf.samples: parsed 12 sample NMF files, 10 against their OBJ face corners
PASS nmf.samples
NOTE nmf.native: parsed 612 native NMF files from ...\media_soviet\buildings
PASS nmf.native
PASS dds.blocks
PASS dds.fixture
PASS mtl.parse
PASS renderconfig.parse
PASS store.load
PASS pathguard
PASS geometry
PASS camera
12/12 checks, 0 failed, 0 skipped
```

* Native NMF files parsed: **612 of 612**, each with at least one mesh, all indices below the vertex
  count, finite bounds; `bus_endstation_big.nmf` asserted separately. Failing-file list: empty.
* Sample NMF files parsed: 12 (8 in `samples`, 4 in `samples_material`); the 10 with an OBJ beside
  them match it exactly on vertex count.
* The fixture DDS decodes as 1024x1024 DXT1, mip 0 only.
* Not run by me: `build.ps1`, the published `buildingEditor.exe`, and the windowed app.

## 5. Findings from the first round, kept as accepted

* **F1** `two_floor_test.nmf_debug` is stale: the file on disk is 58052 bytes with its own size word
  at 0x10 = 58052, `structure` is 576 vertices / 864 indices, and the record walk lands exactly on
  every declared record end. The fixture check asserts the file's own values, plus that the declared
  size word equals the file length. The brief's bounds (x ∈ [-18,18], z ∈ [-24.3,20.5], max y 4.6,
  min y -0.4) hold.
* **F2** the 65536-vertex cap is the converter's limit, not the loader's: `mesto4.nmf` declares 65551
  vertices in one group with every index below 65536. The cap stays documented
  (`NmfReader.MaxVerticesPerGroup`) and a count the file cannot hold is still rejected through the
  stream bounds, so D4 stays at 612/612.
* **F3** the record and draw-group length words never bound the parse (native records end 4 bytes
  past the walk; `samples_material/final.nmf` declares 228 bytes for a record two orders of
  magnitude larger). Only the file end is a hard bound.
* **F4** vertex flag `0x1` appears in 122 of the 612 native files and consumes no stream, so it is
  treated as known-and-ignored like the converter's `0x2`.
* **F5** DXT interpolation is computed on the eight-bit expanded values with integer division.

## 6. Risks and decisions for Fable

* **D3** is still unverified by me: the window built from `BuildingStore` and
  `BuildingStore.Summaries` (both covered by `store.load`), but the Avalonia layout itself has only
  been reviewed, not run. `--building <folder>` and `--game-root <dir>` point it elsewhere if needed.
* **D5**: `build.ps1` is unrun. Its publish step is verified separately (single file, correct size);
  what remains unverified is the running-process guard and the stray-file guard firing against the
  real `<game root>\WorldOverhaul` — the first run of `build.ps1` will confirm both, and the
  self-test the script runs is the same one reported above.
* The published bundle is ~88 MB and extracts the runtime and native Avalonia libraries into the
  user's temp folder on first start (that is what keeps `WorldOverhaul\` to a single new file).
* The native sweep takes about three seconds; `mesto4.nmf` (8.8 MB) is the largest input.

## 7. Resume checkpoint

Nothing is unfinished. The loop is `dotnet build Editor`, `dotnet build App`,
`dotnet run --project App -- --self-test`, and for the bundle
`dotnet publish App\... -o artifacts\publish-check`; the two temporary diagnostics used while
writing it (a `--probe` mode and a scratch PowerShell parser) are no longer in the workspace.
