# UI-R21: Building before Mesh in the dock, the origin at the bottom centre, the vertical axis last

## Assignment
Executor: Claude subagent (Opus), 2026-09-24. One subagent: every item touches the same window
files and the same smoke test, so there is no ownership line to split on.
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
(the real tree; edits are accepted only here and only in the files listed under "Files and
ownership"; no other worker is editing).
Baseline: no Git. The tree is as UI-R20 left it (published 14:11: Debug build 0 warnings,
`--self-test` 66/66, `--ui-smoke-test` 39/39). Read `UI-R20b-transform-panel.md` (with its
Corrections section) and `UI-R20b-report.md` first.
Report path: docs\agent-work\ui-rounds\UI-R21-report.md

## The user's request (2026-09-24 ~14:20, verbatim, three lines)
"Swap building and mesh buttons from place
Set the origin on bottom, so 0,0,0 means the building is both centered and on the floor.
Make up the last of the three coordinates"

Fable's reading, which is what to build: (1) the mode dock shows Building before Mesh; (2) the
model's origin — the point the transform panel's first three fields report and the point the
gizmo sits on and turns / scales about — is the bottom centre of its bounds, so a reading of
0, 0, 0 means centred on the world origin and standing on the floor; (3) the three coordinates
are presented Blender-style, with the vertical axis LAST: X across, Y depth, Z up. Build exactly
this and nothing more: no new controls, no new shortcuts.

## Today (after UI-R20)
- `Editor\Ui\EditorWindow.cs` `BuildModeDock()`: `_modeButtons` is a dictionary filled in the
  order Mesh, Building, Connections, Assembly, Construction, Storage, Effects, EditIni, Routing,
  and the dock's children are added in that insertion order. `Editor\Tests\UiSmokeTests.cs`
  `ui.modes` (~line 764) asserts that order by name; lines ~38, ~594 and ~824 list the names.
- `Editor\Ui\EditorWindow.Mesh.cs` `RefreshGizmo()`: the whole model's target is
  `new GizmoTarget(null, Vector3.Zero)` (the world origin), a node's is its `Bounds.Center`.
  `UpdateMeshHighlight()` labels the selected node's box "X …", "Y …", "Z …" with the FILE axes
  (X across, Y up, Z depth). `CommitTransform` / `OnGizmoChanged` / `RestoreModel` as UI-R20b
  built them; `RotateModel` / `ScaleModel` (API-only, about the world origin) stay as they are.
- `Editor\Ui\EditorWindow.Transform.cs`: the panel shows "Center" X / Y / Z = the target's
  `Bounds.Center` in FILE axes for Move, "Size" Length (Z extent) / Width (X) / Height (Y) for
  Scale, "Rotation" X° / Y° / Z° for Rotate; `CommitTransformField` builds the matrix per field
  (a translation per axis; a scale about `target.Pivot`; a rotation delta about `target.Pivot`
  from `ModelOrientation`). `TransformTargetBounds(target)`, `OrientationKey(target)`,
  `ShowTransformRow`, `WithComponent`.
- `Editor\Ui\ModelOrientation.cs`: `FromEuler(degrees)` = `Concatenate(Concatenate(Rx, Ry), Rz)`
  in FILE axes (X first, then Y = up, then Z = depth), `ToEuler` its inverse with the gimbal
  rule at |sin(second)| ≈ 1 (first = 0, third takes the rest).
- The gizmo colours are already Blender's by role (X red, up blue, depth green), so the
  Blender-style naming below matches what the user sees: red X, green Y (depth), blue Z (up).
- `Editor\Tests\UiSmokeTests.cs`: `ui.mesh.transform` (~1185 "the whole model turns about the
  world origin", ~1404 / ~1423 "a node's gizmo sits on its bounds centre"), `ui.mesh.panel`
  (the Center values, the Rotation round trip, the node-2 centre), `ui.mesh.select` (the
  highlight labels?), `ui.layout`; helpers `GizmoPivot`, `AimAt`, `NodeBounds`.
- README: "The transform gizmo" and "The transform panel" sections.

## Design (Fable's decisions)
1. **Dock order**: Menu, Building, Mesh, Connections, Assembly, Construction, Storage, Effects,
   Edit ini, Routing. Only the insertion order in `BuildModeDock` changes; names, assets,
   sizes, `SetMode`, the default mode at start and the `WorkspaceMode` enum stay.
2. **The origin.** One helper, `static Vector3 OriginOf(Bounds3 bounds)` = (centre X, MIN Y,
   centre Z) — the bottom centre of the box. `RefreshGizmo` uses it for BOTH targets: the whole
   model → `OriginOf(model.Bounds)`; a node → `OriginOf(mesh.Bounds)`. The gizmo therefore sits
   on the model's bottom centre, Rotate turns about it and Scale scales about it (so a typed
   Height keeps the building on the floor and a typed Length keeps its footprint centred). The
   pivot follows the model after every commit exactly as a node's does today (`RefreshGizmo`
   after `ApplyModel`). The building.ini objects follow through the same matrix, so nothing
   changes there. `RotateModel` / `ScaleModel` keep the world origin (API-only; say so).
3. **Blender-style axes in the Mesh-mode readouts.** Define the presentation permutation ONCE
   (a pair of static helpers in `EditorWindow.Transform.cs`, e.g. `ToShown(Vector3 file)` =
   (file.X, file.Z, file.Y) and `ToFile(Vector3 shown)` = (shown.X, shown.Z, shown.Y); the
   depth sign is NOT flipped — only the order changes) and use it for every user-facing X / Y / Z
   triple in Mesh mode:
   - The panel's first mode: caption **"Origin"** (it is no longer a centre), labels "X", "Y",
     "Z", values `ToShown(OriginOf(bounds))`. A typed X moves along file X; a typed Y moves along
     file Z (depth); a typed Z moves along file Y (up). So 0 / 0 / 0 reads "centred on the world
     origin, standing on the floor", and typing Z = 0 on the fixture (whose bottom is at
     −0.40) lifts it onto the floor.
   - "Size" keeps Length / Width / Height (already vertical-last; Length = file Z, Width = file
     X, Height = file Y).
   - "Rotation": labels "X°", "Y°", "Z°" in the shown order (about file X, about file Z, about
     file Y). Change `ModelOrientation` so the Euler triple is stored and applied in the SHOWN
     order — `FromEuler(shown)` = `Concatenate(Concatenate(R_fileX(x), R_fileZ(y)), R_fileY(z))`,
     X first, then the depth axis, then the vertical LAST (Blender's XYZ in Blender's frame, so
     the gimbal case is a building rolled ±90° about the depth axis, not a 90° turn about the
     vertical, which is the common one) — and `ToEuler` its exact inverse with the same gimbal
     rule (first = 0, third takes the rest). Derive `ToEuler` from the row-vector product and
     write the derivation in a comment; the smoke test's round trips prove it.
   - The selected node's highlight labels (`UpdateMeshHighlight`): "X", "Y", "Z" of
     `ToShown(extent)`, i.e. X = file X extent, Y = file Z extent, Z = file Y extent.
   - Untouched: the Main model card (Length / Width / Height), the Inspector's coordinates (the
     ini's own order), the gizmo handle names in `ToolState` ("X", "Y", "Z" stay the FILE axes —
     the tests aim by those names), `GizmoTarget.Pivot` (file axes).
4. **Everything else stays**: the follow rule, the one-undo-step rule, the absolute rotation
   fields and their reset on save, the panel's placement and look, the tool toggles.

## Done when
- UI-R21-A the dock order (Design 1), `ui.modes`' order array updated, every other check green.
- UI-R21-B the origin (Design 2): `ui.mesh.transform` asserts the whole model's pivot is the
  bottom centre of the loaded bounds (centre X, min Y, centre Z within 1e-4) and a node's pivot
  the bottom centre of its own bounds; the X-arrow drag, the Escape cancel, the Snap drag, the
  Y-ring quarter turn (Length / Width swap, the dead square's extents swap) and the View-ring
  scale ×2 (extents doubled AND the model's min Y unchanged within 1e-3, since it scales about
  its bottom) all still pass; the node Z-drag moves node 2 only and its pivot follows.
- UI-R21-C the axes (Design 3): `ui.mesh.panel` asserts caption "Origin", labels X / Y / Z,
  field values = (centre X, centre Z, min Y) of the model's bounds formatted "0.00" (on the
  fixture: field 2 reads the model's min Y, NOT 2.10); typing Z = "0" lifts the model so its min
  Y is 0 (1e-3) with X / Z bounds unchanged and the connection front's Y raised by the same
  amount; typing Y = "10" moves the model along FILE Z by 10 − centre Z (the connection front's
  Z moves by the same delta, its X unchanged); typing X = "10" moves along file X; Size as
  before; Rotation: typing Z° = "90" (the vertical) swaps Length / Width and reads back Z° 90.0
  with X° / Y° 0.0; typing Z° = "0" restores; a Y° (depth) turn of 90 then Z° 90: the round trip
  `FromEuler(shown) ≈ orientation` holds (1 − |dot| ≤ 1e-5) and zeroing all three restores the
  loaded extents (1e-2); the node highlight labels for node 2 read "X <file X extent>",
  "Y <file Z extent>", "Z <file Y extent>" in `Metres` format; the save step and the reload as
  UI-R20b left them.
- UI-R21-D README: the dock order line, "The transform gizmo" (the origin = bottom centre for
  the model and for a node; Rotate / Scale about it), "The transform panel" ("Origin" X / Y / Z
  with Z up, the Euler order X → Y → Z in the shown frame, the gimbal case named), the highlight
  labels.
- UI-R21-E Verification ONCE at the end: write all code first, then
  `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` (0 errors, no new
  warnings), then
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
  (39/39, `TotalChecks` unchanged). The self-test is NOT run here — none of its checks touch
  this round's files; the publish gate runs it. Fix what fails, rerun only the smoke suite.
  Then write the report.

## Files and ownership
May change: `Editor\Ui\EditorWindow.cs` (`BuildModeDock` order only), `Editor\Ui\EditorWindow.Mesh.cs`,
`Editor\Ui\EditorWindow.Transform.cs`, `Editor\Ui\ModelOrientation.cs`,
`Editor\Tests\UiSmokeTests.cs`, `README.md`; may create the report. Nothing else: not
`ToolState*.cs`, `GizmoMath.cs`, `SceneTransform.cs`, `SpatialTransform.cs`, `EditorSession.cs`,
`EditHistory.cs`, `BuildingEditorTests.cs`, the assets, the csproj, `build.ps1`,
`src\GuiInjector`, the game, the launcher, `tools\`, `media_soviet`, `WorldOverhaul\assets`,
`WorldOverhaul\bin`, `WorldOverhaul\include`, `WorldOverhaul\*.exe`. Do not start the editor exe
interactively (a running `buildingEditor.exe` is the user's — never close it), the game or the
launcher; no Git commands; no new packages; never delete or rename a file.

## Addition (the user, 2026-09-24 14:30, sent to the executor mid-round)
"Also, when moving, make sure that a building mesh cannot be moved underground, and when scaling
z, only scale the upwards direction."
5. **The floor rule for moves.** After a move (gizmo drag or typed Origin field) the target's
   bounds MIN Y must be ≥ min(0, its min Y before the move): a model above ground comes down to
   the floor and no further; one already partly underground (the fixture's bottom is at −0.40)
   moves sideways and up but not further down, and is never pushed up by a sideways move. Model
   and selected node alike. `GizmoTarget` gains `float MaxDown` (= max(0, min Y), default
   +∞) filled by `RefreshGizmo`; `ToolState.Gizmo.cs` `MoveGizmoDrag` clamps
   `drag.Delta.Y = max(Delta.Y, −MaxDown)` after the snap for every Move variant, so the drawn
   gizmo and the model stay together (`ToolState.Gizmo.cs` is allowed for the record and that
   clamp only). A typed Origin Z below min(0, shown Z) gets the red border, nothing applied.
   Rotations are not clamped.
6. **Scaling the vertical grows upward only** — already true with the origin at the bottom
   centre (Design 2): a Height edit, a Z cube drag, a plane-square drag and the white-ring
   uniform scale keep the target's min Y and grow it upward; the tests prove it (min Y unchanged
   within 1e-3 after a Height = 10 edit and after the View-ring ×2).
Tests: a downward Y-arrow drag leaves the fixture's min Y at −0.40; after Origin Z = 0 a downward
drag ends at 0; Origin Z = "-1" → red, no entry; a node's downward drag is clamped by its own
min Y. README: one paragraph on the floor rule and upward scaling.

## Required return
The report at the report path and as the final answer: STATUS, changed paths with behaviour,
the two helpers' definitions (`OriginOf`, the shown/file permutation) and the Euler order as
coded with its derivation, the two verification commands with exit status and result, and
risks for Fable (anything the headless test cannot see, e.g. the gizmo now sitting on the
floor under the building).
