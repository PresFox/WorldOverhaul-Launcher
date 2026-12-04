# UI-R19: Blender-style Move / Rotate / Scale gizmos for the whole model and for single nodes

## Assignment
Executor: Claude subagent (Opus), 2026-09-24.
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
(edits are accepted only here; no other worker is editing — UI-R18 has finished and is
published before this round starts).
Baseline: no Git. The tree is as UI-R18 left it (the edit dock with three plain image buttons;
Debug build 0 warnings, `--self-test` 63/63, `--ui-smoke-test` 38/38). Read
`UI-R16-model-blocks.md` ("Corrections"), `UI-R16-report.md`, `UI-R18-edit-dock.md` and
`UI-R18-report.md` first.
Report path: docs\agent-work\ui-rounds\UI-R19-report.md

## The user's request (2026-09-24 ~12:05, with three Blender screenshots: the move gizmo with
## its axis arrows, plane squares and centre circle; the rotate gizmo with three coloured rings
## inside a white ring; the scale gizmo with axis cubes, plane squares and a white ring)
"When edit model is selected, the three buttons should be used to be able to move, rotate or
scale the entire mesh, using markers like blender uses (see examples). When edit nodes is
selected, I want to be able to do the same with individual nodes. Always select move as
default"

Build exactly this. Nothing else appears (no numeric fields, no undo stack, no extra buttons,
no shortcuts beyond Escape); the user adds controls one round at a time.

## Today (after UI-R18)
- `Editor\Ui\EditorWindow.Mesh.cs`: `EditModel` and `EditNodes` are `ChoiceToggle`s
  (`ModelEditing` / `SetModelEditing`, `NodeEditing` / `SetNodeEditing`), not exclusive; the
  `EditDock` card (`EditorWindow.cs`, `BuildEditDock`) with `ToolMove` / `ToolScale` /
  `ToolRotate` (`ImageButtons.Button`, empty handlers) shows while either is on. Edit nodes
  turns the view labels on and lets a click select a node (`SelectMesh(int?)`,
  `SelectedMesh`, `SelectPickedMesh`); `UpdateMeshHighlight` pushes the selected node's box
  and X / Y / Z size labels into `ToolState.MeshHighlight`. `RotateModel` / `ScaleModel` /
  `ResetModel` drive `ModelEdit` (`Loaded` / `Current` / `SetCurrent` / `Reset` /
  `MarkSaved`) through `ApplyModelTransform` → `ApplyModel` (`scene.WithModel(model)`, the
  cut slider, `RefreshMeshCard`, `UpdateMeshHighlight`, `Fit`, `UpdateChrome`; Save writes the
  NMF beside `.nmf.bak` while `IsModelDirty`).
- `Editor\Formats\SceneTransform.cs`: `Rotate(model, Axis, degrees)`, `Scale(model, factor)`,
  `Transform(model, Matrix4x4)` — every mesh, row-vector convention (translation in
  M41..M43), positions by the full matrix, normals / tangents / binormals by the
  re-normalised columns of the linear part, bounds recomputed.
- `Editor\Ui\ToolState.cs` (`IViewportInputHandler`): in `MeshMode` a left press returns
  false so the viewport picks a node / orbits; `Rebuild()` → `RebuildOverlay()` builds a fresh
  `OverlayBatch` (`Ground`, `Quads`, `Tris`, `Lines`, `Handles`) and `AddMeshHighlight`;
  `SnapStep` (0 = free; the Snap card sets it). `Editor\Viewport\BuildingViewport.cs`:
  `Camera` (`ViewportCamera`: `Eye`, `Forward`, `Right`, `Distance`, `View()`,
  `Projection(aspect)`, `ViewProjection`), `PickRay(Point)`, `PlanePoint`, `SurfacePoint`,
  `ToScreen(Vector3) : Vector2?`, `TryPick`, `Bounds` for the size in DIP.
  `BuildingViewport.Render.cs` `DrawOverlay` (~line 492): ground quads, quads, tris, lines
  (`LineWidth(2f)` — on ANGLE / D3D11 a line width above 1 has NO effect, lines stay 1 px),
  then handles with the depth test off; `DrawTriangles(bindings, program, color, verts)`
  draws flat triangles.
- `Editor\Tests\BuildingEditorTests.cs` (`SceneTransformTests`: Rotate, Scale, Writer,
  Ranges; `Box()` fixture) and `UiSmokeTests.cs` (`ui.mesh.transform` drives `RotateModel` /
  `ScaleModel` / `ResetModel` directly; `window.MouseDown/MouseMove/MouseUp(point, button)`
  drive the real input pipeline, see `ui.mesh.select` and `ui.viewport.input`).

## Design (Fable's decisions)
1. **Tool choice.** `public enum TransformTool { Move, Rotate, Scale }`. The three dock
   buttons become exclusive `ImageButtons.Toggle`s (same names, assets, size, tooltips);
   clicking the checked one keeps it checked, like the mode dock. `public TransformTool
   ActiveTool`, `public void SetTransformTool(TransformTool)`. Whenever Edit model or Edit
   nodes is switched on, the tool resets to Move ("Always select move as default").
2. **Target.** Edit model and Edit nodes become exclusive (switching one on switches the other
   off). The gizmo's target is the whole model while Edit model is on (pivot = the world
   origin, where the game anchors the building, as `RotateModel` / `ScaleModel` already
   assume), or the selected node while Edit nodes is on and a node is selected (pivot = that
   node's `Bounds` centre). No target (Edit nodes on, nothing selected; or neither on) → no
   gizmo. Clicking a node while Edit nodes is on selects it as today, and the gizmo appears on
   it; a click on empty ground still deselects. The node highlight box and size labels stay.
3. **Ownership.** `ToolState` owns the gizmo (geometry, hover, hit test, drag maths) in a new
   partial `Editor\Ui\ToolState.Gizmo.cs`; the pure maths lives in a new
   `Editor\Viewport\GizmoMath.cs` (no Avalonia types: rays, planes, angles, snapping) so the
   self-test can check it. The window owns the model: `ToolState` never touches `ModelEdit`.
   Contract:
   - `public sealed record GizmoTarget(int? MeshIndex, Vector3 Pivot);` (null = the model).
   - `public void SetGizmo(TransformTool tool, GizmoTarget? target)` — the window calls it
     from the toggles, the tool buttons, `SelectMesh`, `LeaveMeshMode`, `OnBuildingLoaded`
     and after every applied transform (the pivot of a node follows its new centre).
   - `public GizmoTarget? GizmoTarget`, `public TransformTool GizmoTool`,
     `public string? GizmoHover` (the handle under the pointer), `public bool GizmoDragging`.
   - `public IReadOnlyList<(string Handle, Vector2 Screen)> GizmoHandles` — the projected grab
     point of every visible handle, for the tests: "X", "Y", "Z" (arrow tips / cube centres /
     a point on each ring at its screen-rightmost visible spot), "XY", "XZ", "YZ" (plane
     squares), "View" (the centre circle for Move, the outer white ring for Rotate and Scale,
     given at its rightmost point).
   - `public event Action<GizmoEdit>? GizmoChanged` with
     `public readonly record struct GizmoEdit(Matrix4x4 Matrix, int? MeshIndex, GizmoPhase Phase)`
     and `public enum GizmoPhase { Preview, Commit, Cancel }`. `Matrix` is always the WHOLE
     transform relative to the drag start (never incremental), in the row-vector convention,
     built as: Move `CreateTranslation(delta)`; Rotate `CreateTranslation(-pivot) *
     CreateFromAxisAngle(axis, angle) * CreateTranslation(pivot)`; Scale
     `CreateTranslation(-pivot) * CreateScale(sx, sy, sz) * CreateTranslation(pivot)`.
   - The window handles it: on `Preview` `Current = SceneTransform.Transform(base, Matrix,
     MeshIndex)` where `base` is the model at drag start (kept by the window), then
     `ApplyModel` WITHOUT `Fit()` (the camera must not jump during a drag; add a parameter or a
     sibling method); on `Commit` the same and the title turns dirty (`UpdateChrome`); on
     `Cancel` `Current = base`. After Commit / Cancel the window calls `SetGizmo` again with
     the target's new pivot.
4. **Transform maths.** `SceneTransform.Transform(model, matrix, int? meshIndex)` — null =
   every mesh (today's behaviour), else only that mesh (the others pass through by reference);
   bounds recomputed. Normals use the inverse transpose of the linear 3x3 (re-normalised) so a
   non-uniform scale keeps them perpendicular; tangents / binormals by the linear part
   re-normalised; for rotations and uniform scales this equals today's result exactly (keep the
   1e-9 snap so 90° turns stay exact). `Rotate` / `Scale` keep their signatures.
5. **Look (world-space geometry, drawn as triangles).** New `OverlayBatch.Gizmo`
   (`List<OverlayTriangle>`) drawn in `DrawOverlay` after the handles with the depth test OFF
   and blending on, so the gizmo always reads through the building and the terrain. Lines
   must be ribbons of triangles, never GL lines (ANGLE ignores line widths): a ribbon is a
   strip facing the camera, `w` wide. Sizes are constant on screen: `R` = 100 px and `w` =
   2.5 px converted to world units at the pivot's depth (`unitsPerPx` = the world length one
   pixel covers at that depth: distance from the eye to the pivot × 2·tan(FovY/2) / viewport
   height in px; expose `FovY` from `ViewportCamera` if it is private). Colours by role, the
   Blender colours mapped onto the game's frame: X `(1, .30, .30)`, up = game Y `(.30, .50,
   1)`, depth = game Z `(.40, .85, .30)`, white `(1, 1, 1)` for the view handles; alpha .9;
   the hovered or dragged handle is drawn 50 % mixed with white at alpha 1; while dragging,
   only the dragged handle (and the pivot dot) is drawn.
   - Move: three axis arrows from the pivot to `R` (ribbon shaft + a cone tip: an 8-segment
     fan, 0.16 R long, 0.06 R wide), three plane squares (side 0.16 R, centred at 0.35 R along
     both axes of the plane, filled at alpha .6, each in the colour of the axis perpendicular
     to it as Blender does: the XY square in Z's colour, XZ in Y's, YZ in X's), and a white
     circle ribbon of radius 0.16 R at the pivot.
   - Rotate: three axis rings (48-segment ribbons, radius R, in the plane perpendicular to the
     axis) and one white ring of radius 1.2 R in the plane facing the camera (normal =
     `-Camera.Forward`); a small white pivot dot (a camera-facing square of side 0.04 R).
   - Scale: three axis lines (ribbons to 0.9 R) ending in cubes drawn as camera-facing squares
     of side 0.10 R, the three plane squares as for Move, and a white ring of radius 1.2 R
     (uniform scale).
6. **Hover and hit test** (screen space, `ToolState.OnPointerMoved` while `MeshMode` and a
   target exists, also when no button is down; returns false so the camera logic is untouched
   unless a drag is running). Distances in px against `_viewport.ToScreen`: arrow / axis
   line: distance to the projected segment ≤ 8 px (the cone or cube square tested first);
   plane squares and the view circle: point inside the projected polygon / within the
   projected circle's ring ± 7 px; axis rings: the min distance to the projected 48-point
   polyline ≤ 7 px (an ellipse on screen); the white ring: |d − 1.2 R_px| ≤ 7 px. Priority:
   view circle, plane squares, arrows / cubes, axis rings, white ring. `GizmoHover` is updated
   and the overlay rebuilt only when it changes.
7. **Drag** (`OnPointerPressed` with the left button in `MeshMode`: when a handle is under the
   pointer, start the gizmo drag and return TRUE so the viewport neither picks a node nor
   orbits; otherwise return false as today). Per pointer move a `Preview` edit; on release
   `Commit`; Escape or a right press while dragging `Cancel` (both return true). Maths, all in
   `GizmoMath` with the pointer ray from `PickRay`:
   - axis move: `t` = parameter of the closest point of the pointer ray to the axis line
     through the pivot; delta = (t − t0) · axis;
   - plane move: pointer ray ∩ the plane through the pivot with the plane's normal; delta =
     hit − hit0 (a ray parallel to the plane keeps the previous delta);
   - view move (centre circle): the same with the plane normal `-Camera.Forward`;
   - rotate: the screen-space angle of the pointer around the projected pivot (screen Y
     flipped so counter-clockwise on screen is positive), accumulated per event with the
     difference wrapped to (−π, π]; for an axis ring the angle is applied about that world
     axis, negated when the axis points away from the viewer
     (`Dot(axis, Camera.Forward) > 0`); for the white ring the axis is `-Camera.Forward`. So a
     counter-clockwise drag while looking down an axis toward the viewer is a positive
     right-handed rotation about it — write the self-test from that sentence, then make the
     code agree;
   - scale: ratio = |pointer − projected pivot| / |press − projected pivot| in px, clamped to
     [0.01, 100]; an axis cube scales that axis only, a plane square both of its axes, the
     white ring all three;
   - snapping while the Snap card is on (`SnapStep > 0`): move deltas to multiples of the step
     (per axis), rotation to 5° steps, scale ratios to 0.1 steps; off = free.
   During a Move drag the gizmo is drawn at pivot + delta (it follows the target).
8. **Everything else stays**: `RotateModel` / `ScaleModel` / `ResetModel` (tests use them),
   the NMF write-back on Save, the node selection, the labels rule, the mode dock, the panels.
   No undo of transforms (Reset stays API-only) — say so in the report.

## Done when
- UI-R19-A the tool toggles with Move default, the exclusive Edit model / Edit nodes and the
  target rule (Design 1, 2).
- UI-R19-B `GizmoMath`, `ToolState.Gizmo.cs`, the `OverlayBatch.Gizmo` layer and its drawing
  (Design 3, 5, 6, 7).
- UI-R19-C `SceneTransform.Transform(model, matrix, meshIndex)` with the inverse-transpose
  normals (Design 4).
- UI-R19-D self-tests in `Editor\Tests\BuildingEditorTests.cs`: 63 → 65. `transform.node`:
  on a two-box model, translating mesh 1 by (1, 0, 0) moves only mesh 1's positions and bounds
  and the model bounds follow; rotating mesh 1 by 90° about Y about its own centre keeps that
  centre (within 1e-4) and swaps its X / Z extents; scaling mesh 0 by (2, 1, 1) about its
  centre doubles only its X extent and keeps every normal of the axis-aligned box a unit
  axis vector (the inverse-transpose rule); `Transform(model, matrix, null)` equals
  `Transform(model, matrix)`. `gizmo.math`: the axis parameter of a ray that passes 1 m to
  the side of the X axis at x = 3 is 3; a plane hit on y = 0 from a known ray; the screen
  angle rule (counter-clockwise positive, wrap at ±π, the away-from-viewer negation); the
  scale ratio and its clamp; the three snapping rules (0.5 m step, 5°, 0.1).
- UI-R19-E `ui.mesh.transform` in `Editor\Tests\UiSmokeTests.cs` rewritten to drive the real
  gizmo through the window's input pipeline (`TotalChecks` stays 38): Mesh mode,
  `SetModelEditing(true)` → `ActiveTool == Move`, `ToolMove.IsChecked`, `EditNodes` unchecked,
  `tool.GizmoTarget` is the model with pivot (0,0,0), `tool.GizmoHandles` holds "X", "Y",
  "Z", "XY", "XZ", "YZ", "View"; a press on "X" then a move of +60 px along the projected X
  axis direction then release → the model's bounds moved by a positive X amount only (Length /
  Width / Height unchanged, `Y` / `Z` bounds unchanged within 1e-4) and the title carries the
  dirty star; a press on "X", a move, then Escape → bounds back to the start; Snap on with
  0.5 m: after a drag the X shift is a multiple of 0.5; `SetTransformTool(Rotate)` →
  `ToolRotate.IsChecked` and the handles change; a drag on the "Y" ring along a
  counter-clockwise quarter arc around the projected pivot with Snap on → `MainModelLength`
  and `MainModelWidth` swapped (44.80 / 36.00 → 36.00 / 44.80, allow either sign of the
  turn); `SetTransformTool(Scale)`: a drag on "View" from radius r to 2r → bounds doubled
  within 2 % (Snap off); `ResetModel()` → back to the loaded numbers and the star gone;
  Edit nodes: `SetNodeEditing(true)` → `ModelEditing` false, `ActiveTool == Move`, no gizmo
  until `SelectMesh(2)` → target mesh 2 at its bounds centre; a "Z" drag of +60 px moves only
  mesh 2 (mesh 0's bounds unchanged) and `SelectedMesh` stays 2; `ResetModel()`;
  `SetMode(Building)` → no gizmo, both toggles off. Every other check stays green.
- UI-R19-F README: the gizmo section (tools, targets, handles, snapping, Escape, no undo
  yet, Save writes the transformed NMF).
- UI-R19-G Verification ONCE at the end, from the working directory: write all code first,
  then `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` (0 errors, no new
  warnings); `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
  (65/65; one `plaza.obj: FAIL` line inside a passing check is a known stale sample);
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
  (38/38). Fix what fails, rerun only the failing suite. The headless smoke test has no GL,
  so the gizmo's drawing is checked only by the shapes it puts into `OverlayBatch.Gizmo`
  (assert the Move gizmo produces triangles and that the count changes with the tool); Fable
  checks the look on the live Debug build. Then write the report.

## Files and ownership
May change: `Editor\Formats\SceneTransform.cs`, `Editor\Viewport\OverlayBatch.cs`,
`Editor\Viewport\BuildingViewport.Render.cs` (the gizmo layer only), `Editor\Viewport\ViewportCamera.cs`
(only to expose `FovY` or a `UnitsPerPixel(distance, heightPx)` helper), `Editor\Ui\ToolState.cs`,
`Editor\Ui\EditorWindow.Mesh.cs`, `Editor\Ui\EditorWindow.cs` (the dock toggles and the
`ApplyModel` fit parameter only), `Editor\Tests\BuildingEditorTests.cs`,
`Editor\Tests\UiSmokeTests.cs`, `README.md`; may create `Editor\Viewport\GizmoMath.cs`,
`Editor\Ui\ToolState.Gizmo.cs` and the report. Nothing else: not `ModelEdit.cs`,
`BuildingScene.cs`, `BuildingViewport.cs`, `ViewportOverlay.cs`, `ImageButtons.cs`,
`OverlayTheme.cs`, `EditorControls.cs`, `EditorTheme.cs`, the NMF reader / writer, the
converters, the assets, the csproj, `src\GuiInjector`, the game, the launcher, `build.ps1`,
`tools\`, `media_soviet`, `WorldOverhaul\assets`, `WorldOverhaul\bin`, `WorldOverhaul\include`,
`WorldOverhaul\*.exe`; do not start the editor exe interactively, the game or the launcher; no
Git commands; no new packages; never delete or rename a file. Every UI colour through
`EditorTheme` / `EditorControls` / `OverlayTheme`; the gizmo's own colours are the constants
in Design 5.

## Required return
The report at the report path and as the final answer: STATUS, changed paths with behaviour,
the contract as implemented (any deviation from Design 3 named), the three verification
commands with exit status and result, the sign convention the tests settled on, risks for
Fable.
