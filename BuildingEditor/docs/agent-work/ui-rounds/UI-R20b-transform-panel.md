# UI-R20b: whole-model transforms carry the building.ini objects, undo, and the transform panel (the UI half)

## Assignment
Executor: Claude subagent (Opus), 2026-09-24. Round UI-R20 is split across two subagents by file
ownership; this is the UI half. The pure half is UI-R20a (`UI-R20a-spatial-transform.md`), running
at the same time in a copy of the tree: it delivers `SpatialTransform`, the history and session
additions below. You code against the contract without seeing its code.
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
(the real tree; edits are accepted only here and only in the files listed under "Files and
ownership").
Baseline: no Git. The tree is as UI-R19 left it (published 12:58: Debug build 0 warnings,
`--self-test` 65/65, `--ui-smoke-test` 38/38). Read `UI-R19-transform-gizmo.md`,
`UI-R19-report.md` and `UI-R20a-spatial-transform.md` first.
Report path: docs\agent-work\ui-rounds\UI-R20b-report.md

**Waiting rule.** Write ALL your code first. At the build step, check that
`Editor\Objects\SpatialTransform.cs` exists and that `Editor\Ui\EditorSession.cs` has a `Preview`
method. If either is missing, UI-R20a has not been merged yet: write the report with
`STATUS: waiting for UI-R20a` (changed paths, what is coded, what is untested) and STOP. Fable
copies UI-R20a's files in and resumes you with "UI-R20a is in, continue at the build step".

## The user's request (2026-09-24 ~13:10, with a screenshot of the editor after a whole-model
## Move: the building moved, the grey dead-square plate and the road-connection decal stayed;
## an orange rectangle drawn at the top-left of the 3D view, right of the Cut column, marks
## where the menu goes)
"Make edit model move the building.ini objects along too. Also, let's add a transparant background
little menu there that gives the option to manually change center coordinates when moving, length,
width and height when scaling and degrees per axis when rotating. Also, when scaling, do scale
"structural" things on the model, but do not scale game objects like connections, vehicle stations,
routing points etc."

Build exactly the design below and nothing more: no extra buttons, no lock / uniform toggles, no
keyboard shortcuts beyond what exists. The user adds controls one round at a time.

## Today (after UI-R19)
- `Editor\Ui\ToolState.Gizmo.cs`: `TransformTool { Move, Rotate, Scale }`, `GizmoTarget(int?
  MeshIndex, Vector3 Pivot)`, `GizmoPhase { Preview, Commit, Cancel }`, `GizmoEdit(Matrix4x4
  Matrix, int? MeshIndex, GizmoPhase Phase)`, `SetGizmo`, `GizmoTarget`, `GizmoTool`,
  `GizmoHandles`, `GizmoDragging`, `event GizmoChanged`. `Matrix` is the WHOLE transform since the
  drag start (row-vector convention, file axes X across / Y up / Z depth); a Rotate drag knows its
  world `Axis` and signed `Angle` (radians, `GizmoDrag.Axis` / `.Angle`; the white ring's axis is
  `-Camera.Forward`); `GizmoMatrixOf(drag)` builds the matrix. `SetGizmo(tool, target)` cancels a
  running drag.
- `Editor\Ui\EditorWindow.Mesh.cs`: `_modelEdit` (`ModelEdit`: `Loaded`, `Current`,
  `SetCurrent`, `Reset`, `IsDirty` by reference), `_gizmoBase`, `OnGizmoChanged` (Preview / Commit
  → `SceneTransform.Transform(base, matrix, meshIndex)` + `ApplyModel(model, fit: false)`;
  Cancel → restore base), `RefreshGizmo()` (the target rule: Edit model → the whole model about the
  origin; Edit nodes + selection → that node about its bounds centre), `HookGizmo()`,
  `SetTransformTool`, `ActiveTool`, `ApplyModelEditing` / `ApplyNodeEditing`, `OnBuildingLoaded`,
  `LeaveMeshMode`, `RotateModel` / `ScaleModel` / `ResetModel`, `RefreshMeshCard`, `ModelStats`
  (Length = Z extent, Width = X, Height = Y — the game's naming, keep it), `ModelInfoFormat.Size`.
  `ApplyModel(model, fit)` re-frames the camera only with `fit: true` and skips `RefreshGizmo`
  while a drag runs.
- `Editor\Ui\EditorWindow.cs`: the floating cards over the view are added with
  `Host.AddControls(...)` (`BuildingViewportHost`; each card aligns itself): `BuildViewStrip()`
  (the Cut column, `Name = "ViewStrip"`, top-left, `Margin (10, 8, 0, 0)`, not kept in a field),
  `_viewTopRow` (Snap / Underground / Wireframe, top-right), `BuildModeDock()` (bottom centre),
  `BuildEditDock()` (`_editDock`, top centre, Move / Scale / Rotate toggles; `PlaceEditDock()`
  drops it under the top row when they would overlap; `RefreshEditDock()` shows it while Edit
  model or Edit nodes is on). `OverlayTheme.Apply(card)` gives a card the dark 90 % launcher band
  and the control scheme (`EditorTheme.OverlayCard`). `UndoEdit()` / `RedoEdit()` (private) call
  `_session.Undo()` / `Redo()`; `OnUndoRedoKeyDown` skips text boxes; `OnKeyDown`'s letter
  shortcuts run only while the viewport has keyboard focus; `UpdateChrome()` ORs
  `session.IsDirty` with `IsModelDirty` for the title star and the Save button; `SaveBuilding()`
  writes the transformed NMF while `IsModelDirty`; `OnSessionChanged()` refreshes the panels on
  every `Changed`.
- `Editor\Ui\InspectorField.cs` `Number(...)`: the numeric text-box pattern (commit on Enter and on
  focus loss; red `EditorTheme.DangerText` border while invalid). `Editor\Ui\EditorControls.cs`
  `Caption`, `Label`, `Vertical`, `Horizontal`; `EditorTheme` tokens (`BandTextBright`, `Input`,
  `InputBorder`, `DangerText`, `OverlayCard`).
- `Editor\Ui\EditorSession.cs`: `Document`, `Apply(next, label, coalesceKey)`, `Undo()`, `Redo()`
  (void today), `History` (`EditHistory`: `Labels`, `CanUndo`, `IsDirty`), `Changed`.
- `Editor\Tests\UiSmokeTests.cs`: `TotalChecks = 38`; `ui.mesh.transform` (`CheckMeshTransform`,
  drives the gizmo through `window.MouseDown / MouseMove / MouseUp`; helpers `SetSnap`, `AimAt`,
  `NodeBounds`, `GizmoHandle`, `GizmoPivot`, `Outward`, `TurnedCcw`, `DragGizmo`, `ResetToClean`,
  `ForceLayout`, `Find<T>(window, name)`, `Metres`); `ui.layout` (`CheckLayout`: card bounds and
  no-overlap at 1500x950 and 1100x700); `ui.mesh.select`; the Inspector checks show how a text box
  is edited and committed headlessly (grep `Arg_`). The fixture is a temp copy of the two-floor
  test building: `$CONNECTION_ROAD` (−19 0 14.5) / (−17 0 14.5), `$CONNECTIONS_ROAD_DEAD_SQUARE`
  (−19 21) / (19 −24.8), `$TEXT_CAPTION` (two points), no roads. Readers for assertions:
  `ConnectionModel.Parse(doc.Text.Texts)`, `AssemblyModel.Parse(doc.Text.Texts)`,
  `MarkerModel.MarkersFrom(doc, null, AssemblyModel.BuiltInLines(...))`.

## Contract delivered by UI-R20a (identical in its brief; code against it as written)
```csharp
namespace WorldOverhaul.BuildingEditor.Objects;

/// <summary>Which of the three whole-model transforms a document edit comes from (UI-R20).</summary>
public enum SpatialTransformKind { Move, Rotate, Scale }

public static class SpatialTransform
{
    /// <summary>Applies <paramref name="matrix"/> (row-vector convention, file axes, the WHOLE
    /// transform from the drag start) to every building.ini object that follows a
    /// <paramref name="kind"/> transform, rewriting only the coordinate lines that change, then
    /// regenerates the vehicle graph block when roads moved. Returns the same instance when
    /// nothing changes. Never throws for a malformed object: that object is left as it is.</summary>
    public static BuildingDocument Apply(BuildingDocument document, Matrix4x4 matrix, SpatialTransformKind kind);
}
```
The rule inside it (the user's third sentence, taken literally): Move and Rotate carry EVERY
building.ini spatial object (connections, dead squares and strips, every marker kind, road points;
the graph is regenerated). Scale carries only the dead squares and strips; connections, markers,
roads and the graph are left byte-identical.
```csharp
// Editor\Document\EditHistory.cs — additions; every existing member keeps its signature.
public sealed record HistoryStep(BuildingDocument Document, SceneModel? Model);
public void Push(BuildingDocument next, string label, string? coalesceKey = null,
                 SceneModel? modelBefore = null, SceneModel? modelAfter = null);
public HistoryStep UndoStep();   // (entry.Document, entry.ModelBefore)
public HistoryStep RedoStep();   // (entry.Document, entry.ModelAfter)

// Editor\Ui\EditorSession.cs — additions; every existing member keeps its signature.
public bool IsPreviewing { get; }
public void Preview(BuildingDocument document);   // transient Document, Changed raised, no history, IsDirty untouched
public void EndPreview();                          // drops it; Apply / Undo / Redo / ReplaceText / Save clear it first
public void Apply(BuildingDocument next, string label, string? coalesceKey = null,
                  SceneModel? modelBefore = null, SceneModel? modelAfter = null);
public SceneModel? Undo();   // was void: the model to show after stepping back, or null
public SceneModel? Redo();   // was void: the model to show after stepping forward, or null
```
A coalesced push keeps the first push's `modelBefore` and the latest `modelAfter`. A push whose
`next` is the current document instance (a node-only transform) is a normal entry: the document
stays reference-equal, `session.IsDirty` is unchanged, the model's dirty flag is yours.

## Design (Fable's decisions)
1. **The document follows a whole-model drag** (`OnGizmoChanged`, `MeshIndex == null`, a
   session present). `_gizmoDocBase ??= session.Document` is captured at the first Preview — before
   any `Preview(...)` call, so it is the real document, never a preview. Preview:
   `session.Preview(SpatialTransform.Apply(_gizmoDocBase, edit.Matrix, KindOf(_activeTool)))`
   (it is fine to throttle this to at most one document preview per 40 ms, as long as the last
   pointer position is previewed; the model preview stays per pointer move). Commit:
   `session.EndPreview()`, then ONE `session.Apply(SpatialTransform.Apply(_gizmoDocBase, matrix,
   kind), label, null, modelBefore: _gizmoBase, modelAfter: transformed)` with the label "Move
   model" / "Rotate model" / "Scale model"; then clear both bases and `RefreshGizmo()`. Cancel:
   `session.EndPreview()`, restore the model as today, clear both bases. `KindOf`: Move → Move,
   Rotate → Rotate, Scale → Scale.
2. **A node drag is undoable too** (`MeshIndex != null`): no document change, but Commit pushes
   `session.Apply(session.Document, "Move node" / "Rotate node" / "Scale node", null, _gizmoBase,
   transformed)`. So every committed transform is one entry of the one undo stack.
3. **Undo / Redo restore the model.** `UndoEdit()` / `RedoEdit()` (make them `internal` for the
   tests): `var model = _session.Undo();` (or `Redo()`), and when it is not null and `_modelEdit`
   exists: `_modelEdit.SetCurrent(model); ApplyModel(model, fit: false);` — no camera re-frame; the
   gizmo pivot follows through `ApplyModel`. The title star clears by itself when the restored
   instance is the loaded one (`ModelEdit.IsDirty` is by reference). Also reset the panel's
   rotation fields to 0 (Design 6) and refresh the panel. A gizmo drag never runs during an undo,
   so no base needs clearing.
4. **`GizmoEdit` gains the drag's rotation**: `public readonly record struct GizmoEdit(Matrix4x4
   Matrix, int? MeshIndex, GizmoPhase Phase, Vector3 Axis = default, float Angle = 0f)` — for a
   Rotate drag `Axis` is the drag's world axis and `Angle` its signed radians (the same values
   `GizmoMatrixOf` uses); default for Move and Scale. `ToolState.Gizmo.cs` changes only in the
   three `GizmoChanged?.Invoke` sites and the record. Nothing else in `ToolState` changes.
5. **One commit path for the gizmo and the panel.** Factor `CommitTransform(Matrix4x4 matrix,
   int? meshIndex, TransformTool tool, string label)` in `EditorWindow.Mesh.cs`: `before =
   _modelEdit.Current; transformed = SceneTransform.Transform(before, matrix, meshIndex);
   SetCurrent; ApplyModel(transformed, fit: false);` then the session push of Design 1 / 2 with
   `before` / `transformed`; the gizmo's Commit calls it with `_gizmoBase` as `before` (the drag's
   base, not `Current`) — pass `before` as a parameter. `ResetModel` stays as it is.
6. **The transform panel** (the user's second sentence), a new partial
   `Editor\Ui\EditorWindow.Transform.cs`:
   - A `Border` named `TransformPanel`, added with `Host.AddControls`, `HorizontalAlignment.Left`,
     `VerticalAlignment.Top`, `Padding 8`, `CornerRadius 4`, `Margin (left, 8, 0, 0)` where `left`
     = the ViewStrip card's `Bounds.Right + 12` (keep the strip in a field `_viewStrip`; recompute
     on its `Bounds` change and on `Host.SizeChanged`, as `PlaceEditDock` does). "Transparent
     background": `OverlayTheme.Apply(card)` for the control scheme, then `card.Background =
     EditorTheme.OverlayCardTranslucent` — ONE new token in `EditorTheme.cs`: the `OverlayCard`
     colour at 50 % alpha (say the hex in the report).
   - Content, a `Grid` with columns `Auto,84` and four rows: a caption `TextBlock` named
     `TransformCaption` (FontSize 11, `EditorTheme.BandTextBright`, SemiBold) spanning both
     columns, then three rows of a label (`TransformLabel0..2`, FontSize 11, `BandTextBright`,
     right-aligned, `Margin (0,0,6,0)`) and a `TextBox` (`TransformField0..2`, Width 84, FontSize
     12, MinHeight 26, `HorizontalContentAlignment.Right`). Row spacing 4.
   - Per tool: Move → caption "Center", labels "X", "Y", "Z" (file axes, the gizmo's colours'
     names), values = the target's bounds centre in metres ("0.00", invariant): the whole model's
     `Bounds.Center` or the selected node's. Scale → caption "Size", labels "Length", "Width",
     "Height", values = the target's extents in the card's naming (Length = Z, Width = X,
     Height = Y). Rotate → caption "Rotation", labels "X°", "Y°", "Z°", values in degrees
     ("0.0", invariant) from the session state of Design 7.
   - Visible exactly while the gizmo has a target (`_toolState?.GizmoTarget != null`) in Mesh
     mode; hidden otherwise. Refresh (`RefreshTransformPanel()`) from the end of `RefreshGizmo`,
     from `ApplyModel`, from `SetTransformTool` and from undo / redo; never overwrite the text of
     a field that has keyboard focus (the user may be typing while a preview runs).
   - Commit on Enter and on focus loss (the `InspectorField.Number` pattern). Parse with
     `float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, …)`. Invalid (not
     finite, unparsable, or for Size ≤ 0 or a ratio to the current extent outside [0.01, 100], or
     a current extent of 0) → red `EditorTheme.DangerText` border, nothing applied, no history
     entry; a value equal to the shown one within 1e-4 m / 1e-3° → nothing (no entry); otherwise
     apply through `CommitTransform` and reformat the field:
     - Center X = v → `Matrix4x4.CreateTranslation(v − centre.X, 0, 0)` (Y, Z alike), label
       "Move model" / "Move node".
     - Size Length = v → `sz = v / extent.Z`, `GizmoMath.ScaleMatrix(pivot, new Vector3(1, 1,
       sz))` where `pivot` is the gizmo target's pivot (the origin for the model, the node's
       centre for a node — the same pivot the gizmo scales about); Width scales X, Height scales
       Y; label "Scale model" / "Scale node".
     - Rotation X° = v → `delta = v − current.X` degrees, `GizmoMath.RotateMatrix(pivot,
       Vector3.UnitX, delta · π / 180)` (right-handed about +axis, the gizmo's convention: +90°
       about Y maps +X to −Z); then `current.X = v`; label "Rotate model" / "Rotate node".
   - No snapping of typed values.
7. **The rotation fields' state** (`Vector3 _panelRotation`, degrees): the turns applied about
   the world axes since the current target was set. A committed Rotate drag about a world axis
   adds its `Angle` (degrees) to that axis's component (the white ring's axis is not a world axis:
   it adds nothing — say so in the README); a field edit sets its component. Reset to zero when
   the target changes (Edit model / Edit nodes switched, the selected node changes, a building
   loads, `ResetModel`) and on undo / redo. Say in the README that mixed-axis sequences do not
   commute, so the fields are the sums of the turns applied, not an absolute orientation.
8. **Everything else stays**: the gizmo's maths and look, the Edit model / Edit nodes exclusivity,
   Move as the default, the cards, `RotateModel` / `ScaleModel` / `ResetModel` (tests use them;
   they do not push history — leave them), the NMF write-back on Save.

## Done when
- UI-R20b-A Design 1, 2, 3, 4, 5 in `EditorWindow.Mesh.cs`, `EditorWindow.cs` and
  `ToolState.Gizmo.cs`.
- UI-R20b-B the panel, Design 6 and 7, in `EditorWindow.Transform.cs` (+ the one token in
  `EditorTheme.cs`, the `_viewStrip` field and the `AddControls` call in `EditorWindow.cs`).
- UI-R20b-C `ui.mesh.transform` extended (`CheckMeshTransform`): after the committed X-arrow
  drag with Edit model on — the fixture's `$CONNECTION_ROAD` front and back moved by the same X
  shift as the model (1e-3), the dead square's two corners too, the `$TEXT_CAPTION` points too,
  `session.History.Labels[0] == "Move model"` and the label count grew by exactly one,
  `session.IsDirty`, `!session.IsPreviewing`; then `UndoEdit()` → the model bounds back to the
  loaded ones (1e-4), `!IsModelDirty`, the connection back at (−19, 0, 14.5), the title clean;
  `RedoEdit()` → the model and the connection forward again; `UndoEdit()` again before the next
  step. Escape mid-drag → the document unchanged, no new label, `!session.IsPreviewing`. During a
  drag (between a `MouseMove` and the `MouseUp`, inside a variant of `DragGizmo` or by calling
  the steps directly) `session.IsPreviewing` is true and the dead square in `session.Document`
  has already moved. The Y-ring quarter turn (Snap on) → the connection front rotated: its
  distance from the origin preserved (1e-2) and its X / Z swapped up to sign; the dead square's
  bounds swapped their extents (44.80 / 36.00 → 36.00 / 44.80 within 0.05). The View-ring scale ×2
  → the dead square's corners doubled (2 %) while the connection's lines are byte-identical to
  the input. The node Z-drag (Edit nodes, mesh 2) → the document's text unchanged,
  `Labels[0] == "Move node"`, `UndoEdit()` restores node 2's bounds and the highlight.
  `ResetModel()` where the check already calls it (keep those calls; note they do not push
  history).
- UI-R20b-D a new check `ui.mesh.panel` (`TotalChecks` 38 → 39) after `ui.mesh.transform`:
  Mesh mode at 1500x950; no panel while neither toggle is on (`TransformPanel` invisible);
  `SetModelEditing(true)` → visible, caption "Center", labels X / Y / Z, the three fields show the
  model's bounds centre formatted with "0.00"; set field 0 to "10" and commit with Enter (the
  Inspector pattern) → the model's bounds centre X is 10 (1e-3), Y / Z unchanged, the connection
  front moved by the same delta, `Labels[0] == "Move model"`; `SetTransformTool(Scale)` → caption
  "Size", labels Length / Width / Height, values 44.80 / 36.00 / 5.00 (the loaded model's; do this
  on a clean model — `ResetModel` + `UndoEdit` as needed); set Height to "10" → extent.Y == 10
  (1e-3), X / Z unchanged, the connection's lines byte-identical, the dead square unchanged (a Y
  scale leaves it); set Length to "89.60" → extent.Z doubled and the dead square's Z corners
  doubled (1e-2), the connection unchanged; `SetTransformTool(Rotate)` → caption "Rotation",
  labels X° / Y° / Z°, values "0.0"; set Y to "90" → the card's Length and Width swapped and
  field 1 reads "90.0"; set Y to "0" → back to the previous numbers (1e-2) and "0.0"; set X to
  "abc" → red border (`BorderBrush == EditorTheme.DangerText`), no new label, the model unchanged;
  a focused field is not overwritten by a refresh (focus field 0, type, trigger `ApplyModel` via a
  gizmo drag or `RotateModel`, the text you typed is still there — then blur it without applying
  by restoring its text); `SetNodeEditing(true)` + `SelectMesh(2)` → the panel shows node 2's
  centre; `SetTransformTool(Move)`, set X to centre.X + 5 → only node 2 moved (node 0's bounds
  unchanged), `Labels[0] == "Move node"`, `UndoEdit()` → node 2 back; `SetNodeEditing(false)` →
  hidden; `SetMode(Building)` → hidden. Finish with `ResetToClean`-style cleanup so the later
  checks see a clean session (the checks run in file order; put yours where it cannot disturb the
  screenshots, i.e. right after `ui.mesh.transform`).
- UI-R20b-E `ui.layout`: with Edit model on, the panel's bounds intersect neither the ViewStrip,
  the EditDock nor the ViewTopRow at 1500x950 and at 1100x700; the panel's right edge stays
  inside the view.
- UI-R20b-F README: in "The transform gizmo" — what follows a whole-model transform (the rule),
  that every committed transform is one undo entry that restores the model too, the panel
  (position, the three modes, commit on Enter / focus loss, the rotation fields' meaning and the
  white-ring exception), and that `ResetModel` remains API-only and outside the history.
- UI-R20b-G Verification ONCE at the end, from the working directory: write all code first, apply
  the waiting rule, then `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` (0
  errors, no new warnings);
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
  (66/66 once UI-R20a is in; the `plaza.obj: FAIL` line inside `convert.official-tolerance` is a
  known stale sample);
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
  (39/39). Fix what fails, rerun only the failing suite. The headless smoke test has no GL; Fable
  checks the look live. Then write the report.

## Files and ownership
May change: `Editor\Ui\EditorWindow.cs`, `Editor\Ui\EditorWindow.Mesh.cs`,
`Editor\Ui\ToolState.Gizmo.cs` (the record and the three Invoke sites only),
`Editor\Ui\EditorTheme.cs` (the one token only), `Editor\Tests\UiSmokeTests.cs`, `README.md`; may
create `Editor\Ui\EditorWindow.Transform.cs` and the report. Nothing else — in particular NOT
UI-R20a's files: `Editor\Objects\SpatialTransform.cs`, `Editor\Objects\MarkerModel.cs`,
`Editor\Document\EditHistory.cs`, `Editor\Ui\EditorSession.cs`,
`Editor\Tests\SpatialTransformTests.cs`, `Editor\Tests\HistoryTests.cs`,
`Editor\Tests\BuildingEditorTests.cs` (if the build needs them and they are absent, the waiting
rule applies; never write stubs for them). Not `ToolState.cs`, `ModelEdit.cs`, `SceneTransform.cs`,
`GizmoMath.cs`, `OverlayTheme.cs`, `EditorControls.cs`, `ImageButtons.cs`, the viewport, the
formats, the assets, the csproj, `build.ps1`, `src\GuiInjector`, the game, the launcher, `tools\`,
`media_soviet`, `WorldOverhaul\assets`, `WorldOverhaul\bin`, `WorldOverhaul\include`,
`WorldOverhaul\*.exe`. Do not start the editor exe interactively, the game or the launcher (a
`buildingEditor.exe` the user left running is theirs; never touch it); no Git commands; no new
packages; never delete or rename a file. Every UI colour through `EditorTheme` / `EditorControls` /
`OverlayTheme`.

## Corrections (the user, 2026-09-24 13:35, sent to the executor mid-round)
"No, keep those values absolute, only reset them after saving the file." Design 7 is replaced:
the rotation fields are the target's orientation relative to the file on disk — Euler XYZ
degrees (X applied first, then Y, then Z, about the world axes) of a quaternion kept per
`SceneModel` / `SceneMesh` INSTANCE in a `ConditionalWeakTable` (new `Editor\Ui\ModelOrientation.cs`;
a missing key is the identity, so the loaded model, the saved model and every untouched node read
0.0, and undo / redo / ResetModel restore the right values by themselves because the restored
instance carries its own entry). `CommitTransform` propagates it (`Quaternion.Concatenate(current,
q)` for the model and every mesh on a whole-model rotate, for the one mesh on a node rotate; copies
for Move / Scale; the white ring's axis included). Editing a field applies
`Concatenate(Inverse(current), FromEuler(typed))` about the pivot and stores the typed orientation
exactly. Only a save zeroes the fields (`SaveBuilding` drops the saved instances' entries). Gimbal
rule at |sin y| ≈ 1: x = 0. The panel also needs no reset on target change any more. Tests adjusted
accordingly (see the message in the report).

## Required return
The report at the report path and as the final answer: STATUS (`DONE` or `waiting for UI-R20a`),
changed paths with behaviour, the contract as consumed (any deviation from the Design named), the
three verification commands with exit status and result, and risks for Fable (preview cost per
pointer move on a large ini, the rotation fields' meaning, anything the headless test cannot see).
