# UI-R22: the whole model rotates only in the floor plane

The user's message (2026-09-24, ~15:45): **"Let's allow rotating the entire mesh only on the floor
plane"**. Read as: while **Edit model** is on, the building can only be turned about the vertical axis
through its origin — a rotation in the floor plane, the way a building is placed in the game. A single
node under **Edit nodes** keeps its full rotation ("the entire mesh" is the whole model). Build exactly
this and nothing more; no new controls, no new shortcuts, no new files besides the report.

Read first: `README.md` sections "The transform gizmo" and "The transform panel";
`docs\agent-work\ui-rounds\UI-R21-origin-and-axes.md` and `UI-R21-report.md` (the origin, the shown
axis order X across / Y depth / Z up, the Euler order X → depth → vertical last, the floor rule);
`Editor\Ui\ToolState.Gizmo.cs` (`GizmoTarget`, `BuildGizmoLayout`, `AddRotateShapes`, `AddOuterRing`,
`GizmoHitTest`, `GizmoHandles`); `Editor\Ui\EditorWindow.Mesh.cs` (`RefreshGizmo`);
`Editor\Ui\EditorWindow.Transform.cs` (`RefreshTransformPanel`, `ShowTransformRow`,
`CommitTransformField`); `Editor\Ui\ModelOrientation.cs` (`FromEuler` / `ToEuler`);
`Editor\Tests\UiSmokeTests.cs` checks `ui.mesh.transform` and `ui.mesh.panel`.

Facts you can rely on: the gizmo's handle names are FILE axes — "X" is file X (red), "Y" is file Y, the
VERTICAL (blue), "Z" is file Z, the depth (green), "View" is the white ring facing the camera
(`GizmoAxis(i)`, `GizmoAxisNames`, `GizmoAxisColor`). The panel shows the vertical LAST: its Rotation
row is X° (about file X), Y° (about file Z, depth), Z° (about file Y, up). A pure vertical turn reads
back through `ToEuler` as (0, 0, c) exactly, so the model's X° and Y° are 0.0 whenever only vertical
turns have ever been applied to it — which this round makes the only possibility through the UI
(`RotateModel` is API-only and records no orientation; a save resets the orientation; undo / redo
restore instances that carry yaw-only entries).

## Design

1. **`GizmoTarget` says whether its rotation is yaw-only.** In `Editor\Ui\ToolState.Gizmo.cs`:

   ```csharp
   public sealed record GizmoTarget(int? MeshIndex, Vector3 Pivot,
       float MaxDown = float.PositiveInfinity, bool YawOnly = false);
   ```

   Doc comment: `YawOnly` = the target may only be turned about the vertical (file Y) through its
   pivot, i.e. in the floor plane — the user's request of 2026-09-24, "Let's allow rotating the entire
   mesh only on the floor plane". A fourth positional member with a default, so no construction site
   outside `RefreshGizmo` changes. In `EditorWindow.Mesh.cs` `RefreshGizmo` passes `YawOnly: true` for
   the whole-model target and leaves the node target at the default.

2. **The whole model's Rotate gizmo is the one horizontal ring.** `AddRotateShapes`: when
   `_gizmoTarget` is `YawOnly`, add only the ring for axis index 1 (handle "Y", file Y, the blue ring
   lying in the floor plane, same radius / stroke / colour as today) and do NOT add the outer white
   "View" ring (a view-axis turn would tilt the building). Otherwise the method is unchanged (three
   rings + the white ring). Because `GizmoHitTest`, `GizmoHover` and `GizmoHandles` all derive from
   the layout's shapes, nothing else in the tool needs a rule: the model's Rotate gizmo offers exactly
   the "Y" handle, the drag maths for that ring is what it was, snapping (5°) is unchanged. Move and
   Scale gizmos are unchanged for both targets.

3. **The panel's Rotation row shows only Z° for the whole model.** In `EditorWindow.Transform.cs`
   `RefreshTransformPanel`, the Rotate case for a `YawOnly` target shows the caption "Rotation" and
   ONLY the third row (label "Z°" + its field); rows 0 and 1 (label and field) get `IsVisible = false`.
   For a node all three rows show as today. The Move ("Origin") and Scale ("Size") rows always show all
   three rows again (they must undo the hiding). Implement it as one optional parameter of
   `ShowTransformRow` (for example `bool lastRowOnly = false`) that sets each row's label and field
   `IsVisible`; `_transformShown[0..2]` are still all set (the hidden ones to the target's X° / Y°,
   which are 0.0), so `CommitTransformField` keeps reading a consistent triple. In
   `CommitTransformField`'s Rotate case add the guard `if (target.YawOnly && index != 2) return;`
   before anything else (the rows are hidden, so this is belt and braces against a stale Enter).
   Everything else in the commit path is unchanged: a typed Z° on the model builds
   `FromEuler((0, 0, typed))`, `Delta`, `MatrixAbout(pivot)` → `CommitTransform` as today.

4. **No other behaviour changes.** The floor rule (`MaxDown`, `FloorOf`), the origin, the axis order,
   `ModelOrientation`, `SpatialTransform`, undo / redo, the labels, Move and Scale: untouched.

5. **README.** "The transform gizmo", the Rotate bullet: for the whole model only the horizontal blue
   ring is drawn and offered — the building turns in the floor plane about the vertical through its
   origin (quote the user's sentence); a node keeps its three rings and the white ring. The gap
   sentence about unclamped rotations pushing a corner below zero now applies to nodes only, say so.
   "The transform panel", the Rotate bullet: the whole model shows **Z°** only (its X° and Y° are
   always 0), a node shows X° / Y° / Z°.

## Files and ownership

You may edit ONLY: `Editor\Ui\ToolState.Gizmo.cs` (the record and `AddRotateShapes`, nothing else),
`Editor\Ui\EditorWindow.Mesh.cs` (`RefreshGizmo` only), `Editor\Ui\EditorWindow.Transform.cs`,
`Editor\Tests\UiSmokeTests.cs`, `README.md`, and the new report
`docs\agent-work\ui-rounds\UI-R22-report.md`. Do not touch `GizmoMath.cs`, `ModelOrientation.cs`,
`SpatialTransform.cs`, `ToolState.cs`, `EditorWindow.cs`, `BuildingEditorTests.cs`, the assets, the
csproj files or `build.ps1`. Never write under `media_soviet\`, `WorldOverhaul\assets\`,
`src\GuiInjector\` or `tools\_retired\`; the smoke test keeps running on its own temp copy of the
fixture. No Git commands, no package changes, nothing deleted or renamed. Do not start
`buildingEditor.exe`, the game or the launcher.

## Tests (`Editor\Tests\UiSmokeTests.cs`; `TotalChecks` stays 39 — extend the existing checks)

* `ui.mesh.transform`: with Edit model on and the Rotate tool, `tool.GizmoHandles` offers EXACTLY one
  handle, "Y" — assert "X", "Z" and "View" are absent (today's loop at about line 1373 expects all
  four; change it). The existing Y-ring quarter turn on the model stays as it is. With Edit nodes on
  and a node selected, assert the Rotate gizmo offers "X", "Y", "Z" and "View" (add it to the node
  section if it is not already asserted there).
* `ui.mesh.panel`: for the model in Rotate — caption "Rotation"; `TransformLabel2` reads "Z°" and is
  visible with `TransformField2`; `TransformLabel0/1` and `TransformField0/1` have `IsVisible == false`;
  the typed quarter turn on the third field works as today and the extents swap; after every model
  rotation in the check `_transformShown`-equivalent readings of X° / Y° are "0.0" (read the hidden
  fields' `Text`). The Euler round trip that today types 90 into field 1 (a depth roll) and 90 into
  field 2 on the MODEL (about line 1947) must MOVE to the node section, where all three rows are
  visible, with the same assertions on the node. Switching to Move or Scale on the model shows all three
  rows again (assert `IsVisible` of rows 0 and 1 after the switch). The gizmo-ring check that reads
  ±90.0 on the third field stays on the model.
* Keep every other check as it is. If `ui.layout` measures the panel, the one-row panel is shorter,
  which changes nothing it asserts; do not loosen any assertion.

## Verification (from `…\src\BuildingEditor`, PowerShell 7) — write ALL code first, then one build,
then one run of each suite listed here; fix; rerun only what failed

1. `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` → 0 errors, 0 warnings.
2. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
   → 39/39.

The self-test is not needed (none of its checks touch these files; the publish gate runs it).

## Report — `docs\agent-work\ui-rounds\UI-R22-report.md`

STATUS (DONE / BLOCKED / waiting) first; what was built against each Design item; changed paths and what
they do now; the verification table (command, exit code, result) with the exact check counts; risks for
Fable, including anything the headless test cannot see (the single ring on a real frame is looked at by
Fable's live capture).
