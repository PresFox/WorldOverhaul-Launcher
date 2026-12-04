# UI-R20b report: whole-model transforms carry the building.ini objects, undo, and the transform panel

STATUS: **DONE**, verified. Debug build **0 errors / 0 warnings**, `--self-test` **66/66**,
`--ui-smoke-test` **39/39** (`TotalChecks` 38 → 39, the new check is `ui.mesh.panel`). Executor:
Claude subagent (Opus), 2026-09-24. UI-R20a was merged into the real tree before the build step, so
the waiting rule never applied in the end.

Built exactly the Design section plus Fable's Design 7 correction of 13:35 (absolute rotation fields
kept per model instance, cleared only by a save) and nothing more: no lock or uniform toggles, no new
buttons, no new keyboard shortcuts.

## Changed paths and what they do now

* **`Editor\Ui\ToolState.Gizmo.cs`** — only the record and the three `GizmoChanged?.Invoke` sites, as
  the brief allows. `GizmoEdit` gained `Vector3 Axis = default, float Angle = 0f`; a Rotate drag fills
  them with the drag's world axis and signed radians (the same pair `GizmoMatrixOf` builds the matrix
  from), a Move and a Scale leave them at their defaults. Each Invoke site is an inline ternary on
  `drag.Tool == TransformTool.Rotate`; `CommitGizmoDrag` also got one local for its phase. Nothing
  else in `ToolState` changed.
* **`Editor\Ui\EditorWindow.Mesh.cs`** — Design 1, 2, 3, 5 and the orientation propagation:
  * `_gizmoDocBase` (the document a whole-model drag started from, captured at the first Preview
    **before** any `session.Preview(...)` call, so it is never a preview of itself).
  * `OnGizmoChanged` split into Cancel / Preview / Commit. Preview transforms `_gizmoBase` as before
    and then shows `session.Preview(SpatialTransform.Apply(_gizmoDocBase, matrix, KindOf(tool)))`.
    Cancel calls `session.EndPreview()` first and clears both bases. Commit calls `EndPreview()` and
    hands over to `CommitTransform` with `_gizmoBase` as the `before` model.
  * `CommitTransform(matrix, meshIndex, tool, label, before = null, rotation = null)` — the one path
    every committed transform takes, gizmo drag or panel field: transform, carry the orientation, show
    (`fit: false`), then ONE `session.Apply(next, label, null, modelBefore, modelAfter)` where `next`
    is `SpatialTransform.Apply(...)` for a whole-model transform and the current document for a node.
  * `KindOf(TransformTool)`, `TransformLabel(tool, meshIndex)` ("Move model" … "Scale node") and
    `RotationOf(GizmoEdit)` (the drag's turn as a quaternion; the white ring's `-Forward` axis counts
    like any other, per the correction).
  * `RestoreModel(SceneModel?)` — what an Undo / Redo shows: `SetCurrent` + `ApplyModel(fit: false)`,
    then the panel and the chrome. `RefreshGizmo` ends with `RefreshTransformPanel()`; `ApplyModel`
    calls it too, since `RefreshGizmo` is skipped while a drag runs. `ResetModel` and
    `OnBuildingLoaded` clear `_gizmoDocBase`.
* **`Editor\Ui\EditorWindow.Transform.cs` (new)** — the panel: `BuildTransformPanel`,
  `PlaceTransformPanel`, `RefreshTransformPanel(int? force)`, `ShowTransformRow`, `FormatTransform`,
  `TransformTargetBounds`, `OrientationKey`, `CommitTransformField`, `WithComponent`. A `Border` named
  `TransformPanel` (`Padding 8`, `CornerRadius 4`, left-top, `Margin (viewStrip.Bounds.Right + 12, 8,
  0, 0)`, recomputed on the strip's `Bounds` change and on `Host.SizeChanged`), `OverlayTheme.Apply`
  then `Background = EditorTheme.OverlayCardTranslucent`; a `Grid` `Auto,84` with
  `TransformCaption` spanning both columns over `TransformLabel0..2` / `TransformField0..2`
  (Width 84, FontSize 12, MinHeight 26, right-aligned content), row spacing 4.
* **`Editor\Ui\ModelOrientation.cs` (new, the correction's Design 7)** — a
  `ConditionalWeakTable<object, StrongBox<Quaternion>>` keyed by `SceneModel` / `SceneMesh`
  **instances** (the table uses reference identity, so the records' value equality does not interfere);
  a missing key is the identity. `Of`, `Set` (an identity is stored as no entry), `Carry(before, after,
  meshIndex, rotation)`, `Forget(model)` (the model and every mesh), `FromEuler(Vector3 degrees)` =
  `Concatenate(Concatenate(Rx, Ry), Rz)`, `ToEuler`, `Delta(from, to)` and `MatrixAbout(pivot, q)`.
* **`Editor\Ui\EditorTheme.cs`** — one token: `OverlayCardTranslucent = #80272B28`, the
  `OverlayCard` colour (`#E6272B28`) at 50 % alpha — same RGB `#272B28`, alpha `0x80` instead of
  `0xE6`.
* **`Editor\Ui\EditorWindow.cs`** — `_viewStrip` kept in a field by `BuildViewStrip`;
  `Host.AddControls(BuildTransformPanel())` after the edit dock; `UndoEdit` / `RedoEdit` are now
  `internal` and route the session's returned model through `RestoreModel`; `SaveBuilding` calls
  `ModelOrientation.Forget(edit.Current)` + `RefreshTransformPanel()` right after
  `edit.MarkSaved(edit.Current)`.
* **`Editor\Tests\UiSmokeTests.cs`** — `TotalChecks` 39, `ui.mesh.panel` registered after
  `ui.mesh.transform` (and added to the "editor never opened" list); `ui.mesh.transform` extended;
  `ui.layout` checks the panel; `DragGizmo` gained `Action? whileDragging` (run at the last pointer
  position with the drag still open) and a far better failure message; `AimAt` rewritten (see the
  deviations); new helpers `CheckTransformPanel`, `SetPanelField`, `PanelValue`, `PanelNumber`,
  `QuaternionGap`, `RoadConnection`, `ConnectionLines`, `SquareBounds`, `SquareLines`,
  `CaptionPoints`, `ChangedLines`.
* **`README.md`** — "The transform gizmo" gained the follow rule, the one-undo-step rule and the
  `ResetModel` note; a new "### The transform panel" section covers the position, the three modes,
  commit on Enter / focus loss, the invalid rules, and the absolute rotation fields with the gimbal
  rule and the save-zeroes-them rule.
* **`docs\agent-work\ui-rounds\UI-R20b-report.md`** — this report.

Nothing else was touched: not UI-R20a's files (`SpatialTransform.cs`, `MarkerModel.cs`,
`EditHistory.cs`, `EditorSession.cs`, `SpatialTransformTests.cs`, `HistoryTests.cs`,
`BuildingEditorTests.cs`), not `ToolState.cs`, `ModelEdit.cs`, `SceneTransform.cs`, `GizmoMath.cs`,
`OverlayTheme.cs`, `EditorControls.cs`, `ImageButtons.cs`, the viewport, the formats, the assets, the
csproj, `build.ps1`, `src\GuiInjector`, the game, the launcher, `tools\`, `media_soviet`,
`WorldOverhaul\assets`, `WorldOverhaul\bin`, `WorldOverhaul\include`, `WorldOverhaul\*.exe`. No Git
command, no package, nothing deleted or renamed; the editor exe, the game and the launcher were never
started. Every colour goes through `EditorTheme` (the fields set `Input` / `Text` / `InputBorder`
locally, because `OverlayTheme` restyles no `TextBox`; a local value also survives the Fluent hover
and focus states, which is what keeps the invalid red border visible while the field has focus).

## The contract as consumed

Taken exactly as written, no deviation:

```csharp
SpatialTransform.Apply(document, matrix, SpatialTransformKind.Move | Rotate | Scale)   // whole-model only
session.Preview(document) / session.EndPreview() / session.IsPreviewing
session.Apply(next, label, coalesceKey: null, modelBefore: …, modelAfter: …)
SceneModel? session.Undo() / session.Redo()
```

`KindOf`: Move → Move, Rotate → Rotate, Scale → Scale. A node commit passes `session.Document`
unchanged, so the document stays reference-equal and `session.IsDirty` is untouched while the entry is
still a normal undo step. `EditHistory.Push`'s `HistoryStep` / `UndoStep` / `RedoStep` are used only
through `EditorSession`.

## Deviations from the Design, all of them named

1. **No preview throttle.** Design 1 allowed "at most one document preview per 40 ms"; there is none —
   every pointer move of a whole-model drag runs one `SpatialTransform.Apply` on the drag's base
   document. A throttle needs a timer plus a flush of the last position to stay correct, and the
   simpler code makes the smoke test's "`IsPreviewing` is true and the dead square has already moved"
   guarantee unconditional. See risk 1.
2. **Design 7 is Fable's correction, not the brief's.** The rotation fields are the target's absolute
   orientation relative to the file, kept per instance in `ModelOrientation`; the brief's
   `_panelRotation` / `_panelRotationKey` / `NotePanelTarget` / white-ring exception and all its resets
   are gone. Nothing resets on a target change, a toggle, an undo, a redo or `ResetModel` — the
   restored instance carries its own entry (or none) — and only a save clears it.
3. **`ToEuler` derivation, for the record.** `FromEuler` is the row-vector product `Rx·Ry·Rz`, whose
   matrix is `M11 = cy·cz, M12 = cy·sz, M13 = -sy, M23 = sx·cy, M33 = cx·cy, M21 = sx·sy·cz - cx·sz,
   M22 = sx·sy·sz + cx·cz`. So `y = asin(-M13)`, and away from the gimbal `x = atan2(M23, M33)`,
   `z = atan2(M12, M11)`; at `|sin y| >= 0.999999` the rule is `x = 0`, `z = atan2(-M21, M22)`.
4. **Zeroing the rotation fields needs all three, not two.** The correction's check line said "typing
   Y '0' then X '0' brings the extents back". After Y 90 **and** X 90 the gimbal rule reports the
   triple as (0, 90, −90), so `ui.mesh.panel` zeroes Y, then X (already 0, a no-op) and then Z, and
   asserts the loaded extents are back within 1e-2. The quaternion round trip
   (`FromEuler(shown) ≈ FromEuler(90, 90, 0)`) is asserted separately, as the correction asked, with a
   gap of `1 - |dot|` at most 1e-5 (about 0.5°).
5. **The dead square's extents in `ui.mesh.transform`.** The brief quoted 44.80 / 36.00 → 36.00 /
   44.80 for the quarter turn; those are the *model's* numbers. The fixture's
   `$CONNECTIONS_ROAD_DEAD_SQUARE` is (−19, 21) / (19, −24.8), i.e. 38.00 × 45.80, so the check asserts
   that this pair swaps (within 0.05) instead.
6. **`AimAt` no longer aims at the view's middle** (smoke test only, and it is a real fix). The
   headless "no 3D preview" banner appears two seconds after the window opens, paints a background and
   takes every press over the centre of the view — which is exactly where `AimAt` used to put the
   gizmo. The extra work this round added to `ui.mesh.transform` pushed the check past that two-second
   mark, and the Scale white-ring press started landing on the banner's `TextBlock` (the new
   `DragGizmo` message says so in as many words). `AimAt` now walks the pivot to `(0.35 w, 0.72 h)` by
   panning the camera in its own screen plane (iterated, because perspective makes the correction
   non-linear) and asserts it landed within 6 px. That patch leaves about 60 px of clearance above the
   banner and below the mode dock for the 100 px gizmo. Without this the failure is a time bomb for any
   future centred press, not something this round introduced.
7. **Both mesh checks now end clean.** Every committed transform is a history entry, so
   `ui.mesh.transform` ends with `ResetToClean` + `ResetModel` (and one extra `UndoEdit` after the
   snapped drag, plus `ResetToClean` before the "Reset model clears the star" assertion, since the star
   now follows the session too). `ui.mesh.panel` restores the fixture copy's `building.ini` and `.nmf`
   from the real fixture after its save step and reloads the building, so the 27 checks after it see the
   pristine building they expect.

## Verification (from `…\src\BuildingEditor`, PowerShell 7)

| # | Command | Exit | Result |
| --- | --- | --- | --- |
| 1 | `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | **Build succeeded. 0 Warning(s), 0 Error(s)** |
| 2 | `dotnet run --project App\… -c Debug --no-build -- --self-test` | 0 | **66/66 checks, 0 failed, 0 skipped**, `PASS spatial.transform` among them (the `plaza.obj: FAIL` line inside the passing `convert.official-tolerance` is the known stale sample) |
| 3 | `dotnet run --project App\… -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` | 0 | **39/39 checks, 0 failed, 0 skipped** |

The first smoke run failed 3/39 (`ui.mesh.transform` on the banner, plus `ui.mesh.panel` and `ui.keys`
as cascades of the aborted drag leaving the mouse captured). One diagnostic run pinned it on the
banner, the `AimAt` fix above went in, and only the smoke suite was rerun, as the brief directs. The
self-test was rerun at the end so its number describes the tree as delivered. One `error CS0136` on the
first build (a shadowed local in `CommitTransformField`) was fixed before run 2.

What the run proves, beyond the UI-R19 behaviour it keeps:

* `ui.mesh.transform` — the committed X drag moves the connection's front and back, the dead square's
  two corners and both `$TEXT_CAPTION` points by exactly the model's X shift (1e-3), pushes exactly one
  entry labelled "Move model", leaves `session.IsDirty` and `!IsPreviewing`; mid-drag `IsPreviewing` is
  true, the previewed dead square has already moved and no entry exists yet; `UndoEdit` puts the model
  bounds, the connection (−19, 0, 14.5) and the clean title back, `RedoEdit` takes both forward,
  `UndoEdit` again is clean; Escape leaves the document byte-identical with no entry and no preview; the
  snapped Y-ring quarter turn keeps the connection's distance from the origin (1e-2) with its X and Z
  swapped up to sign and swaps the dead square's extents; the white-ring ×2 doubles the dead square's
  corners and rewrites **only** its two coordinate lines (so the connection is byte-identical); the node
  Z drag leaves the document untouched, pushes "Move node", and `UndoEdit` restores node 2's bounds and
  its highlight.
* `ui.mesh.panel` — hidden with no target; Center / X Y Z with the bounds centre; a typed X of 10 moves
  the model and the connection by the same delta as one "Move model" entry and reformats to "10.00";
  Size / Length Width Height reading 44.80 / 36.00 / 5.00; a typed Height of 10 changes no
  `building.ini` line at all; a typed Length of 89.60 doubles the Z extent and the dead square's z
  corners while the connection's lines stay byte-identical; Rotation / X° Y° Z° at "0.0"; a typed Y of
  90 swaps the card's Length and Width and reads 90.0 / 0.0 / 0.0; `UndoEdit` reads "0.0" again and
  `RedoEdit` "90.0"; a typed X of 90 round-trips through `FromEuler`; zeroing the three fields restores
  the loaded extents; "abc" only reddens the border (no entry, no change); a focused field keeps the
  text typed into it across an `ApplyModel`; the node target shows node 2's own centre and its own
  orientation, a typed node move and a typed node turn move node 2 alone under "Move node" / "Rotate
  node" while Edit model still reads "0.0"; a snapped Y-ring drag reads ±90.0 on Y; and `SaveBuilding`
  puts all three fields back to "0.0" while the card keeps the turned extents.
* `ui.layout` — with Edit model on, `TransformPanel` has a size, sits right of the Cut column, inside
  the view, and intersects neither the ViewStrip, the EditDock nor the ViewTopRow at 1500x950 or
  1100x700, and it hides again with the toggle.

## Risks for Fable

1. **Preview cost per pointer move.** Every pointer move of a whole-model drag re-reads and rewrites the
   whole `building.ini` (`SpatialTransform.Apply`) and, when roads moved, regenerates the graph block
   through `RoadsAnalysis.Commit`; each preview then re-derives markers, connections, assemblies and
   roads in `ToolState.Refresh` and recomputes the problems. The two_floor_test fixture is tiny, but a
   building with many roads and markers could feel sticky while dragging. The fix is a throttle in
   `OnGizmoChanged`'s Preview branch (the brief's 40 ms, flushing the last position on commit) — the
   contract does not need to change.
2. **The rotation fields' meaning.** They are absolute against the file on disk, not a running total,
   so the number does not always echo what was typed: past a ±90° Y turn the gimbal rule reports the X
   turn on Z with X at zero. Typing 90 twice on the same axis is a no-op (it already reads 90), which
   may read as "nothing happened" to the user; a *relative* nudge needs typing the sum. Fields read
   "0.0" for a model the file already holds turned — a save is what makes the current turn the new zero.
3. **`RotateModel` / `ScaleModel` do not update the orientation table.** They bypass `CommitTransform`
   (and the history, as before), so after one of them the panel still reads "0.0" for a turned model.
   Both are API-only with no control bound to them, and the tests use them exactly that way; if either
   ever gets a button, route it through `CommitTransform`.
4. **The orientation table is per instance.** An instance that leaves the history takes its entry with
   it (`ConditionalWeakTable`), which is what makes undo / redo / `ResetModel` correct without any
   resetting — but it also means any future code path that rebuilds a `SceneModel` outside
   `CommitTransform` (an import, a converter, a future "flatten" action) starts that model at identity.
5. **`ResetModel` is still outside the history** and does not move the `building.ini` objects back, so
   after a whole-model move it separates the model from its decals again. Undo is now the right way
   back; `ResetModel` remains API-only, which is a mismatch the user may notice if they reach for it.
6. **What the headless test cannot see.** The panel's look is entirely unchecked: the 50 % card over a
   live GL frame, whether the cream `TextBox` reads well on the dark band, the red invalid border, the
   right-aligned numbers, the 84 px field width, and whether 12 px right of the Cut column is where the
   user's orange rectangle actually was. The live decal preview under a drag has also never been on a
   screen. Worth one look with a building that has roads, since that is the path that regenerates the
   graph per pointer move.
7. **The banner will bite again.** Anything that presses near the middle of the 3D view in the smoke
   test will hit the headless "no 3D preview" banner once two seconds of the run have passed. `AimAt`
   now steers around it, but `BuildingViewportHost` is the real place to fix it (the banner could be
   `IsHitTestVisible = false`) — that file was out of this round's scope.
8. **UI-R20a's enclosing-rectangle rule shows through here.** A whole-model rotation that is not a
   multiple of 90° grows every dead square and rect marker to the box that encloses the turned
   rectangle; repeated odd-angle turns therefore grow the footprint monotonically. The smoke test only
   turns by 90°, so the growth is never exercised end to end.
