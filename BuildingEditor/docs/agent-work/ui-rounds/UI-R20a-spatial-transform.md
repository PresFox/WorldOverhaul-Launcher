# UI-R20a: the building.ini objects follow a whole-model transform (the pure half)

## Assignment
Executor: Claude subagent (Opus), 2026-09-24. Round UI-R20 is split across two subagents by file
ownership; this is the pure half (documents, history, session). The UI half is UI-R20b
(`UI-R20b-transform-panel.md`), running at the same time in the real tree.
Working directory (a COPY of the editor tree, yours alone):
C:\Users\PresFox\AppData\Local\Temp\claude\C--Program-Files--x86--Steam-steamapps-common-SovietRepublic-Dev\6d951a85-cab7-4e82-a63e-9a5b79773a1c\scratchpad\ui20-copy\BuildingEditor
Edits are accepted only there and only in the files listed under "Files and ownership". Fable
copies your files into the real tree after acceptance.
Game root (read-only, for the fixture checks of the self-test):
C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev
Baseline: no Git. The copy is the tree as UI-R19 left it (published 12:58: Debug build 0 warnings,
`--self-test` 65/65, `--ui-smoke-test` 38/38). Read `UI-R19-transform-gizmo.md` and
`UI-R19-report.md` first (docs\agent-work\ui-rounds\ in the copy).
Report path: docs\agent-work\ui-rounds\UI-R20a-report.md (in the copy; Fable copies it over).

## The user's request (2026-09-24 ~13:10, with a screenshot of the editor after a whole-model
## Move: the building moved, the grey dead-square plate and the road-connection decal stayed)
"Make edit model move the building.ini objects along too. Also, let's add a transparant background
little menu there that gives the option to manually change center coordinates when moving, length,
width and height when scaling and degrees per axis when rotating. Also, when scaling, do scale
"structural" things on the model, but do not scale game objects like connections, vehicle stations,
routing points etc."

This half builds the first and the third sentence's rules as pure code plus the history / session
support the UI half needs. The menu is UI-R20b's. Build exactly the design below, nothing more.

## Today (after UI-R19)
- The gizmo (`Editor\Ui\ToolState.Gizmo.cs`) raises `GizmoChanged(GizmoEdit(Matrix, MeshIndex,
  Phase))` with the WHOLE transform since the drag start, row-vector convention (as
  `Vector3.Transform`; translation in M41..M43), file axes: X across, Y up, Z depth. The window
  (`EditorWindow.Mesh.cs` `OnGizmoChanged`) applies it to the model only with
  `SceneTransform.Transform(base, matrix, meshIndex)`. Markers, connections, assemblies and roads
  are read from the document by `ToolState.Refresh()` and stay where they are — the user's
  screenshot.
- Readers and line writers that already exist and that you must use (formatting then matches the
  drag tools exactly, and untouched lines stay byte-identical):
  - `Editor\Objects\ConnectionModel.cs` / `.Placement.cs`: `Parse(lines)` → `Connection(Front,
    Back, FrontLine, BackLine, …)`; `WriteCoordinates(document, connection, front, back)`.
  - `Editor\Objects\AssemblyModel.cs`: `Parse(lines)` → `Assembly(Kind Square|Strip, Height, A, B
    (x, z), LineA, LineB, HeightLine, …)`; `Write(document, assembly, a, b, height)`. A square is
    two corners of an axis-aligned rectangle; a strip is a segment with a kind-fixed width.
  - `Editor\Objects\MarkerModel.cs`: `MarkersFrom(document, bounds, skipLines)` → `Marker(Kind
    Point|Segment|Rect|Box|Polyline|Plane, Points, Rotation, Scale, Spatial, …)`;
    `ApplyPoints(document, marker, points)` writes only the fields that change. A Box has a
    `rotation` field (`SpatialSpec.Rotation`: block line + field name; the value is used directly
    in `cos` / `sin` by `Geometry`, so it is radians) and `scale` fields; a Plane has only a height
    field (its X / Z are the model bounds' centre, never written); a Rect is two corners of an
    axis-aligned rectangle. `AssemblyModel.BuiltInLines(connections, assemblies)` is the skip set
    `ToolState.Refresh` passes so the built-in kinds are not read twice.
  - `Editor\Roads\RoadModel.cs`: `RoadsFrom(document)` → `VehicleRoad(Start, End, Control,
    LineOf(Start, End, Curve), StartBind, EndBind, …)`; `MovePointLine(document, road, "start" |
    "end" | "control", point, bind: null, keepBind: true)` rewrites one point line and keeps the
    binding. `Editor\Roads\RoadsAnalysis.cs` `Commit(document)` → `(Document, Changed)`: cuts
    crossings and rewrites the generated graph block from the roads (that is how the road tools
    regenerate the graph; `ToolState.Roads.cs` `CommitRoads` / `FlushRoadCommit`).
  - `Editor\Document\BuildingDocument.cs`: immutable; `RewriteLines`, `Replace`, `Remove`,
    `Insert`, `At`, `Directives`, `Text.Texts` / `Text.Lines`; `Parse(text, schema)`.
  - `Editor\Document\EditHistory.cs`: snapshots with `Push(next, label, coalesceKey)`, `Undo()` /
    `Redo()` returning the document, `Labels`, `IsDirty`, `MarkSaved`. `Editor\Tests\HistoryTests.cs`
    checks it (`history`).
  - `Editor\Ui\EditorSession.cs` (no Avalonia types): `Document => History.Current`, `Apply(next,
    label, coalesceKey)` (push + re-resolve the selection + recompute problems + `Changed`),
    `Undo()` / `Redo()`, `Save`, `IsDirty => History.IsDirty`. `ToolState` refreshes on `Changed`;
    the window refreshes its panels on `Changed` too.
  - `Editor\Formats\SceneModel.cs` / `SceneTransform.cs`: the model and its transform (unchanged
    this round).
  - `Editor\Tests\BuildingEditorTests.cs` registers every self-test check by name (65 today);
    `Editor\Tests\TestSupport.cs` has `Check.Require / Equal / Near / Reject`, `Fixtures`
    (`GameRoot` skips when none). `HistoryTests` shows how a document is built from a string:
    `BuildingDocument.Parse(BuildingText.FromString(text), BuildingSchema.Load())`.
  - The schema (`Editor\assets\building_editor\building_ini_tokens.json`) says which tokens are
    spatial and of which kind (`"spatial": { "kind": … }`); there are two `rect` tokens, one `box`
    token, `polyline` tokens (`$VEHICLE_…` paths with `end`), one `plane` token (the water storage
    height) and many `point` and `segment` tokens (`$VEHICLE_STATION`, `$TEXT_CAPTION`, …). Pick
    real tokens from it for the test document; `SchemaTests` shows how to walk the tokens.

## Design (Fable's decisions)
1. **The rule** (the user's third sentence, taken literally — "do not scale" a point is "do not
   move it"): a whole-model **Move** and **Rotate** carry EVERY building.ini spatial object along:
   connections, dead squares and strips, every marker kind, `$VEHICLE_ROAD` points; the vehicle
   graph is regenerated. A whole-model **Scale** carries only the STRUCTURAL objects: the dead
   squares and strips (the footprint the game flattens). Connections, markers of every kind
   (stations, parkings, captions, boxes, points, polylines, planes), roads and the graph are left
   byte-identical by a Scale. The rule lives in ONE place (a table or switch in
   `SpatialTransform`), so it is a one-line change per kind when the user adjusts it.
2. **The contract** (identical in UI-R20b's brief; UI-R20b codes against it without seeing your
   code):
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
   ```csharp
   // Editor\Document\EditHistory.cs — additions; every existing member keeps its signature.
   public sealed record HistoryStep(BuildingDocument Document, SceneModel? Model);
   public void Push(BuildingDocument next, string label, string? coalesceKey = null,
                    SceneModel? modelBefore = null, SceneModel? modelAfter = null);
   public HistoryStep UndoStep();   // Undo() == UndoStep().Document, unchanged for old callers
   public HistoryStep RedoStep();   // Redo() == RedoStep().Document

   // Editor\Ui\EditorSession.cs — additions; every existing member keeps its signature.
   public bool IsPreviewing { get; }
   public void Preview(BuildingDocument document);
   public void EndPreview();
   public void Apply(BuildingDocument next, string label, string? coalesceKey = null,
                     SceneModel? modelBefore = null, SceneModel? modelAfter = null);
   public SceneModel? Undo();   // was void: the model to show after stepping back, or null
   public SceneModel? Redo();   // was void: the model to show after stepping forward, or null
   ```
3. **`SpatialTransform.Apply` semantics.** Points are transformed by the full matrix
   (`Vector3.Transform(p, matrix)`), in double where the existing code works in double. Per kind:
   - Connection: Front and Back transformed; written with `WriteCoordinates`.
   - Dead strip: A and B (x, z) transformed at the strip's height; the written height is the
     transformed Y (both points share one height; use the mean of the two transformed Ys).
   - Dead square: transform all four corners of the rectangle; write the axis-aligned bounds (min /
     max) of the four — exact for multiples of 90°, the enclosing rectangle otherwise (say so in
     the report and in the code). Height (water squares) = the transformed Y of a corner.
   - Rect marker: the same four-corner rule as a square, at the marker's transformed height(s).
   - Box marker: its point transformed; for a rotation about Y its rotation field gains the
     rotation's yaw (radians, wrapped to (−π, π], written through the same value buffer path
     `ApplyPoints` uses — add an internal writer in `MarkerModel` for the rotation field if none
     exists); for any other rotation only the point moves (a box cannot tilt). Its scale fields are
     never touched.
   - Point, Segment, Polyline markers: every point transformed (`ApplyPoints`).
   - Plane marker: its representative point is (0, height, 0); the new height is that point's
     transformed Y (`ApplyPoints` with the single point: only the height field is written).
   - Road: start, end and curve control transformed (`MovePointLine`, bindings kept); afterwards,
     when at least one road moved, `RoadsAnalysis.Commit` regenerates the graph block. A document
     without roads never gets a graph block.
   - The yaw of a matrix: rotate the unit X axis by the linear part, project to XZ, `atan2`; treat
     the matrix as "a rotation about Y" when its linear part maps Y to ±Y (|M22| ≈ 1 and the other
     Y components ≈ 0). Non-uniform scales never reach the markers (rule 1), so no shear handling.
   - Order of writes: coordinate rewrites are in-place line edits, so line numbers do not shift;
     apply them from the parsed line indices of the INPUT document, then run `RoadsAnalysis.Commit`
     last (it inserts / removes lines).
   - An identity matrix, or a document with nothing that follows, returns the same instance.
4. **History with the model.** An entry may carry the model that goes with the document snapshot:
   `modelBefore` = the model as it was before the edit (the instance to show after Undo),
   `modelAfter` = the model after it (the instance to show after Redo). A coalesced push keeps
   the first push's `modelBefore` and takes the latest `modelAfter`. `UndoStep` moves the entry to
   the redo stack unchanged and returns `(entry.Document, entry.ModelBefore)`; `RedoStep` returns
   `(entry.Document, entry.ModelAfter)`; both null for an ini-only entry. A push whose `next` is
   the same document instance as the current one (a node-only transform) is a normal entry: the
   document stays reference-equal, so `IsDirty` (document) is unchanged and the model's own dirty
   flag is the window's business. `Undo()` / `Redo()` keep returning the document for old callers.
5. **Session preview.** `Preview(document)` shows a transient document instead of
   `History.Current` — `Document` returns it, problems are recomputed, `Changed` is raised — with
   NO history entry and NO change to `IsDirty`. `EndPreview()` drops it (recompute + `Changed`);
   `Apply`, `Undo`, `Redo`, `ReplaceText` and `Save` clear a running preview first (Save must save
   `History.Current`, never a preview). The window uses it while a gizmo drag runs.
   `Apply(next, label, key, modelBefore, modelAfter)` forwards to `Push`. `Undo()` / `Redo()` now
   return the step's model (or null) after the same re-resolve / recompute / `Changed` as today.

## Done when
- UI-R20a-A `Editor\Objects\SpatialTransform.cs` (new) — Design 2, 3 and the rule of Design 1.
- UI-R20a-B `EditHistory` (Design 4) and `EditorSession` (Design 5); `MarkerModel` gains only what
  Design 3 needs (a rotation-field writer), nothing else changes there.
- UI-R20a-C `Editor\Tests\SpatialTransformTests.cs` (new), one check `spatial.transform`
  registered in `BuildingEditorTests.cs` right after `gizmo.math` (65 → 66). It builds ONE test
  document from a string with real tokens: `$NAME_STR`, a comment, `$CONNECTION_ROAD` at
  (−19, 0, 14.5) / (−17, 0, 14.5), a `$CONNECTIONS_ROAD_DEAD_SQUARE` (−19 21) / (19 −24.8), a
  `$CONNECTION_ROAD_DEAD` strip (two directive lines), a `$VEHICLE_STATION` (six numbers), a
  `$TEXT_CAPTION` (two points), one point token, the box token (with a non-zero angle), one rect
  token, one polyline token with `end`, the plane token, two `$VEHICLE_ROAD`s that touch at a
  junction with `RoadsAnalysis.Commit` already applied (so the input has an in-sync graph block),
  `$COST_WORK …` lines and the closing `end`. Then:
  - Move by (3, 1, −2): every object's points shift by exactly that (read back with the same
    readers; 1e-3); the plane's height is 1 higher; the box's angle unchanged; every line that is
    not a coordinate line of a followed object is byte-identical (compare `Text.Texts` line by
    line against the input, skipping the rewritten coordinate lines and the graph block); the graph
    block equals what `RoadsAnalysis.Commit` produces for the moved roads; the connection's
    lines are written in the same format `WriteCoordinates` produces for a drag.
  - Rotate +90° about Y about the origin: the connection front (−19, 0, 14.5) → (14.5, 0, 19)
    (the editor's convention: +90° about Y maps (x, y, z) to (z, y, −x)); the square's corners
    are the rotated rectangle's bounds; the box's angle is the input angle + π/2 wrapped; the
    strip, station, caption, polyline and roads rotate; the plane's height is unchanged.
  - Rotate 45° about Y: the square's bounds enclose the rotated rectangle (its X extent grows);
    the connection's length is preserved within 1e-3.
  - Rotate 90° about X: the box's angle is unchanged and its point moved; the plane's height
    became the rotated point's Y (0 for a point at (0, h, 0) rotated about X → −h? compute it and
    assert what the maths gives).
  - Scale (2, 1, 0.5) about the origin and uniform 2: the square's corners and the strip's points
    scale; EVERY other line of the document is byte-identical to the input (connections, all
    markers, roads, graph block, the rest).
  - Identity → `ReferenceEquals(result, input)`; a document with only `$NAME_STR` and `end` →
    the same instance; a connection block whose second coordinate line is `abc` is left as it is
    and the call does not throw.
- UI-R20a-D `HistoryTests.History` extended (no new registration): `Push` with `modelBefore` /
  `modelAfter`; `UndoStep().Model` is `modelBefore` (reference), `RedoStep().Model` is
  `modelAfter`; a coalesced pair keeps the first before and the last after; a plain push gives
  null models; `Undo()` / `Redo()` still return the documents the existing assertions expect.
  Build the models with `SceneTransformTests`' fixture helper if it is reachable, else any two
  distinct `SceneModel` instances (an empty `SceneModel` is fine — reference equality is all that
  is asserted).
- UI-R20a-E Verification ONCE at the end, from the working directory (the copy): write all code
  first, then `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` (0 errors, no
  new warnings); then
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test --game-root "C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev"`
  (66/66; one `plaza.obj: FAIL` line inside the passing `convert.official-tolerance` check is a
  known stale sample). The UI smoke test is NOT run here (it needs the real tree; UI-R20b runs it).
  Fix what fails, rerun only the failing suite. Then write the report.

## Files and ownership
May change (in the copy only): `Editor\Objects\SpatialTransform.cs` (new),
`Editor\Objects\MarkerModel.cs` (the rotation-field writer only), `Editor\Document\EditHistory.cs`,
`Editor\Ui\EditorSession.cs`, `Editor\Tests\SpatialTransformTests.cs` (new),
`Editor\Tests\HistoryTests.cs`, `Editor\Tests\BuildingEditorTests.cs` (the one registration line),
and the report. Nothing else: not `ToolState*.cs`, `EditorWindow*.cs`, `ConnectionModel*.cs`,
`AssemblyModel.cs`, `RoadModel.cs`, `RoadsAnalysis.cs`, `GraphModel.cs`, `BuildingDocument.cs`,
`SceneTransform.cs`, `UiSmokeTests.cs`, `README.md`, the assets, the csproj, `build.ps1`; never
the real tree, `src\GuiInjector`, the game, the launcher, `tools\`, `media_soviet`,
`WorldOverhaul\assets`, `WorldOverhaul\bin`, `WorldOverhaul\include`, `WorldOverhaul\*.exe`. Do not
start the editor exe interactively, the game or the launcher; no Git commands; no new packages;
never delete or rename a file. Namespaces, member names and signatures exactly as in Design 2 —
UI-R20b compiles against them.

## Required return
The report at the report path and as the final answer: STATUS, changed paths with behaviour, the
contract as implemented (any deviation from Design 2 named — there should be none), the rule table
of Design 1 as coded, the two verification commands with exit status and result, and risks for
Fable (the enclosing-rectangle rule, the box yaw, the graph regeneration cost per call).
