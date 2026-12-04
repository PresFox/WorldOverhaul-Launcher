# T1 review: corrections requested (one round)

Review verdict: the work is close to acceptance. My own rerun: 12/12 checks, 612 native files, and
no file outside the workspace changed. Findings F1 to F5 of your report are accepted exactly as you
implemented them (on-disk fixture counts; tolerant vertex cap; length words never bound the parse;
flag 0x1 ignored; 8-bit DXT interpolation). Keep those. Make the four corrections below, rerun the
verification, then rewrite docs\agent-work\phase-1\T1-report.md as the final report (same sections,
add a "Corrections" section listing what changed in this round).

## C1: the published exe lives next to the launcher, as one file (user decision)

The user wants the temporary editor exe in the mod folder root next to `worldOverhaul.exe`, and
nothing else there. So the publish is a single-file self-contained bundle:

- `App\WorldOverhaul.BuildingEditor.App.csproj`: add `<PublishSingleFile>true</PublishSingleFile>`,
  `<IncludeNativeLibrariesForSelfExtract>true</IncludeNativeLibrariesForSelfExtract>`,
  `<DebugType>embedded</DebugType>` (replacing portable), `<SatelliteResourceLanguages>en</SatelliteResourceLanguages>`.
- `Editor\WorldOverhaul.BuildingEditor.csproj`: `<DebugType>embedded</DebugType>` (replacing portable),
  so no .pdb file lands beside the exe.
- `build.ps1`:
    param([switch]$Run)
    $ErrorActionPreference = 'Stop'
    $gameRoot = three levels up (keep the SOVIET64.exe assertion)
    $target = Join-Path $gameRoot 'WorldOverhaul'                # the launcher's folder
    $exe = Join-Path $target 'buildingEditor.exe'
    if (Get-Process -Name buildingEditor -ErrorAction SilentlyContinue) { throw "buildingEditor.exe is running; close it before publishing." }
    dotnet publish App\...csproj -c Debug -r win-x64 --self-contained true -o $target
    throw on a non-zero exit code
    foreach ($stray in 'buildingEditor.pdb', 'buildingEditor.dll', 'WorldOverhaul.BuildingEditor.dll', 'WorldOverhaul.BuildingEditor.pdb') { if (Test-Path (Join-Path $target $stray)) { throw "Publish left $stray beside the exe; the bundle must be a single file." } }
    & $exe --self-test ; throw on failure
    if ($Run) { Start-Process $exe }
  The exe walks up one level from WorldOverhaul to find SOVIET64.exe (GameRoot.Discover already
  does), and its log then lands in `WorldOverhaul\logs\building_editor.log`, the launcher's own log
  folder, which is intended.
- `README.md`: describe the new location (`<game root>\WorldOverhaul\buildingEditor.exe`, single
  file, natives extracted by .NET to the user's temp folder on first start) and the log path.
- Your verification for C1 (you may not run build.ps1 or the exe): `dotnet publish App\WorldOverhaul.BuildingEditor.App.csproj -c Debug -r win-x64 --self-contained true -o artifacts\publish-check`
  must leave exactly one file in `artifacts\publish-check` (`buildingEditor.exe`, expect roughly
  70 to 120 MB); list the folder in the report, then delete `artifacts\publish-check`. Fable runs
  build.ps1 afterwards.

## C2: camera feel (ViewportCamera.cs + camera test)

Pin these conventions, each with an assertion in the camera check:
- Orbit: dragging the pointer down (dy > 0) raises the camera, i.e. `_pitch += dy * OrbitRadiansPerPixel`
  (Blender and three.js convention). Test: after `Orbit(0, 10000)` the pitch is MaxPitch; after
  `Orbit(0, -10000)` it is MinPitch.
- Pan: the world follows the pointer. Dragging right (dx > 0) moves the target along -right,
  dragging down (dy > 0) moves the target along +up (screen y grows downwards):
  `_target += right * (-dx * scale) + up * (dy * scale)`. Test: after `Pan(10, 0)` the target's
  dot product with the camera's right axis decreased; after `Pan(0, 10)` the target's Y increased.
- Move: `forward` is the view direction projected onto the ground plane (y = 0) and normalised
  (fall back to +Z when the camera looks straight down), `right = cross(forward, +Y)`, `up` is
  world +Y. Test: from the default camera, `Move(1, 0, 0, 1)` keeps the target's Y unchanged and
  moves it in the horizontal direction of the view; `Move(0, 0, 1, 1)` raises the target by
  `distance * 0.6` metres.
Update the doc comments accordingly. Leave the ground rules and the near/far rules untouched.

## C3: a declared MTL that is missing must be visible

`BuildingStore.LoadCore`: when `renderconfig.ini` names a MATERIAL and that file does not exist,
write an `EditorLog` line naming the missing path (`"{renderPath}: MATERIAL {declared} not found at {materialPath}; no materials loaded"`)
and continue as today. Add one assertion to `store.load`: a temp folder with a renderconfig.ini
naming `missing.mtl` beside the copied NMF loads with zero materials (no exception). Capture the
log line through `EditorLog.Sink` in the test and assert it mentions `missing.mtl`, then restore the
previous sink in a finally block.

## C4: report accuracy

In the final report, state the `models=` line is not yours to report (Fable has it) and keep the
verification table to the commands you actually ran, including the publish check of C1 with the
file listing and size.

## Verification (rerun everything)
- `dotnet build Editor\WorldOverhaul.BuildingEditor.csproj` and `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj` -> 0 errors
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test` -> 12/12, 0 failed, 0 skipped
- the publish check of C1, then delete `artifacts\publish-check`
Same allow rules and boundaries as the brief. No windowed runs.
