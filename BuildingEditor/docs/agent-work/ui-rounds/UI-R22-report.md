# UI-R22 report: the whole model rotates only in the floor plane

STATUS: **DONE**, verified. Debug build **0 errors / 0 warnings**, `--ui-smoke-test` **39/39, 0 failed,
0 skipped** (`TotalChecks` unchanged at 39 — the existing checks were extended, none added or removed).
Executor: Claude subagent (Opus), 2026-09-24. Both commands were run **once** and both were green first
time, so nothing had to be fixed or rerun. The self-test was not run, as the brief directs.

Built exactly the five Design items and nothing more: no new controls, no new shortcuts, no new files
besides this report. `GizmoMath.cs`, `ModelOrientation.cs`, `SpatialTransform.cs`, `SceneTransform.cs`,
`ToolState.cs`, `EditorWindow.cs`, `BuildingEditorTests.cs`, the assets, the csproj files and `build.ps1`
were not touched; in `ToolState.Gizmo.cs` only the `GizmoTarget` record and `AddRotateShapes` changed, and
in `EditorWindow.Mesh.cs` only `RefreshGizmo`. No Git command, no package change, nothing deleted or
renamed; `buildingEditor.exe`, the game and the launcher were never started.

## What was built, per Design item

**1. `GizmoTarget` says whether its rotation is yaw-only.** A fourth positional member with a default, so
no construction site outside `RefreshGizmo` changed:

```csharp
public sealed record GizmoTarget(int? MeshIndex, Vector3 Pivot,
    float MaxDown = float.PositiveInfinity, bool YawOnly = false);
```

Its doc paragraph names the rule and quotes the user ("Let's allow rotating the entire mesh only on the
floor plane", 2026-09-24): the target may only be turned about the vertical (file Y) through its pivot,
i.e. in the floor plane, the way a building is placed in the game. `RefreshGizmo` passes `YawOnly: true`
for the whole-model target and leaves the node target at the default, so a single node keeps its full
rotation; its doc comment gained a paragraph saying so.

**2. The whole model's Rotate gizmo is the one horizontal ring.** `AddRotateShapes` reads
`_gizmoTarget is { YawOnly: true }` once and then

* adds only the ring for axis index 1 — handle **"Y"**, file Y, the blue ring lying in the floor plane —
  at the same radius, stroke and colour as before (`continue` on the other two indices, so the shape
  itself is the same code), and
* skips `AddOuterRing`, because a turn about the view direction off the white ring would tilt the
  building.

Otherwise the method is untouched: a node still gets three rings plus the white one. Nothing else in the
tool needed a rule, exactly as the Design predicted — `GizmoHitTest`, `GizmoHover`, `ProjectGizmoHandles` /
`GizmoHandles`, `BeginGizmoDrag`, `MoveGizmoDrag` and `GizmoMatrixOf` all derive from the layout's shapes,
so the model's Rotate gizmo now offers the "Y" handle and nothing else, its drag maths is the same
`RotationAngle` / `RotateMatrix` pair it always was and the 5° snapping is unchanged. Move and Scale are
untouched for both targets (the Scale gizmo keeps its white ring, which is the uniform scale).

**3. The panel's Rotation row shows only Z° for the whole model.** `ShowTransformRow` gained one optional
parameter, `bool lastRowOnly = false`, which sets each row's **label and field** `IsVisible` inside the
existing loop (`bool visible = !lastRowOnly || i == 2;`). `RefreshTransformPanel`'s Rotate case passes
`lastRowOnly: target.YawOnly`; the Move ("Origin") and Scale ("Size") cases pass nothing, so the default
false puts both rows back — that is what undoes the hiding. All three `_transformShown` entries are still
written whether a row shows or not, and a hidden field's `Text` is still refreshed, so
`CommitTransformField` keeps reading a consistent triple and the hidden fields read "0.0" for the model at
all times. `CommitTransformField`'s Rotate case opens with the belt-and-braces guard

```csharp
if (target.YawOnly && index != 2) return;
```

before anything else in that case (the parse and the red border for an unparsable value still happen
first, as for every other field). Everything else in the commit path is unchanged: a typed Z° on the model
still builds `FromEuler((0, 0, typed))` → `Delta` → `MatrixAbout(pivot)` → `CommitTransform`, and the exact
asked orientation is still stored afterwards.

**4. No other behaviour changed.** The floor rule (`MaxDown`, `MaxDownOf`, `FloorOf` and the clamp in
`MoveGizmoDrag`), the origin (`OriginOf`), the shown axis order (`ToShown` / `ToFile`),
`ModelOrientation`, `SpatialTransform`, `SceneTransform`, undo / redo, the labels, the captions, Move and
Scale: all untouched.

**5. README.** "The transform gizmo": the Rotate bullet now says that for the whole model **only the
horizontal blue ring is drawn and offered**, with the user's sentence quoted, that the building turns in
the floor plane about the vertical through its origin the way it is placed in the game, that neither the
red nor the green ring nor the white one is there and why, and that a node keeps all four. The gap
sentence about unclamped rotations now reads "Rotations of a **node** are not clamped … which the whole
model can no longer do, since it only turns in the floor plane". "The transform panel": the Rotate bullet
now says the whole model shows **Z°** alone (its X° and Y° are always 0 and their rows are not shown),
a node X° / Y° / Z°. One more sentence in the same section had gone stale and was corrected to match: the
gimbal case is now "a **node** rolled ±90° about the depth axis (Y) — the whole model has no depth field to
type into, so it can never reach it".

## Changed paths and what they do now

* **`Editor\Ui\ToolState.Gizmo.cs`** — the `GizmoTarget` record's new `YawOnly` member with its doc
  paragraph, and `AddRotateShapes` (one `bool`, one `continue`, one `if` around `AddOuterRing`) with a
  rewritten doc comment. Nothing else in the file.
* **`Editor\Ui\EditorWindow.Mesh.cs`** — `RefreshGizmo` only: the whole-model target is built with
  `YawOnly: true`, the node target unchanged, plus a doc paragraph on the rule.
* **`Editor\Ui\EditorWindow.Transform.cs`** — `RefreshTransformPanel`'s Rotate case passes
  `lastRowOnly: target.YawOnly` (with a comment stating why X° and Y° are 0 by construction);
  `ShowTransformRow` takes `lastRowOnly` and sets label + field `IsVisible`, and now carries a doc
  comment; `CommitTransformField`'s Rotate case opens with the yaw-only guard. Move, Scale, the origin
  helpers, the formatting and the panel's construction are unchanged.
* **`Editor\Tests\UiSmokeTests.cs`** — `TotalChecks` still **39**, no check added or removed.
  * `ui.mesh.transform`: the model's Rotate handle loop is now "exactly one handle, **Y**" plus explicit
    absence of "X", "Z" and "View" (the plane-square assertion was kept); the Y-ring quarter turn, the
    snapping, the floor rule, the Escape, the Move and Scale sections are untouched. With Edit nodes on
    and node 2 selected, a new block switches to Rotate, asserts the node's gizmo offers "X", "Y", "Z"
    and "View", and switches back to Move before the drags that follow. The method's doc comment says
    which handle the model offers since this round.
  * `ui.mesh.panel`: for the model in Rotate — caption "Rotation" (unchanged), all three label texts
    (unchanged, the hidden ones keep their text), then `TransformLabel2` / `TransformField2` visible with
    label "Z°" and `TransformLabel0/1` / `TransformField0/1` asserted `IsVisible == false`. The typed
    quarter turn, the card's Length / Width swap, the one undo entry, the Undo / Redo and the typing back
    to 0 all stay on the model, and every "0.0" reading of X° and Y° through that stretch now comes off
    the **hidden** rows' `Text` (five such readings, plus the two after the gizmo ring turn and the three
    after the save). A new block switches the model to Move and to Scale and asserts rows 0, 1 and 2 are
    all visible again, then switches back to Rotate and asserts rows 0 and 1 are hidden once more. The
    Euler round trip (depth roll 90, then vertical 90, the quaternion gap, then zeroing the three fields)
    **moved to the node section**, where all three rows show, with the same assertions on node 2 — plus
    "the round trip turns node 2 only" and, at its end, an unwind of its four history entries so the
    single node turn that follows is still the one entry the later Undo takes back. The gizmo-ring check
    that reads ±90.0 on the third field stays on the model. The method's doc comment gained a paragraph
    on the round's rule.
  * Two checks had to move from field 0 to field **2** to stay on a visible row, with their assertions
    unchanged: "an invalid value only reddens the border" and "a field being typed in is never overwritten
    by a refresh". Reason in the risks below.
* **`README.md`** — as Design 5, plus the one stale gimbal sentence.
* **`docs\agent-work\ui-rounds\UI-R22-report.md`** — this report.

## Verification (from `…\src\BuildingEditor`, PowerShell 7)

| # | Command | Exit | Result |
| --- | --- | --- | --- |
| 1 | `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | **Build succeeded. 0 Warning(s), 0 Error(s)** |
| 2 | `dotnet run --project App\… -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` | 0 | **39/39 checks, 0 failed, 0 skipped** |

All code was written first, then one build, then one run of the smoke test; both were green the first
time, so nothing was rerun. The self-test was not run (the brief: none of its checks touch these files;
the publish gate runs it).

What the run proves beyond the behaviour it keeps: with Edit model on and Rotate chosen, `GizmoHandles`
holds exactly one entry and it is "Y" — no X ring, no Z ring, no white View ring — while the same gizmo on
node 2 still offers all four; the model's one ring still takes a real press and a snapped quarter-turn
drag through the window's input pipeline, still swaps the card's Length and Width, still carries the road
connection about the pivot and still swaps the dead square's extents; the panel shows "Rotation" with the
Z° row alone and the two horizontal rows hidden, label and field; a typed 90 on that row is still one undo
entry labelled "Rotate model", still undoes and redoes with its orientation, and typing 0 back restores
the loaded extents; the hidden rows keep reading "0.0" after every turn, after the gizmo drag and after
the save; switching the model to Move or Scale brings all three rows back and switching to Rotate hides
them again; a node still round-trips a depth roll plus a vertical turn through the gimbal with a
quaternion gap ≤ 1e-5 and comes back to its loaded extents when the three fields are zeroed; and
`ui.layout` still passes at 1500x950 and 1100x700 with the panel inside the view and overlapping nothing.

## Risks for Fable

1. **The single ring has never been seen on a real frame.** Headless has no GL, so the checks only prove
   which handles exist and that the one that does can be pressed and dragged. The blue ring lies in the
   **floor plane** at the building's bottom centre, which is exactly where the base geometry and the
   terrain decals are, so on a low camera it projects as a thin ellipse lying in the ground. Worth a live
   capture with Edit model + Rotate at a few camera pitches (near top-down, the default three-quarter
   view, and nearly edge-on) and on a building whose model sits far from the world origin.
2. **Edge-on there is now no fallback ring.** With the camera nearly in the floor plane the ring
   degenerates to a line: the hit test still finds it (polyline distance in pixels), but
   `GizmoMath.RotationAngle` divides the screen turn by the axis' alignment with the view, so an edge-on
   ring is a stiff, twitchy drag. Before this round the user could reach for the white View ring instead;
   that ring is gone for the model on purpose, so the way out is now to orbit the camera up first, or to
   type the angle in the panel. Nothing in the UI says so (no legend, no hint — "build exactly this and
   nothing more").
3. **The one-row panel's look is unmeasured.** `ui.layout` only ever sees the panel in Move, where all
   three rows show, so the one-row Rotation card has never been measured or captured. Note that the body
   Grid keeps its four `Auto` rows and its `RowSpacing = 4`: the two collapsed rows measure 0, but the
   spacing between definitions is likely still counted, so the card may show roughly 8 px of empty space
   below the "Rotation" caption. That is cosmetic and no change was made for it, since the brief asked
   for exactly the hiding.
4. **Two checks moved from field 0 to field 2.** "An invalid value only reddens the border" and "a field
   being typed in is never overwritten by a refresh" both drove `TransformField0`, which on the model in
   Rotate is now hidden. Avalonia will not focus an invisible control, so the focus check could not stay
   on it; and the Design's guard is a bare `return`, so a parse-valid value typed into a hidden row
   applies nothing **and leaves the border as it was** — it does not clear a red one — which is why the
   red-border check moved with it. Both now run on `TransformField2`, the model's only visible Rotation
   row, with the same assertions (unparsable → red, no entry, nothing changed; retyped valid → border
   back; a focused field keeps its half-typed text across a refresh; blurring an unchanged field applies
   nothing). Through the UI no hidden row can be given a red border at all, so the `return`-versus-`break`
   difference is theory only; say the word and it becomes a `break`, which would also normalise the
   hidden field.
5. **The model's non-vertical Euler path lost its coverage.** The gimbal round trip now runs on a node,
   because the model has no depth row to type into. The model's X° and Y° are 0.0 "by construction" only
   as long as nothing outside this UI records a non-vertical turn on it: `RotateModel` records no
   orientation, a save zeroes it, and undo / redo restore instances that carry yaw-only entries. If a
   later round ever gives the whole model a tilt (an importer, a fixup, a new API), the panel would
   silently hide a non-zero number and that round must bring the coverage back.
6. **`YawOnly` is part of the record's equality.** `SetGizmo` short circuits on `_gizmoTarget == target`,
   so a yaw-only target never compares equal to a free one. In practice every whole-model target is
   yaw-only and every node target is free, and `MeshIndex` already separates them, so nothing changes;
   but anything outside the editor constructing a `GizmoTarget` gets `YawOnly = false`, i.e. every axis,
   by default.
7. **Nothing stops a node from tilting the building.** The user asked for "the entire mesh" and that is
   what was narrowed; a single node can still be rolled about X or the depth axis, which can dip its
   corner below zero (rotations are not clamped) and leaves the building visibly crooked. The README now
   says the unclamped case is a node's. If the intent was "no tilt anywhere", that is a further round.
8. **A drag that presses nothing.** On the model in Rotate the two thirds of the old gizmo that are gone
   leave empty space where a press used to grab a ring: a press there now falls through to the viewport,
   which picks a node or orbits the camera. That is the correct consequence of the handle not existing,
   but it is a feel change worth one look.

## Fable's review (2026-09-24, after the report)

Accepted on the report and on live captures of the Debug build (`scratchpad\ui22-*.png`): with Edit
model and Rotate the gizmo is the one blue ring lying in the floor plane on the fixture's bottom centre,
readable under the upper slab at the default three-quarter view, and the panel reads "Rotation" with the
Z° row alone (`ui22-view-model.png`); with Edit nodes on `upper_slab` the four rings and the three fields
are back (`ui22-view-node.png`). Risk 1 is thereby looked at; risks 2, 7 and 8 are accepted as the direct
consequence of the rule and go into the known-gaps list.

Risk 3 was real and Fable fixed it: a collapsed Grid row still counts for `RowSpacing`, so the lone Z° row
sat 8 logical px lower under its caption than a first row sits (11 px on the 2176-px frame, measured
against the node's X° row). `ShowTransformRow` now drops the body grid to two row definitions while a
single row shows (`TransformRowsLastOnly`) and moves the third row's label and field up into row 1,
restoring the four rows (`TransformRowsAll`) and row 3 otherwise; the hidden rows' controls land on the
last row, where they measure nothing. Rebuilt Debug (0 warnings) and captured again:
`ui22-panel-model.png` has Z° at exactly the height of the node panel's X° (`ui22-panel-node.png`). The
publish gate's own run of the suites covers the change. Risk 4's `return` stays as it is (theory only).
