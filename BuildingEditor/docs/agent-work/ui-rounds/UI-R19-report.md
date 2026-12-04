# UI-R19 report: Blender-style Move / Rotate / Scale gizmos for the whole model and for single nodes

STATUS: DONE, verified. Build 0 errors / 0 warnings, `--self-test` **65/65** (the two new checks
`transform.node` and `gizmo.math`), `--ui-smoke-test` **38/38** with `TotalChecks` unchanged at 38
(`ui.mesh.transform` rewritten to drive the real gizmo through the window's input pipeline). All three
were green on the first run; the suites were run once more at the end because two small follow-up edits
landed after that run (the gizmo's per-colour draw batching and two doc comments), so the numbers below
describe the tree as delivered. Executor: Claude subagent (Opus), 2026-09-24.

Built exactly the Design section and nothing more: no numeric fields, no undo, no extra buttons and no
shortcut beyond Escape (and the right-click cancel the design asks for). `ViewportCamera.cs` needed no
change at all — `FovY` was already public.

## Changed paths and what they do now

* **`Editor\Viewport\GizmoMath.cs` (new)** — the gizmo's pure maths, no Avalonia and no viewport state
  beyond `Ray`: `UnitsPerPixel(distance, fovY, heightPx)` (the pixel-to-world scale that keeps the gizmo
  a constant size on screen; this is where the design's "expose `FovY`" ended up, since `FovY` was
  already public), `AxisParameter` (closest-point parameter along an axis line, with a fallback when the
  ray looks along the axis), `PlaneHit`, `ScreenAngle` / `Wrap` / `RotationAngle`, `ScaleRatio` with its
  [0.01, 100] clamp, `SnapMove` / `SnapRotation` (5°) / `SnapScale` (0.1, never 0), the three whole-drag
  matrix builders `MoveMatrix` / `RotateMatrix` / `ScaleMatrix`, and the two hit-test distances
  `PointSegmentPx` / `PolylineDistancePx`.
* **`Editor\Ui\ToolState.Gizmo.cs` (new)** — `TransformTool`, `GizmoTarget`, `GizmoPhase`, `GizmoEdit`
  and the whole gizmo inside `ToolState`: the layout (world geometry sized from `GizmoMath.UnitsPerPixel`
  at the pivot's depth, R = 100 px, stroke = 2.5 px), the three tools' shapes, the triangle emission into
  `OverlayBatch.Gizmo` (ribbons, an 8-segment cone, camera-facing squares, 48-segment rings), the
  screen-space hover and hit test, and the drag maths with `Preview` / `Commit` / `Cancel`. It never
  touches `ModelEdit`.
* **`Editor\Ui\ToolState.cs`** — five hooks and nothing else: `RebuildOverlay` ends with `AddGizmo(batch)`;
  in `MeshMode` a left press first tries `BeginGizmoDrag` (true means the viewport neither picks a node nor
  orbits) and a right press cancels a running drag; `OnPointerMoved` feeds a running drag and otherwise
  only updates the hover (returning false, so the camera logic is untouched); `OnPointerReleased` commits;
  `Escape` cancels before the old Escape behaviour; `CancelTool()` cancels a drag, so a mode switch
  mid-drag puts the model back.
* **`Editor\Formats\SceneTransform.cs`** — `Transform(model, matrix, int? meshIndex)`: null is every mesh
  (the old behaviour, now delegating), otherwise only that mesh and the others pass through **by
  reference**. Normals go through the **inverse transpose** of the linear 3x3 (re-normalised), tangents
  and binormals through the linear part, both with the 1e-9 snap kept. For a rotation the inverse
  transpose is the rotation itself and for a uniform scale the re-normalisation drops the factor, so
  `transform.rotate` / `transform.scale` are unchanged to the vertex; a singular linear part falls back to
  the old column-normalised rule instead of throwing. `Rotate` / `Scale` keep their signatures.
* **`Editor\Viewport\OverlayBatch.cs`** — one new layer, `List<OverlayTriangle> Gizmo`.
* **`Editor\Viewport\BuildingViewport.Render.cs`** — `DrawOverlay` draws that layer last, blended, with
  the depth test off, through the existing `DrawTriangles` hook. Runs of one colour go up in a single
  dynamic buffer (5–8 draws instead of up to 386 one-triangle buffers per frame).
* **`Editor\Ui\EditorWindow.Mesh.cs`** — the window side: `TransformTool ActiveTool`,
  `SetTransformTool(tool)` (checks its dock toggle, unchecks the other two), `RefreshGizmo()` (the target
  rule), `HookGizmo()` (subscribes to the current `ToolState`'s `GizmoChanged`), `OnGizmoChanged` (the
  contract below), `_gizmoBase` and `_activeTool`. `ApplyModel(model, bool fit = true)` — `fit: false` for
  every gizmo edit, and it skips `RefreshGizmo` while a drag runs so the pivot cannot drift under the
  drag. Edit model and Edit nodes are now **exclusive** and both reset the tool to **Move** when switched
  on; `SelectMesh`, `LeaveMeshMode`, `OnBuildingLoaded` and `ResetModel` all keep the gizmo in step.
* **`Editor\Ui\EditorWindow.cs`** — the dock toggles only: the three fields become `ToggleButton`, and
  `BuildEditDock` builds them with `ImageButtons.Toggle` (same names, assets, `ModeButtonSize` /
  `ModeButtonWidth` boxes and tooltips) wired to `SetTransformTool`, with Move checked at start.
* **`Editor\Tests\BuildingEditorTests.cs`** — 63 → **65**: `transform.node` (a new two-box fixture:
  one node moves and the others pass by reference, the model bounds follow, a rotation about a node's own
  centre keeps that centre and swaps its X / Z extents, a (2,1,1) scale about a node's centre doubles only
  its X extent and keeps every box normal a unit axis vector, and a null index equals the whole-model
  transform vertex for vertex) and `gizmo.math` (the axis parameter, the plane hit, the screen-angle rule
  with its wrap and its away-from-viewer negation, the pivot-preserving matrices, the scale ratio and its
  clamp, the three snapping rules, the pixel scale and the two hit-test distances).
* **`Editor\Tests\UiSmokeTests.cs`** — `ui.mesh.transform` rewritten (see the verification section for
  what it drives) plus seven new private helpers (`SetSnap`, `AimAt`, `NodeBounds`, `GizmoHandle`,
  `GizmoPivot`, `Outward`, `TurnedCcw`, `DragGizmo`). `ui.mesh.select` needed three lookups changed from
  `Find<Button>` to `Find<ToggleButton>` for the dock's buttons, plus the assertions that Move is the only
  checked tool and that clicking the checked Move keeps it checked. No check added or removed.
* **`README.md`** — a new "The transform gizmo" section (tools, targets, the handles of each tool,
  the constant screen size and the ribbon rule, snapping, Escape / right-click, no undo yet, Save writes
  the transformed NMF) and the two Mesh-mode paragraphs updated (the toggles are exclusive; the dock's
  three buttons are exclusive toggles with Move as the default).
* **`docs\agent-work\ui-rounds\UI-R19-report.md`** — this report.

Nothing else was touched: not `ModelEdit.cs`, `BuildingScene.cs`, `BuildingViewport.cs`,
`ViewportCamera.cs`, `ViewportOverlay.cs`, `ImageButtons.cs`, `OverlayTheme.cs`, `EditorControls.cs`,
`EditorTheme.cs`, the NMF reader / writer, the converters, the assets, the csproj, `src\GuiInjector`,
`build.ps1`, `tools\`, `media_soviet`, `WorldOverhaul\assets`, `WorldOverhaul\bin`,
`WorldOverhaul\include` or `WorldOverhaul\*.exe`. No Git command, no package, no file deleted or renamed;
the editor exe, the game and the launcher were never started. The gizmo's colours are the constants of
Design 5; every other colour still comes from `EditorTheme` / `OverlayTheme` / `EditorControls`.

## The contract as implemented

```csharp
public enum TransformTool { Move, Rotate, Scale }
public sealed record GizmoTarget(int? MeshIndex, Vector3 Pivot);          // null = the whole model
public enum GizmoPhase { Preview, Commit, Cancel }
public readonly record struct GizmoEdit(Matrix4x4 Matrix, int? MeshIndex, GizmoPhase Phase);

public void SetGizmo(TransformTool tool, GizmoTarget? target);
public GizmoTarget? GizmoTarget { get; }
public TransformTool GizmoTool { get; }
public string? GizmoHover { get; }
public bool GizmoDragging { get; }
public IReadOnlyList<(string Handle, Vector2 Screen)> GizmoHandles { get; }
public event Action<GizmoEdit>? GizmoChanged;
```

`Matrix` is always the whole transform relative to the drag start, in the row-vector convention:
`CreateTranslation(delta)` for a move, `CreateTranslation(-pivot) * CreateFromAxisAngle(axis, angle) *
CreateTranslation(pivot)` for a rotation and the same sandwich with `CreateScale(sx, sy, sz)` for a scale.
The window keeps the model the drag started from (`_gizmoBase`, captured at the first `Preview`), applies
`SceneTransform.Transform(base, Matrix, MeshIndex)` on `Preview` and on `Commit` with
`ApplyModel(..., fit: false)`, restores the base on `Cancel`, and calls `SetGizmo` again afterwards so a
node's pivot follows its new centre. `ToolState` never touches `ModelEdit`.

Deviations from Design 3 and its neighbours, all of them named:

1. **`GizmoHandles` is computed on each read** (it builds the layout and projects it) rather than being
   cached when the overlay is rebuilt. A camera move does not rebuild the overlay, so a cached list would
   have gone stale between an orbit and a test's press.
2. **A drag that never moved commits as `Cancel`, not `Commit`.** Without that, clicking a handle would
   apply an identity transform, and since `SceneTransform.Transform` always returns a new instance the
   model would read as dirty after a plain click. `Preview` is likewise not raised while the matrix is
   still the identity.
3. **`SetGizmo` and `CancelTool` cancel a running drag** (raising `Cancel`, with `_gizmoDrag` cleared
   before the event so the window's own `RefreshGizmo` cannot recurse) instead of dropping it silently, so
   a mode switch or a toggle change mid-drag puts the model back.
4. **The `GizmoChanged` subscription is lazy.** Design 3 gives the window the job but the round's
   ownership rules limit `EditorWindow.cs` to the dock toggles and the `ApplyModel` fit parameter, and the
   tool state is built in `LoadSceneAsync` in that file. `HookGizmo()` in `EditorWindow.Mesh.cs`
   subscribes the first time `RefreshGizmo` sees a new `ToolState` (and unsubscribes from the previous
   one), which is always before a gizmo can exist, because a gizmo needs one of the two toggles.
5. **`ApplyModel` took the parameter**, not a sibling method — Design 3 allowed either.
6. **The axis hit test is the projected segment within 8 px alone** (Design 6's "the cone or cube square
   tested first" is moot: the cone is 0.06 R = 6 px wide and the cube 0.10 R = 10 px across, both inside
   that tolerance, and all axis handles share one priority class).
7. **Move's centre circle is tested as a disc** (`d ≤ 16 + 7 px`) rather than as a band around its
   outline, so a press anywhere inside it takes the screen-plane move, as Blender's does. The white ring
   of Rotate and Scale keeps the design's exact `|d − 1.2 R_px| ≤ 7 px` with 1.2 R_px = 120 px; that
   constant is safe because the ring faces the camera, so every point of it sits at the same depth and
   projects at the same scale. The three axis rings use the projected 48-point polyline as designed.
8. **The plane squares sit on the positive side of both their axes** (Design 5 fixed 0.35 R without a
   sign), so unlike Blender's they do not move to the camera-facing octant. See the risks.

## Verification (once, at the end, from `…\src\BuildingEditor`, PowerShell 7)

| # | Command | Exit | Result |
| --- | --- | --- | --- |
| 1 | `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | **Build succeeded. 0 Warning(s), 0 Error(s)** — no new warning of any kind |
| 2 | `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` | 0 | **65/65 checks, 0 failed, 0 skipped**, including `PASS transform.node` and `PASS gizmo.math` (the `plaza.obj: FAIL` line inside the passing `convert.official-tolerance` check is the known stale sample and does not touch the tally) |
| 3 | `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` | 0 | **38/38 checks, 0 failed, 0 skipped**; every `PASS ui.*` line, `TotalChecks` still 38 |

`ui.mesh.transform` now drives the gizmo the way a user would, through
`window.MouseDown / MouseMove / MouseUp` and `KeyPressQwerty(Escape)` at 1500x950, with the camera aimed
at the pivot so no floating card can swallow a press: Edit model gives `ActiveTool == Move`, a checked
`ToolMove`, an unchecked `EditNodes` and a target of the whole model at (0,0,0) with the seven handles
`X Y Z XY XZ YZ View`; an X-arrow drag of 60 px outwards moves the model along +X only (extents and the
Y / Z bounds unchanged within 1e-3 / 1e-4) and lights the dirty star and the Save button; the same drag
with Escape puts the model back and leaves it clean; with Snap on at 0.5 m the X shift is a multiple of
0.5; Rotate checks its own toggle, offers the three rings and the view ring but no plane squares and
draws a different triangle count; a counter-clockwise quarter arc on the Y ring swaps the card's Length
and Width (44.80 / 36.00 → 36.00 / 44.80); a Scale drag from the white ring's radius to twice it doubles
every extent within 4 %; `ResetModel` restores the loaded numbers and clears the star; Edit nodes then
unpresses Edit model, resets the tool to Move, shows no gizmo until `SelectMesh(2)` and then sits on node
2's centre, and a Z drag moves node 2 only (node 0's bounds are equal to the bit) with the selection and
the highlight intact and the pivot following the new centre; `RotateModel` / `ScaleModel` / `ResetModel`
still work on their own; and leaving Mesh mode clears the gizmo, both toggles and the gizmo layer.

## The sign convention the tests settled on

* Screen angle: `θ = atan2(-(y - cy), x - cx)`, i.e. **screen y flipped, so counter-clockwise on screen is
  positive**. A point above the projected pivot is +90°, to the right 0°, below −90°.
* Per event the difference `θ - θlast` is wrapped into **(−π, π]** and added to the drag's accumulated
  screen turn; the accumulated value (not the increment) is what is snapped, to 5° steps.
* The world angle is that accumulation, **negated when `Dot(axis, Camera.Forward) > 0`** — that is, when
  the handle's axis points away from the viewer. The white ring's axis is `-Camera.Forward`, so it is
  never negated.
* Consequence, which is the sentence `gizmo.math` is written from and which the code was then made to
  agree with: **a counter-clockwise drag while looking down an axis that points towards the viewer is a
  positive right-handed rotation about that axis.** The check proves both halves — the negation itself, and
  that with `Forward = (0,0,-1)` a +90° drag about +Z takes (1,0,0) to (0,1,0), i.e. screen-right to
  screen-up.
* In the editor's row-vector convention a positive rotation about +Y maps +X to −Z, which is exactly
  `SceneTransform.Rotate`'s documented "+90° about Y maps (x, y, z) to (z, y, −x)". Because the visible
  sign depends on where the camera stands, `ui.mesh.transform` asserts the swapped extents and allows
  either sense of the turn, as the brief asked.
* Move: `t` is the axis parameter of the pointer ray's closest point, `delta = (t − t0) · axis`, so
  dragging away from the pivot along the arrow's own projected direction is positive along that axis.
  Scale: `ratio = |pointer − pivotScreen| / |press − pivotScreen|` in pixels, clamped to [0.01, 100].

## Risks for Fable

1. **No undo of a transform** (Design 8, explicit). Ctrl+Z is the `building.ini` document's history, not
   the model's, so a committed drag can only be taken back with `ResetModel` — which is still API-only,
   with no button — or by reloading the building. Escape works during a drag only. This is the first thing
   the user will hit.
2. **Every preview rebuilds the transformed meshes.** For Edit model that is the whole model per pointer
   move: fine for the 360-triangle fixture, but a 15 000-triangle building allocates a full copy of every
   position and normal array on each event. Node drags only rebuild that node. If a heavy model feels
   sticky, the fix is to transform lazily or to throttle previews, not to change the contract.
3. **The plane squares always sit on the +X/+Y/+Z side of the pivot.** Blender mirrors them into the
   camera-facing octant; ours do not, so from the opposite side they read as being "inside" the model and
   can be hard to see (they are drawn on top, so they are still grabbable). One line per plane if the user
   objects.
4. **The gizmo always reads through the building** (depth test off, as designed) and is drawn at
   1.2 R = 120 px for the outer ring, so on a small node it covers a fair amount of model. While a drag
   runs only the dragged handle and the pivot dot are drawn, which keeps that case clean.
5. **Shallow angles flatten a ring into a line.** The axis-ring hit test is the distance to the projected
   polyline, so near edge-on both halves of one ring overlap and a press can grab the half behind the
   pivot; the rotation maths still behaves, but the highlight reads oddly. The rings are also tested in the
   order X, Y, Z, so where two projections cross within 7 px the earlier axis wins.
6. **A press only reaches the gizmo where the view is hit-testable.** The mode dock and the edit dock
   paint backgrounds, so a handle under one of those cards cannot be grabbed — worth remembering when the
   pivot sits near the top or bottom centre of the view (the smoke test aims the camera at the pivot for
   exactly this reason).
7. **The whole-model pivot is the world origin, not the model's centre.** That matches `RotateModel` /
   `ScaleModel` and where the game anchors the building, but it means a rotation of an off-centre model
   swings it through a wide arc, which can surprise. A node's pivot is its own bounds centre.
8. **A transform still moves the model only** — markers, connections and roads stay where they are, so a
   whole-model move separates the building from its `building.ini` objects. Native (read-only) buildings
   preview a transform but cannot save it. Both unchanged from before this round.
9. **Fable still has to check the look live.** The headless smoke test has no GL, so the drawing is only
   checked by the triangles in `OverlayBatch.Gizmo` (a count that changes with the tool). Colours, ribbon
   widths, the arrow heads and the per-colour batching in `DrawOverlay` have never been on a screen yet.
10. **Pre-existing and untouched:** `RefreshMeshCard` / `RefreshUndergroundRow` still carry names from the
    row era, and the rail helpers of `ToolState` still have no UI entry point.
