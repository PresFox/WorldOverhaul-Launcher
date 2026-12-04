# UI-R20a report: the building.ini objects follow a whole-model transform (the pure half)

STATUS: DONE, verified. Debug build **0 errors / 0 warnings**, `--self-test --game-root …`
**66/66 checks, 0 failed, 0 skipped** (the new check is `spatial.transform`, 65 → 66). Both commands
were green on their first and only run; no suite had to be repeated. The UI smoke test was not run
(UI-R20b runs it in the real tree, as the brief says). Executor: Claude subagent (Opus), 2026-09-24.
Working directory: the copy
`…\scratchpad\ui20-copy\BuildingEditor`. The real tree was never touched.

Built exactly Design 1–5 and nothing more: no UI, no panel, no new token, no change to `ToolState*`,
`EditorWindow*`, the readers, the writers other than the one rotation writer Design 3 asks for, the
assets, the csproj or the README.

## Changed paths and what they do now

* **`Editor\Objects\SpatialTransform.cs` (new)** — `SpatialTransformKind` and `SpatialTransform.Apply`
  (Design 2, 3) with the rule of Design 1 as the single table `Follows(ObjectClass, kind)`. `Apply`
  reads the connections, assemblies, markers and roads from the INPUT document once, then rewrites
  only the coordinate lines that change, object by object, and finally runs `RoadsAnalysis.Commit`
  when at least one road moved. Every write goes through the existing writers (`WriteCoordinates`,
  `AssemblyModel.Write`, `MarkerModel.ApplyPoints`, the new `MarkerModel.ApplyRotation`,
  `RoadModel.MovePointLine` with `keepBind: true`), so the formatting is the drag tools' formatting
  and untouched lines stay byte-identical. Per-object reads and writes are wrapped, so one malformed
  object is left as it is instead of failing the call.
* **`Editor\Objects\MarkerModel.cs`** — one addition and nothing else:
  `internal static BuildingDocument ApplyRotation(document, marker, rotation)`, the rotation-field
  writer Design 3 asks for. It goes through the same `ValueBuffer` `ApplyPoints` uses, writes only
  the one block row that holds the angle, and returns the same document when there is no rotation
  field, no such block row, or the value is already there.
* **`Editor\Document\EditHistory.cs`** — Design 4. The entry became a private record with
  `Before` / `After` models; `Push` takes `modelBefore` / `modelAfter`, a coalesced run keeps the
  first push's `Before` and takes the latest `After`; `UndoStep()` / `RedoStep()` return
  `HistoryStep(Document, Model)` and move the entry across the stacks with both models intact, so a
  redo after an undo still returns the right model. `Undo()` / `Redo()` are now one-liners over them
  and still return the document, so every existing caller is unchanged. `Labels`, `IsDirty`,
  `MarkSaved`, the capacity bound and the coalescing rules are untouched.
* **`Editor\Ui\EditorSession.cs`** — Design 5. `_preview` plus `IsPreviewing`, `Preview(document)`
  and `EndPreview()`; `Document` returns the preview while one runs. `Apply` gained the two model
  parameters and forwards them to `Push`; `Apply`, `Undo`, `Redo` and `ReplaceText` drop a running
  preview before they work (they recompute and notify anyway), and `Save` calls `EndPreview()` first
  so the bytes written are always `History.Current`'s. `Undo()` / `Redo()` now return the step's
  model (or null) after the same re-resolve / recompute / `Changed` as before; every existing call
  site uses them as statements, so nothing else changed.
* **`Editor\Tests\SpatialTransformTests.cs` (new)** — the `spatial.transform` check (below).
* **`Editor\Tests\HistoryTests.cs`** — the `history` check extended (UI-R20a-D), no new registration.
* **`Editor\Tests\BuildingEditorTests.cs`** — one line: `("spatial.transform",
  SpatialTransformTests.Transform)` right after `gizmo.math`.
* **`docs\agent-work\ui-rounds\UI-R20a-report.md`** — this report.

Nothing else was touched: not `ToolState*.cs`, `EditorWindow*.cs`, `ConnectionModel*.cs`,
`AssemblyModel.cs`, `RoadModel.cs`, `RoadsAnalysis.cs`, `GraphModel.cs`, `BuildingDocument.cs`,
`SceneTransform.cs`, `UiSmokeTests.cs`, `README.md`, the assets, the csproj or `build.ps1`. No Git
command, no package, no file deleted or renamed; the editor exe, the game and the launcher were
never started.

## The contract as implemented — no deviation from Design 2

```csharp
namespace WorldOverhaul.BuildingEditor.Objects;

public enum SpatialTransformKind { Move, Rotate, Scale }

public static class SpatialTransform
{
    public static BuildingDocument Apply(BuildingDocument document, Matrix4x4 matrix, SpatialTransformKind kind);
}

// Editor\Document\EditHistory.cs
public sealed record HistoryStep(BuildingDocument Document, SceneModel? Model);
public void Push(BuildingDocument next, string label, string? coalesceKey = null,
                 SceneModel? modelBefore = null, SceneModel? modelAfter = null);
public HistoryStep UndoStep();
public HistoryStep RedoStep();
public BuildingDocument Undo();   // == UndoStep().Document
public BuildingDocument Redo();   // == RedoStep().Document

// Editor\Ui\EditorSession.cs
public bool IsPreviewing { get; }
public void Preview(BuildingDocument document);
public void EndPreview();
public void Apply(BuildingDocument next, string label, string? coalesceKey = null,
                  SceneModel? modelBefore = null, SceneModel? modelAfter = null);
public SceneModel? Undo();
public SceneModel? Redo();
```

Every name, namespace and signature is exactly Design 2, so UI-R20b compiles against them as
written. Three things Design 2 does not mention, named here so nothing is a surprise:

1. `MarkerModel.ApplyRotation` is **internal** (Design 3: "add an internal writer in `MarkerModel`").
   UI-R20b does not need it; only `SpatialTransform` and the self-test call it.
2. `Preview` / `EndPreview` **do not re-resolve the selection**. Design 5 asks for the document, the
   problems and `Changed`; re-resolving would leave `Selected` pointing into a transient document
   that `EndPreview` then throws away. `Apply` / `Undo` / `Redo` re-resolve exactly as before.
3. `Preview(null)` throws `ArgumentNullException` (the house style for a required argument);
   `EndPreview()` on a session that is not previewing is a silent no-op, with no `Changed`.

## The rule of Design 1 as coded

One table, one line per class, in `SpatialTransform.Follows`:

| Object class | Move | Rotate | Scale |
| --- | --- | --- | --- |
| `DeadSquare` — `$CONNECTIONS_*_DEAD_SQUARE` | follows | follows | **follows** |
| `DeadStrip` — `$CONNECTION_*_DEAD` (two directive lines) | follows | follows | **follows** |
| `Connection` — every `$CONNECTION_*` the connection reader parses | follows | follows | no |
| `MarkerPoint` — particles, doors, detour / entry points | follows | follows | no |
| `MarkerSegment` — stations, parkings, ship / airplane / worker lines | follows | follows | no |
| `MarkerRect` — `$WORKER_RENDERING_AREA`, `$CONNECTIONS_SPACE` | follows | follows | no |
| `MarkerBox` — `$RESOURCE_VISUALIZATION` (its scale fields never move) | follows | follows | no |
| `MarkerPolyline` — `$TEXT_CAPTION` | follows | follows | no |
| `MarkerPlane` — `$WATER_STORAGE_POSITION` | follows | follows | no |
| `Road` — `$VEHICLE_ROAD` and the generated graph block | follows | follows | no |

So a Scale writes the dead squares' and strips' coordinate lines and nothing else; the check proves
every other line of the fixture is byte-identical after both a (2, 1, 0.5) and a uniform 2 scale.

Per-kind maths, as Design 3 asks:

* Points go through the full matrix in double, with the same 1e-9 snap `SceneTransform` uses, so
  multiples of 90° stay exact.
* **Connection**: Front and Back, written with `WriteCoordinates`.
* **Dead strip**: both (x, z) at the strip's height; the written height is the mean of the two
  transformed heights (the two lines share one value).
* **Dead square / Rect marker**: all four corners, written as the axis-aligned **bounds** of the
  four. The two corners the file names keep their own heights, the two it does not sit at their mean.
  The corner roles are kept per axis (A takes the low bound in X when the transformed A has the lower
  X, and likewise in Z), so a move, a positive scale and a multiple of 90° write exactly the
  transformed corners and never swap the two lines; at any other angle the result is the enclosing
  rectangle (see the risks). A square's height line (water squares only) takes the transformed height
  of the corner that stayed A.
* **Box marker**: its point moves; for a rotation about the vertical the rotation field gains the
  matrix's yaw, wrapped to (−π, π] through `GizmoMath.Wrap` and written by `ApplyRotation`; its scale
  fields are never touched. "About the vertical" is `M22 ≈ +1` with `M21`, `M23`, `M12`, `M32` ≈ 0
  (1e-4). Design 3 says "maps Y to ±Y"; a 180° flip about a horizontal axis maps Y to −Y and mirrors
  the ground plane, which no single yaw can express, so it is treated as "not a rotation about Y" and
  such a box only moves — which is Design 3's own fallback for every other rotation.
* **Yaw**: the image of the unit X axis under the linear part, projected to XZ, `atan2(−z, x)`. That
  sign is the one Design 3's check demands: the editor's +90° about Y (which maps (x, y, z) to
  (z, y, −x)) adds **+π/2** to the box's angle.
  **Fable's review fix (13:55):** flipped to `atan2(z, x)` — the box marker's own convention, in which
  `MarkerModel.Geometry` draws its local X at (cos θ, 0, sin θ) — so the editor's +90° about Y adds
  **−π/2** and a turned pile keeps turning with the building in the viewport (risk 2 below is thereby
  settled in favour of the overlay; the check asserts the new value).
* **Point / Segment / Polyline markers**: every point, through `ApplyPoints`.
* **Plane marker**: the representative point (0, height, 0) transformed; `ApplyPoints` writes only
  the height field.
* **Road**: start, end and curve control through `MovePointLine` with the binding kept; a road counts
  as moved only when the one line it writes really changed (`MovePointLine` rebuilds the document
  either way).
* **Order**: every coordinate rewrite is an in-place line edit, so the line indices read from the
  input stay valid for the whole pass; `RoadsAnalysis.Commit` runs last, once, and only when a road
  moved (it inserts and removes lines). A document without roads never gets a graph block.
* An identity matrix, or a document with nothing that follows, returns **the same instance**.

## What `spatial.transform` checks

One document built from a string with real tokens — `$NAME_STR`, `$TYPE_WAITING_STATION`, a comment,
`$CONNECTION_ROAD` at (−19, 0, 14.5) / (−17, 0, 14.5), a `$CONNECTIONS_ROAD_DEAD_SQUARE`
(−19 21) / (19 −24.8), a `$CONNECTION_ROAD_DEAD` strip over two directive lines, a `$VEHICLE_STATION`
(six numbers), a `$TEXT_CAPTION` with two points and its `end`, a `$PARTICLE`, a
`$RESOURCE_VISUALIZATION` box with `rotation 0.7854`, a `$WORKER_RENDERING_AREA` rect, the
`$WATER_STORAGE_POSITION` plane, two `$VEHICLE_ROAD`s that touch at a junction (one with a curve and
a `CONNECTION 0` binding), two `$COST_WORK` lines and the closing `end` — with
`RoadsAnalysis.Commit` applied first, so the input carries an in-sync graph block. Then:

* **Move by (3, 1, −2)**: every object's points shift by exactly that (read back with the same
  readers, 1e-3), the plane is 1 higher, the box's angle and scale lines are byte-identical, the road
  keeps its `CONNECTION 0` binding, a second `RoadsAnalysis.Commit` reports **no change** (so the
  block is the one the moved roads generate), the connection's two lines are byte-equal to what
  `WriteCoordinates` writes for the same drag, and every line that is not a coordinate line of a
  followed object is byte-identical (compared index by index above the graph block and from the end
  below it, so a block of a different length would still be caught).
* **Rotate +90° about Y about the origin**: the connection front (−19, 0, 14.5) → (14.5, 0, 19); the
  square's corners are the rotated rectangle's bounds (21, 19) / (−24.8, −19); the box's angle is
  0.7854 + π/2 and its scale is untouched; strip, station, caption, particle, rect and both roads
  turn; the plane's height is unchanged **and its line is byte-identical**; the graph is in sync.
* **Rotate 45° about Y**: the square's written rectangle encloses all four rotated corners and its X
  extent grows (38 → 59.25); the connection's length is preserved within 1e-3.
* **Rotate 90° about X**: the box's angle is unchanged and its `rotation` line byte-identical while
  its point moves to (48.0319, −101.172, 1.5); the plane's height becomes **0** — the maths, not a
  guess: the point (0, h, 0) about +X by 90° has `y' = h·cos(90°) = 0` (the brief's "−h?" would be a
  rotation that maps Y onto −Y, which +90° about X does not).
* **Scale (2, 1, 0.5) and uniform 2**: the square's corners and the strip's points scale, and EVERY
  other line — connections, all six markers, both roads, the graph block, the comment, the costs, the
  blanks and the closing `end` — is byte-identical, with the line count unchanged.
* **Nothing to do**: an identity Move and an identity Rotate return the same instance; a document of
  only `$NAME_STR` and `end` returns the same instance; a connection block whose second coordinate
  line is `abc` does not throw and comes back as the same instance, byte for byte.

`history` (no new registration) additionally proves: `Push` with `modelBefore` / `modelAfter`;
`UndoStep().Model` is the before and `RedoStep().Model` the after, by reference, and they survive a
redo and a second undo; a coalesced pair keeps the first before and the last after and is one step; a
plain push gives null models both ways; and a push of the current document instance (a node-only
transform) is a normal undo step that leaves `IsDirty` false and still returns its two models.

## Verification (once, at the end, from the copy, PowerShell 7)

| # | Command | Exit | Result |
| --- | --- | --- | --- |
| 1 | `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | **Build succeeded. 0 Warning(s), 0 Error(s)** — no new warning of any kind |
| 2 | `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test --game-root "C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev"` | 0 | **66/66 checks, 0 failed, 0 skipped**, including `PASS spatial.transform` and `PASS history` (the `plaza.obj: FAIL` line inside the passing `convert.official-tolerance` check is the known stale sample and does not touch the tally) |

The UI smoke test was deliberately not run: it needs the real tree, and UI-R20b runs it.

## Risks for Fable

1. **The enclosing-rectangle rule is lossy and not reversible.** A dead square, a water square and a
   rect marker are two corners of an axis-aligned rectangle, so a rotation that is not a multiple of
   90° can only be written as the enclosing rectangle: the check measures the square growing from
   38 m to 59.25 m across at 45°. Turning 45° and back does NOT restore the original footprint, and
   repeated free rotations grow it every time. Undo restores it (the history keeps the document), but
   a user who rotates freely and saves has a bigger dead square than they started with. If that
   matters, the answer is to snap whole-model rotations to 90° for the footprint, or to let the
   square carry a rotation — neither is in this round.
2. **The box's yaw sign is the one the brief fixed, and it is the opposite of how the editor draws
   the box.** A +90° turn about Y adds +π/2 to `$RESOURCE_VISUALIZATION`'s `rotation`, as Design 3
   demands. But `MarkerModel.Geometry` draws the box's local +X at world (cos θ, 0, sin θ), while the
   model's +X goes to world −Z under that same turn — so in the viewport a turned pile will appear to
   spin the other way from the building. Either the game's `rotation` field runs the other way from
   our overlay (then the overlay is the bug, not this) or the sign needs flipping. One line either
   way: `Yaw` returns `atan2(−z, x)`. Worth a look at a real pile in game before the user sees it.
3. **The graph regeneration is the expensive part of every call.** `RoadsAnalysis.Commit` runs
   `ResolveCrossings` (every road pair, sampled beziers, up to 64 split rounds) then `Generate` and
   `WriteGraph` over the whole document. For UI-R20b that is once per pointer move if a drag previews
   through `SpatialTransform.Apply`. On the two-road fixture it is free; on a building with twenty
   roads it will not be. Two cheap mitigations if a drag feels sticky: preview without roads (or with
   the road lines moved but the graph left alone) and commit only on `Commit`, or debounce as
   `ToolState.Roads` already does with its 350 ms flush.
4. **Cost per call, beyond the graph.** Every writer returns a new `BuildingDocument`, and each one
   re-parses the whole file. `Apply` writes object by object, so a file with 80 spatial objects
   re-parses 80 times per call. It is correct and it keeps the existing writers, but it is O(objects
   × lines) per pointer move. Batching every coordinate edit into one `RewriteLines` would need new
   writer signatures, which this round's ownership rules do not allow.
5. **A commit can cut roads mid-drag.** If a Move or a Rotate makes two roads cross,
   `RoadsAnalysis.Commit` splits them, which changes the road count and the line count. That is what
   the road tools do too, but during a live preview the user would watch roads being cut and
   re-numbered. Each preview starts from the drag-start document (the matrix is the whole transform),
   so nothing accumulates — but the last preview before the commit is what they keep.
6. **A hand-written graph block with no roads is left stale.** `Apply` only commits when a road moved
   (Design 3: "a document without roads never gets a graph block"), so a file that carries graph
   nodes without any `$VEHICLE_ROAD` keeps its old coordinates after a Move. The Problems tab already
   flags such a block as out of sync.
7. **A Scale separates the game objects from the mesh, by design.** After a whole-model scale the
   connections, stations and roads sit where they were while the building around them grew. That is
   the user's sentence taken literally, and it is the right call for connections; it may still
   surprise them the first time they scale a building 2x and the road connection is left inside it.
   One line per kind in `Follows` if they change their mind.
8. **Two-field rect tokens drop the height.** `$CONNECTIONS_SPACE` stores x/z pairs only, so a
   transform's Y never reaches the file for those (the reader reads 0 and the writer writes nothing).
   Correct, and unchanged from the drag tools, but it means a lifted building leaves those rectangles
   at height 0.
9. **`Apply` swallows a bad object silently.** The contract says it must never throw, so a malformed
   object is skipped with no log line. A file where half the objects are malformed transforms
   half-way with nothing said. If Fable wants that visible, the place is a problem, not an exception.
10. **The water square's height line is not covered by the check.** The fixture carries a
    `$CONNECTIONS_ROAD_DEAD_SQUARE`, which has no height line (only `WATER_DEAD_SQUARE` does), so the
    square-height path is exercised by code review only. The strip's height IS covered (it becomes 1
    after a move of +1 in Y).
